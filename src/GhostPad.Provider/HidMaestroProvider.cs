using GhostPad.Core;
using HIDMaestro;
using System.Collections.Concurrent;

namespace GhostPad.Provider;

public sealed class HidMaestroProvider : IControllerProvider
{
    private readonly HMContext _context = new(HMBackend.Umdf2);
    private readonly HMProfile _profile;
    private readonly HMProfile _chatPadProfile;
    private readonly object _gate = new();

    public HidMaestroProvider()
    {
        _context.LoadDefaultProfiles();
        _profile = _context.GetProfile("xbox-360-wired")
            ?? throw new InvalidOperationException("Pinned Xbox profile is missing.");
        _chatPadProfile = new HMProfileBuilder().Id("ghostpad-chat-pad").Name("GhostPad Chat Pad")
            .Vendor("GhostPad").Vid(0xBEEF).Pid(0xF0B3).ProductString("GhostPad Chat Pad")
            .ManufacturerString("GhostPad").Type("keyboard").Connection("usb")
            .FromDescriptorBuilder(new HidDescriptorBuilder().Keyboard()).Build();
    }
    public bool IsInstalled => _context.IsDriverInstalled;
    public void Install() => _context.InstallDriver();

    public IControllerDevice Connect(Guid id, bool chatPadEnabled = false)
    {
        lock (_gate)
        {
            if (!IsInstalled) throw new GhostPadException(ErrorCode.ProviderFailure, "HIDMaestro is not installed. Run the elevated setup step.");
            var controller = _context.CreateController(_profile, "GhostPad:" + id.ToString("N"), HMBackend.Umdf2);
            HMController? keyboard = null;
            try
            {
                if (chatPadEnabled)
                    keyboard = _context.CreateController(_chatPadProfile, "GhostPad:ChatPad:" + id.ToString("N"), HMBackend.Umdf2);
                var device = new Device(controller, keyboard);
                device.Submit(default);
                if (keyboard != null) device.SubmitChatPad(default);
                return device;
            }
            catch
            {
                try { keyboard?.Dispose(); }
                finally { controller.Dispose(); }
                throw;
            }
        }
    }
    public void Dispose() { lock (_gate) _context.Dispose(); }

    private sealed class Device : IControllerDevice
    {
        private readonly HMController _controller;
        private readonly HMController? _keyboard;
        private readonly ConcurrentQueue<OutputReport> _output = new();
        private int _count;
        private int _overflow;
        private HMGamepadState _state;

        public Device(HMController controller, HMController? keyboard)
        {
            _controller = controller;
            _keyboard = keyboard;
            _state.Axes = HMGamepadStateHelpers.StandardAxes(controller.Profile);
            controller.OutputReceived += OnOutput;
        }
        public void SubmitChatPad(ChatPadState state)
        {
            state.Validate();
            if (_keyboard == null) throw new GhostPadException(ErrorCode.InvalidArgument, "Chat pad is not enabled.");
            HMKey[] keys = [(HMKey)state.Key1, (HMKey)state.Key2, (HMKey)state.Key3,
                (HMKey)state.Key4, (HMKey)state.Key5, (HMKey)state.Key6];
            _keyboard.SubmitKeyboard((HMKeyModifiers)state.Modifiers, keys);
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
            try { _keyboard?.Dispose(); }
            finally { _controller.Dispose(); }
        }
    }
}
