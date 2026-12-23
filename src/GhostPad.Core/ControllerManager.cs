namespace GhostPad.Core;

public sealed class ControllerManager : IDisposable
{
    private sealed class Entry(ControllerConfiguration configuration)
    {
        public ControllerConfiguration Configuration = configuration;
        public readonly object Gate = new();
        public IControllerDevice? Device;
        public Guid Generation;
        public Guid Lease;
        public Guid Owner;
        public ulong Sequence;
        public long Heartbeat;
        public string Error = "";
    }

    private readonly object _gate = new();
    private readonly Dictionary<Guid, Entry> _entries = [];
    private readonly IControllerProvider _provider;
    private readonly IConfigurationStore _store;
    private readonly TimeProvider _clock;

    public ControllerManager(IControllerProvider provider, IConfigurationStore store, TimeProvider? clock = null)
    {
        _provider = provider; _store = store; _clock = clock ?? TimeProvider.System;
        foreach (var c in store.Load())
        {
            ValidateName(c.Name);
            if (c.Id == Guid.Empty || !_entries.TryAdd(c.Id, new(c)) || _entries.Count > 4)
                throw new InvalidDataException("Invalid or duplicate controller configuration.");
        }
    }

    public ControllerInfo[] List()
    {
        Entry[] entries;
        lock (_gate) entries = _entries.Values.ToArray();
        return entries.Select(e => { lock (e.Gate) return Snapshot(e); }).ToArray();
    }

    public Response Execute(Request request, Guid session)
    {
        if (request.Operation == Operation.List) return new(ErrorCode.Success, Controllers: List());
        if (request.Operation == Operation.Create)
        {
            ValidateName(request.Name);
            lock (_gate)
            {
                if (_entries.Count >= 4) throw new GhostPadException(ErrorCode.Capacity, "GhostPad supports four controllers.");
                var c = new ControllerConfiguration(Guid.NewGuid(), request.Name.Trim(), request.AutoConnect);
                var entry = new Entry(c);
                _store.Save(_entries.Values.Select(e => e.Configuration).Append(c).ToArray());
                _entries.Add(c.Id, entry);
                return new(ErrorCode.Success, Controllers: [Snapshot(entry)]);
            }
        }
        Entry e;
        lock (_gate)
            e = _entries.GetValueOrDefault(request.Controller)
                ?? throw new GhostPadException(ErrorCode.NotFound, "Controller not found.");
        lock (e.Gate)
        {
            lock (_gate)
                if (!_entries.ContainsKey(request.Controller)) throw new GhostPadException(ErrorCode.NotFound, "Controller was deleted.");
            Expire(e);
            switch (request.Operation)
            {
                case Operation.ChatPadStatus:
                    return new(ErrorCode.Success, Message: e.Configuration.ChatPadEnabled ? "enabled" : "disabled");
                case Operation.ConfigureChatPad:
                    if (e.Device != null) throw new GhostPadException(ErrorCode.InvalidArgument, "Disconnect before changing the chat pad setting.");
                    lock (_gate)
                    {
                        var updated = e.Configuration with { ChatPadEnabled = request.AutoConnect };
                        _store.Save(_entries.Values.Select(x => ReferenceEquals(x, e) ? updated : x.Configuration).ToArray());
                        e.Configuration = updated;
                    }
                    break;
                case Operation.Configure:
                    ValidateName(request.Name);
                    lock (_gate)
                    {
                        var updated = e.Configuration with { Name = request.Name.Trim(), AutoConnect = request.AutoConnect };
                        _store.Save(_entries.Values.Select(x => ReferenceEquals(x, e) ? updated : x.Configuration).ToArray());
                        e.Configuration = updated;
                    }
                    break;
                case Operation.Delete:
                    if (e.Device != null) throw new GhostPadException(ErrorCode.InvalidArgument, "Disconnect before deleting.");
                    lock (_gate)
                    {
                        _store.Save(_entries.Values.Where(x => !ReferenceEquals(x, e)).Select(x => x.Configuration).ToArray());
                        _entries.Remove(request.Controller);
                    }
                    break;
                case Operation.Connect:
                    if (e.Device == null)
                    {
                        e.Device = _provider.Connect(e.Configuration.Id, e.Configuration.ChatPadEnabled);
                        e.Generation = Guid.NewGuid(); e.Error = "";
                    }
                    break;
                case Operation.Disconnect:
                    Disconnect(e);
                    break;
                case Operation.Acquire:
                    RequireDevice(e);
                    if (e.Lease != Guid.Empty) throw new GhostPadException(ErrorCode.WriterBusy, "Another writer owns this controller.");
                    ResetDevice(e);
                    e.Lease = Guid.NewGuid(); e.Owner = session; e.Sequence = 0;
                    e.Heartbeat = _clock.GetTimestamp(); e.Error = "";
                    return new(ErrorCode.Success, Lease: e.Lease, Generation: e.Generation);
                case Operation.Submit:
                    RequireLease(e, request, session);
                    request.State.Validate();
                    if (request.Sequence <= e.Sequence)
                        throw new GhostPadException(ErrorCode.StaleSequence, "State sequence must increase.");
                    e.Device!.Submit(request.State); e.Sequence = request.Sequence;
                    e.Heartbeat = _clock.GetTimestamp();
                    break;
                case Operation.SubmitChatPad:
                    RequireLease(e, request, session);
                    if (!e.Configuration.ChatPadEnabled)
                        throw new GhostPadException(ErrorCode.InvalidArgument, "Chat pad is not enabled for this controller.");
                    request.ChatPad.Validate();
                    if (request.Sequence <= e.Sequence)
                        throw new GhostPadException(ErrorCode.StaleSequence, "State sequence must increase.");
                    e.Device!.SubmitChatPad(request.ChatPad); e.Sequence = request.Sequence;
                    e.Heartbeat = _clock.GetTimestamp();
                    break;
                case Operation.Heartbeat:
                    RequireLease(e, request, session);
                    e.Heartbeat = _clock.GetTimestamp();
                    return new(ErrorCode.Success, Generation: e.Generation, Output: e.Device!.DrainOutput());
                case Operation.Release:
                    RequireLease(e, request, session); ResetLease(e);
                    break;
                case Operation.Reset:
                    RequireDevice(e);
                    if (e.Lease != Guid.Empty) RequireLease(e, request, session);
                    ResetDevice(e);
                    break;
                default:
                    throw new GhostPadException(ErrorCode.ProtocolError, "Unsupported operation.");
            }
            return new(ErrorCode.Success, Controllers: request.Operation == Operation.Delete ? [] : [Snapshot(e)]);
        }
    }

