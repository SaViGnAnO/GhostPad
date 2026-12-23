using GhostPad;
using GhostPad.Core;
using Xunit;

namespace GhostPad.Tests;

public sealed class ControllerTests
{
    [Fact]
    public void LeaseIsExclusiveBoundToSessionAndGenerationAndRejectsReplay()
    {
        using var f = new Fixture();
        var lease = f.Manager.Execute(new(Operation.Acquire, f.Id), f.Session);
        Assert.Equal(ErrorCode.WriterBusy, Assert.Throws<GhostPadException>(
            () => f.Manager.Execute(new(Operation.Acquire, f.Id), Guid.NewGuid())).Code);
        var request = new Request(Operation.Submit, f.Id, lease.Lease, lease.Generation, 1, new(Buttons: Buttons.South));
        Assert.Equal(ErrorCode.InvalidLease, Assert.Throws<GhostPadException>(
            () => f.Manager.Execute(request, Guid.NewGuid())).Code);
        f.Manager.Execute(request, f.Session);
        Assert.Equal(ErrorCode.StaleSequence, Assert.Throws<GhostPadException>(
            () => f.Manager.Execute(request, f.Session)).Code);
        f.Manager.Execute(new(Operation.Disconnect, f.Id), f.Session);
        f.Manager.Execute(new(Operation.Connect, f.Id), f.Session);
        Assert.Equal(ErrorCode.InvalidLease, Assert.Throws<GhostPadException>(
            () => f.Manager.Execute(request with { Sequence = 2 }, f.Session)).Code);
    }

    [Fact]
    public void WriterLossResetsButDoesNotDisconnectAndIdleLeaseExpires()
    {
        using var f = new Fixture();
        var lease = f.Manager.Execute(new(Operation.Acquire, f.Id), f.Session);
        f.Manager.Execute(new(Operation.Submit, f.Id, lease.Lease, lease.Generation, 1,
            new(Buttons: Buttons.North, LeftTrigger: 1)), f.Session);
        f.Clock.Advance(TimeSpan.FromSeconds(1));
        f.Manager.Sweep();
        Assert.Equal(default, f.Provider.Device.State);
        Assert.True(f.Manager.List()[0].Connected);
        Assert.False(f.Manager.List()[0].HasWriter);
        f.Manager.Execute(new(Operation.Acquire, f.Id), f.Session);
        f.Manager.ReleaseSession(f.Session);
        Assert.False(f.Manager.List()[0].HasWriter);
    }

    [Fact]
    public void InvalidStateNeverReachesProviderAndConfigurationFailureIsAtomic()
    {
        using var f = new Fixture();
        var lease = f.Manager.Execute(new(Operation.Acquire, f.Id), f.Session);
        Assert.Throws<GhostPadException>(() => f.Manager.Execute(new(Operation.Submit, f.Id,
            lease.Lease, lease.Generation, 1, new(LeftX: float.NaN)), f.Session));
        Assert.Equal(default, f.Provider.Device.State);
        f.Store.FailSave = true;
        Assert.Throws<IOException>(() => f.Manager.Execute(new(Operation.Create, Name: "Second"), f.Session));
        Assert.Single(f.Manager.List());
    }

    [Fact]
    public void ProtocolRejectsMalformedFramesAndRoundTripsCompleteState()
    {
        var request = new Request(Operation.Submit, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 42,
            new(Buttons.South | Buttons.Menu, DPad.DownLeft, -1, 1, .5f, -.5f, 1, .25f));
        Assert.Equal(request, Wire.DecodeRequest(Wire.Encode(request)));
        Assert.Throws<InvalidDataException>(() => Wire.DecodeRequest([2, 0]));
        Assert.Throws<EndOfStreamException>(() => Wire.DecodeRequest(Wire.Encode(request)[..^1]));
        Assert.Throws<InvalidDataException>(() => Wire.DecodeRequest([.. Wire.Encode(request), 0]));
    }

