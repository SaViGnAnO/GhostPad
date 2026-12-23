namespace GhostPad;

[Flags]
public enum Buttons : uint
{
    None = 0, South = 1, East = 2, West = 4, North = 8,
    LeftShoulder = 16, RightShoulder = 32, View = 64, Menu = 128,
    LeftStick = 256, RightStick = 512
}

public enum DPad : byte { Neutral, Up, UpRight, Right, DownRight, Down, DownLeft, Left, UpLeft }
public enum ErrorCode { Success, InvalidArgument, NotFound, Disconnected, WriterBusy, InvalidLease, StaleSequence, ProviderFailure, Capacity, ProtocolError }
public enum Operation : byte { List = 1, Create, Delete, Connect, Disconnect, Acquire, Release, Submit, Reset, Heartbeat, Configure, ChatPadStatus, ConfigureChatPad, SubmitChatPad }

[Flags]
public enum ChatPadModifiers : byte
{
    None = 0, LeftControl = 1, LeftShift = 2, LeftAlt = 4, LeftGui = 8,
    RightControl = 16, RightShift = 32, RightAlt = 64, RightGui = 128
}

public readonly record struct ChatPadState(ChatPadModifiers Modifiers = ChatPadModifiers.None,
    byte Key1 = 0, byte Key2 = 0, byte Key3 = 0, byte Key4 = 0, byte Key5 = 0, byte Key6 = 0)
{
    public void Validate()
    {
        var keys = new[] { Key1, Key2, Key3, Key4, Key5, Key6 };
        if (keys.Any(k => k != 0 && (k < 4 || k > 0xdd)) ||
            keys.Where(k => k != 0).Distinct().Count() != keys.Count(k => k != 0))
            throw new GhostPadException(ErrorCode.InvalidArgument, "Chat pad keys must be distinct HID keyboard usages from 0x04 to 0xDD; use modifiers for modifier keys.");
    }
}

public readonly record struct GamepadState(
    Buttons Buttons = Buttons.None, DPad DPad = DPad.Neutral,
    float LeftX = 0, float LeftY = 0, float RightX = 0, float RightY = 0,
    float LeftTrigger = 0, float RightTrigger = 0)
{
    public void Validate()
    {
        if (((uint)Buttons & ~1023u) != 0 || (byte)DPad > 8)
            throw new GhostPadException(ErrorCode.InvalidArgument, "Unsupported button bits or D-pad direction.");
        foreach (var value in new[] { LeftX, LeftY, RightX, RightY })
            if (!float.IsFinite(value) || value < -1 || value > 1)
                throw new GhostPadException(ErrorCode.InvalidArgument, "Stick values must be finite and in [-1, 1].");
        foreach (var value in new[] { LeftTrigger, RightTrigger })
            if (!float.IsFinite(value) || value < 0 || value > 1)
                throw new GhostPadException(ErrorCode.InvalidArgument, "Trigger values must be finite and in [0, 1].");
    }
}

public sealed class GhostPadException(ErrorCode code, string message) : Exception(message)
{
    public ErrorCode Code { get; } = code;
}

public sealed record ControllerInfo(Guid Id, string Name, bool AutoConnect, bool Connected,
    Guid Generation, bool HasWriter, string Error);
public sealed record OutputReport(uint Sequence, byte Source, byte ReportId, byte[] Data);
public sealed record Request(Operation Operation, Guid Controller = default, Guid Lease = default,
    Guid Generation = default, ulong Sequence = 0, GamepadState State = default,
    string Name = "", bool AutoConnect = false, ChatPadState ChatPad = default);
public sealed record Response(ErrorCode Code, string Message = "", Guid Lease = default,
    Guid Generation = default, ControllerInfo[]? Controllers = null, OutputReport[]? Output = null);
