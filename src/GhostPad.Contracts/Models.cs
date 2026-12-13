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
public enum Operation : byte { List = 1, Create, Delete, Connect, Disconnect, Acquire, Release, Submit, Reset, Heartbeat, Configure }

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
    string Name = "", bool AutoConnect = false);
public sealed record Response(ErrorCode Code, string Message = "", Guid Lease = default,
    Guid Generation = default, ControllerInfo[]? Controllers = null, OutputReport[]? Output = null);