    [Fact]
    public void ChatPadConfigurationIsPersistentAndRequiresDisconnection()
    {
        using var f = new Fixture();
        Assert.Equal("disabled", f.Manager.Execute(new(Operation.ChatPadStatus, f.Id), f.Session).Message);
        Assert.Throws<GhostPadException>(() => f.Manager.Execute(new(Operation.ConfigureChatPad, f.Id, AutoConnect: true), f.Session));
        f.Manager.Execute(new(Operation.Disconnect, f.Id), f.Session);
        f.Store.FailSave = true;
        Assert.Throws<IOException>(() => f.Manager.Execute(new(Operation.ConfigureChatPad, f.Id, AutoConnect: true), f.Session));
        Assert.Equal("disabled", f.Manager.Execute(new(Operation.ChatPadStatus, f.Id), f.Session).Message);
        f.Store.FailSave = false;
        f.Manager.Execute(new(Operation.ConfigureChatPad, f.Id, AutoConnect: true), f.Session);
        Assert.True(Assert.Single(f.Store.Controllers).ChatPadEnabled);
        f.Manager.Execute(new(Operation.Connect, f.Id), f.Session);
        Assert.True(f.Provider.ChatPadEnabled);
    }

    [Fact]
    public void ChatPadSharesLeaseAndSequenceAndReleasesOnExpiry()
    {
        using var f = new Fixture();
        var oldLease = f.Manager.Execute(new(Operation.Acquire, f.Id), f.Session);
        Assert.Throws<GhostPadException>(() => f.Manager.Execute(
            new(Operation.SubmitChatPad, f.Id, oldLease.Lease, oldLease.Generation, 1, ChatPad: new(Key1: 4)), f.Session));
        f.Manager.Execute(new(Operation.Disconnect, f.Id), f.Session);
        f.Manager.Execute(new(Operation.ConfigureChatPad, f.Id, AutoConnect: true), f.Session);
        f.Manager.Execute(new(Operation.Connect, f.Id), f.Session);
        var lease = f.Manager.Execute(new(Operation.Acquire, f.Id), f.Session);
        var request = new Request(Operation.SubmitChatPad, f.Id, lease.Lease, lease.Generation, 1,
            ChatPad: new(ChatPadModifiers.LeftShift, Key1: 4));
        Assert.Equal(request, Wire.DecodeRequest(Wire.Encode(request)));
        Assert.Throws<EndOfStreamException>(() => Wire.DecodeRequest(Wire.Encode(request)[..^1]));
        Assert.Throws<GhostPadException>(() => f.Manager.Execute(request, Guid.NewGuid()));
        Assert.Throws<GhostPadException>(() => f.Manager.Execute(request with { ChatPad = new(Key1: 4, Key2: 4) }, f.Session));
        f.Manager.Execute(request, f.Session);
        Assert.Equal(request.ChatPad, f.Provider.Device.ChatPad);
        Assert.Equal(ErrorCode.StaleSequence, Assert.Throws<GhostPadException>(() =>
            f.Manager.Execute(new(Operation.Submit, f.Id, lease.Lease, lease.Generation, 1), f.Session)).Code);
        f.Clock.Advance(TimeSpan.FromSeconds(1));
        f.Manager.Sweep();
        Assert.Equal(default, f.Provider.Device.ChatPad);
        Assert.False(f.Manager.List()[0].HasWriter);
    }

