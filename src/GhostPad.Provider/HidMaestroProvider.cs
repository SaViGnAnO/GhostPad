using GhostPad.Core;
using HIDMaestro;
using System.Collections.Concurrent;

namespace GhostPad.Provider;

public sealed class HidMaestroProvider : IControllerProvider
{
    private readonly HMContext _context = new(HMBackend.Umdf2);
    private readonly HMProfile _profile;
    private readonly object _gate = new();

    public HidMaestroProvider()
    {
        _context.LoadDefaultProfiles();
        _profile = _context.GetProfile("xbox-360-wired")
            ?? throw new InvalidOperationException("Pinned Xbox profile is missing.");
    }
    public bool IsInstalled => _context.IsDriverInstalled;
    public void Install() => _context.InstallDriver();

    public IControllerDevice Connect(Guid id)
    {
        lock (_gate)
        {
            if (!IsInstalled) throw new GhostPadException(ErrorCode.ProviderFailure, "HIDMaestro is not installed. Run the elevated setup step.");
            var controller = _context.CreateController(_profile, "GhostPad:" + id.ToString("N"), HMBackend.Umdf2);
            try
            {
                var device = new Device(controller);
                device.Submit(default);
                return device;
            }
            catch
            {
                controller.Dispose();
                throw;
            }
        }
    }
    public void Dispose() { lock (_gate) _context.Dispose(); }

    private sealed class Device : IControllerDevice
    {
        private readonly HMController _controller;
        private readonly ConcurrentQueue<OutputReport> _output = new();
        private int _count;
        private int _overflow;
        private HMGamepadState _state;

        public Device(HMController controller)
        {
            _controller = controller;
            _state.Axes = HMGamepadStateHelpers.StandardAxes(controller.Profile);
            controller.OutputReceived += OnOutput;
        }
        private void OnOutput(HMController controller, HMOutputPacket packet)
        {
            if (Interlocked.Increment(ref _count) > 64)
            {
                Interlocked.Decrement(ref _count);
                Interlocked.Exchange(ref _overflow, 1);
                return;
            }
            _output.Enqueue(new(packet.SeqNo, (byte)packet.Source, packet.ReportId, packet.Data.ToArray()));
        }
        public void Submit(GamepadState state)
        {
            state.Validate();
            _state.Buttons = (HMButton)state.Buttons;
            _state.Hat = (HMHat)state.DPad;
            var sticks = _controller.Profile.Sticks; var triggers = _controller.Profile.Triggers;
            var axes = _state.Axes!;
            axes[sticks[0].XAxis] = (state.LeftX + 1) / 2;
            axes[sticks[0].YAxis] = (1 - state.LeftY) / 2;
            axes[sticks[1].XAxis] = (state.RightX + 1) / 2;
            axes[sticks[1].YAxis] = (1 - state.RightY) / 2;
            axes[triggers[0].Axis] = state.LeftTrigger;
            axes[triggers[1].Axis] = state.RightTrigger;
            _controller.SubmitState(_state);
        }
        public OutputReport[] DrainOutput()
        {
            if (Interlocked.Exchange(ref _overflow, 0) != 0)
                throw new GhostPadException(ErrorCode.Capacity, "Output report buffer overflowed; reports were lost.");
            List<OutputReport> result = [];
            while (_output.TryDequeue(out var report))
            {
                Interlocked.Decrement(ref _count); result.Add(report);
            }
            return result.ToArray();
        }
        public void Dispose()
        {
            _controller.OutputReceived -= OnOutput;
            _controller.Dispose();
        }
    }
}