    public void Sweep()
    {
        Entry[] entries;
        lock (_gate) entries = _entries.Values.ToArray();
        List<Exception> errors = [];
        foreach (var e in entries)
            try { lock (e.Gate) Expire(e); }
            catch (Exception ex) { lock (e.Gate) e.Error = ex.Message; errors.Add(ex); }
        if (errors.Count != 0) throw new AggregateException("Writer reset failed.", errors);
    }

    public void ReleaseSession(Guid session)
    {
        Entry[] entries;
        lock (_gate) entries = _entries.Values.ToArray();
        List<Exception> errors = [];
        foreach (var e in entries)
            try { lock (e.Gate) if (e.Owner == session) ResetLease(e); }
            catch (Exception ex) { lock (e.Gate) e.Error = ex.Message; errors.Add(ex); }
        if (errors.Count != 0) throw new AggregateException("Session cleanup failed.", errors);
    }

    private void Expire(Entry e)
    {
        if (e.Lease != Guid.Empty && _clock.GetElapsedTime(e.Heartbeat) >= TimeSpan.FromSeconds(1))
            ResetLease(e);
    }
    private static void ResetLease(Entry e)
    {
        if (e.Device != null) ResetDevice(e);
        e.Lease = Guid.Empty; e.Owner = Guid.Empty; e.Sequence = 0;
    }
    private static void ResetDevice(Entry e)
    {
        try { e.Device!.Submit(default); }
        finally { if (e.Configuration.ChatPadEnabled) e.Device!.SubmitChatPad(default); }
    }
    private static void RequireDevice(Entry e)
    {
        if (e.Device == null) throw new GhostPadException(ErrorCode.Disconnected, "Controller is disconnected.");
    }
    private static void RequireLease(Entry e, Request r, Guid session)
    {
        RequireDevice(e);
        if (e.Lease == Guid.Empty || e.Lease != r.Lease || e.Owner != session || e.Generation != r.Generation)
            throw new GhostPadException(ErrorCode.InvalidLease, "Writer expired, disconnected, or belongs to another session.");
    }
    private static void Disconnect(Entry e)
    {
        if (e.Device == null) return;
        ResetLease(e); e.Device.Dispose(); e.Device = null; e.Generation = Guid.Empty;
    }
    private static ControllerInfo Snapshot(Entry e) => new(e.Configuration.Id, e.Configuration.Name,
        e.Configuration.AutoConnect, e.Device != null, e.Generation, e.Lease != Guid.Empty, e.Error);
    private static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || name.Any(char.IsControl))
            throw new GhostPadException(ErrorCode.InvalidArgument, "Controller name must contain 1-80 printable characters.");
    }
    public void Dispose()
    {
        Entry[] entries;
        lock (_gate) entries = _entries.Values.ToArray();
        List<Exception> errors = [];
        foreach (var e in entries)
            try { lock (e.Gate) Disconnect(e); }
            catch (Exception ex) { errors.Add(ex); }
        try { _provider.Dispose(); } catch (Exception ex) { errors.Add(ex); }
        if (errors.Count != 0) throw new AggregateException("Controller cleanup failed.", errors);
    }
}
