using System.IO.Pipes;

namespace GhostPad;

public sealed class GhostPadClient : IAsyncDisposable
{
    private readonly NamedPipeClientStream _pipe = new(".", Wire.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
    private readonly SemaphoreSlim _gate = new(1);
    private bool _faulted;

    public async Task ConnectAsync(CancellationToken cancellation = default) => await _pipe.ConnectAsync(5000, cancellation);
    public async Task<ControllerInfo[]> ListAsync(CancellationToken cancellation = default) =>
        (await SendAsync(new(Operation.List), cancellation)).Controllers!;
    public async Task<ControllerInfo> CreateAsync(string name, bool autoConnect = false, CancellationToken cancellation = default) =>
        (await SendAsync(new(Operation.Create, Name: name, AutoConnect: autoConnect), cancellation)).Controllers![0];
    public Task<Response> ConnectControllerAsync(Guid id, CancellationToken cancellation = default) => SendAsync(new(Operation.Connect, id), cancellation);
    public Task<Response> DisconnectControllerAsync(Guid id, CancellationToken cancellation = default) => SendAsync(new(Operation.Disconnect, id), cancellation);
    public Task<Response> DeleteAsync(Guid id, CancellationToken cancellation = default) => SendAsync(new(Operation.Delete, id), cancellation);
    public Task<Response> ConfigureAsync(Guid id, string name, bool autoConnect, CancellationToken cancellation = default) =>
        SendAsync(new(Operation.Configure, id, Name: name, AutoConnect: autoConnect), cancellation);
    public Task<Response> ResetAsync(Guid id, CancellationToken cancellation = default) => SendAsync(new(Operation.Reset, id), cancellation);
    public async Task<bool> IsChatPadEnabledAsync(Guid id, CancellationToken cancellation = default)
    {
        var response = await SendAsync(new(Operation.ChatPadStatus, id), cancellation);
        return response.Message switch
        {
            "enabled" => true,
            "disabled" => false,
            _ => throw new InvalidDataException("Invalid chat pad status.")
        };
    }
    public Task<Response> ConfigureChatPadAsync(Guid id, bool enabled, CancellationToken cancellation = default) =>
        SendAsync(new(Operation.ConfigureChatPad, id, AutoConnect: enabled), cancellation);

    public async Task<ControllerWriter> AcquireAsync(Guid id, CancellationToken cancellation = default)
    {
        var response = await SendAsync(new(Operation.Acquire, id), cancellation);
        return new(this, id, response.Lease, response.Generation);
    }

    public async Task<Response> SendAsync(Request request, CancellationToken cancellation = default)
    {
        await _gate.WaitAsync(cancellation);
        try
        {
            if (_faulted) throw new IOException("GhostPad connection failed. Create a new client.");
            Response response;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                timeout.CancelAfter(TimeSpan.FromSeconds(120));
                await Wire.WriteFrameAsync(_pipe, Wire.Encode(request), timeout.Token);
                response = Wire.DecodeResponse(await Wire.ReadFrameAsync(_pipe, timeout.Token));
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidDataException)
            {
                _faulted = true; _pipe.Dispose();
                throw;
            }
            if (response.Code != ErrorCode.Success) throw new GhostPadException(response.Code, response.Message);
            return response;
        }
        finally { _gate.Release(); }
    }
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try { _faulted = true; await _pipe.DisposeAsync(); }
        finally { _gate.Release(); }
    }
}

public sealed class ControllerWriter : IAsyncDisposable
{
    private readonly GhostPadClient _client;
    private readonly Guid _id, _lease, _generation;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Task _heartbeat;
    private ulong _sequence;
    private bool _disposed;
    public Exception? Failure { get; private set; }
    public event Action<OutputReport>? OutputReceived;

    internal ControllerWriter(GhostPadClient client, Guid id, Guid lease, Guid generation)
    {
        _client = client; _id = id; _lease = lease; _generation = generation;
        _heartbeat = RunHeartbeatAsync();
    }
    private Request Command(Operation operation, GamepadState state = default, ulong sequence = 0) =>
        new(operation, _id, _lease, _generation, sequence, state);

    public async Task SubmitAsync(GamepadState state, CancellationToken cancellation = default)
    {
        state.Validate();
        await _gate.WaitAsync(cancellation);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (Failure != null) throw new IOException("Writer heartbeat failed.", Failure);
            await _client.SendAsync(Command(Operation.Submit, state, ++_sequence), cancellation);
        }
        finally { _gate.Release(); }
    }
    public Task ResetAsync(CancellationToken cancellation = default) => SubmitAsync(default, cancellation);
    public async Task SubmitChatPadAsync(ChatPadState state, CancellationToken cancellation = default)
    {
        state.Validate();
        await _gate.WaitAsync(cancellation);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (Failure != null) throw new IOException("Writer heartbeat failed.", Failure);
            await _client.SendAsync(new(Operation.SubmitChatPad, _id, _lease, _generation, ++_sequence, ChatPad: state), cancellation);
        }
        finally { _gate.Release(); }
    }
    public async Task PressAsync(Buttons buttons, TimeSpan duration, CancellationToken cancellation = default)
    {
        if (duration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
        await SubmitAsync(new(Buttons: buttons), cancellation);
        try { await Task.Delay(duration, cancellation); }
        finally { await ResetAsync(); }
    }
    private async Task RunHeartbeatAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                var response = await _client.SendAsync(Command(Operation.Heartbeat));
                foreach (var report in response.Output ?? []) OutputReceived?.Invoke(report);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception ex) { Failure = ex; }
    }
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_disposed) return;
            _disposed = true; await _stop.CancelAsync(); await _heartbeat;
            if (Failure != null) throw new IOException("Writer failed; broker lease cleanup is required.", Failure);
            await _client.SendAsync(Command(Operation.Release));
        }
        finally { _gate.Release(); }
    }
}