    [Theory]
    [InlineData(Operation.Release)]
    [InlineData(Operation.Reset)]
    [InlineData(Operation.Disconnect)]
    [InlineData(Operation.List)]
    public void ChatPadKeysAreReleasedOnCleanup(Operation cleanup)
    {
        using var f = new Fixture();
        f.Manager.Execute(new(Operation.Disconnect, f.Id), f.Session);
        f.Manager.Execute(new(Operation.ConfigureChatPad, f.Id, AutoConnect: true), f.Session);
        f.Manager.Execute(new(Operation.Connect, f.Id), f.Session);
        var lease = f.Manager.Execute(new(Operation.Acquire, f.Id), f.Session);
        f.Manager.Execute(new(Operation.SubmitChatPad, f.Id, lease.Lease, lease.Generation, 1,
            ChatPad: new(ChatPadModifiers.LeftControl, Key1: 4)), f.Session);
        if (cleanup == Operation.List) f.Manager.ReleaseSession(f.Session);
        else f.Manager.Execute(new(cleanup, f.Id, lease.Lease, lease.Generation), f.Session);
        Assert.Equal(default, f.Provider.Device.ChatPad);
    }

    [Fact]
    public void ChatPadResetIsAttemptedWhenGamepadResetFails()
    {
        using var f = new Fixture();
        f.Manager.Execute(new(Operation.Disconnect, f.Id), f.Session);
        f.Manager.Execute(new(Operation.ConfigureChatPad, f.Id, AutoConnect: true), f.Session);
        f.Manager.Execute(new(Operation.Connect, f.Id), f.Session);
        var lease = f.Manager.Execute(new(Operation.Acquire, f.Id), f.Session);
        f.Manager.Execute(new(Operation.SubmitChatPad, f.Id, lease.Lease, lease.Generation, 1, ChatPad: new(Key1: 4)), f.Session);
        f.Provider.Device.FailGamepad = true;
        Assert.Throws<IOException>(() => f.Manager.Execute(new(Operation.Release, f.Id, lease.Lease, lease.Generation), f.Session));
        Assert.Equal(default, f.Provider.Device.ChatPad);
        f.Provider.Device.FailGamepad = false;
    }

    [Fact]
    public void OldConfigurationDefaultsChatPadToDisabled()
    {
        var json = """[{"Id":"c874d27e-fbc1-4f3f-a567-71cc892eec11","Name":"Pad","AutoConnect":true}]""";
        var controllers = System.Text.Json.JsonSerializer.Deserialize<ControllerConfiguration[]>(json)!;
        Assert.False(Assert.Single(controllers).ChatPadEnabled);
    }

    private sealed class Clock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan time) => _ticks += time.Ticks;
    }
    private sealed class Store : IConfigurationStore
    {
        public bool FailSave;
        public ControllerConfiguration[] Controllers = [];
        public ControllerConfiguration[] Load() => [];
        public void Save(ControllerConfiguration[] controllers) { if (FailSave) throw new IOException("Disk failure"); Controllers = controllers; }
    }
    private sealed class Device : IControllerDevice
    {
        public GamepadState State;
        public ChatPadState ChatPad;
        public bool FailGamepad;
        public void Submit(GamepadState state) { if (FailGamepad) throw new IOException("Gamepad failure"); State = state; }
        public void SubmitChatPad(ChatPadState state) => ChatPad = state;
        public OutputReport[] DrainOutput() => [];
        public void Dispose() { }
    }
    private sealed class Provider : IControllerProvider
    {
        public Device Device = new();
        public bool ChatPadEnabled;
        public IControllerDevice Connect(Guid id, bool chatPadEnabled) { ChatPadEnabled = chatPadEnabled; return Device; }
        public void Dispose() { }
    }
    private sealed class Fixture : IDisposable
    {
        public readonly Store Store = new();
        public readonly Clock Clock = new();
        public readonly Provider Provider = new();
        public readonly ControllerManager Manager;
        public readonly Guid Id, Session = Guid.NewGuid();
        public Fixture()
        {
            Manager = new(Provider, Store, Clock);
            Id = Manager.Execute(new(Operation.Create, Name: "Test"), Session).Controllers![0].Id;
            Manager.Execute(new(Operation.Connect, Id), Session);
        }
        public void Dispose() => Manager.Dispose();
    }
}
