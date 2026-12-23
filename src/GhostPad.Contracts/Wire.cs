using System.Buffers.Binary;
using System.Text;

namespace GhostPad;

public static class Wire
{
    public const string PipeName = "GhostPad.v1";
    public const int MaxFrame = 65536;
    public const ushort Version = 1;

    public static byte[] Encode(Request request)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8);
        w.Write(Version); w.Write((byte)request.Operation);
        w.Write(request.Controller.ToByteArray()); w.Write(request.Lease.ToByteArray()); w.Write(request.Generation.ToByteArray());
        w.Write(request.Sequence); w.Write((uint)request.State.Buttons); w.Write((byte)request.State.DPad);
        w.Write(request.State.LeftX); w.Write(request.State.LeftY); w.Write(request.State.RightX); w.Write(request.State.RightY);
        w.Write(request.State.LeftTrigger); w.Write(request.State.RightTrigger);
        WriteText(w, request.Name); w.Write(request.AutoConnect);
        if (request.Operation == Operation.SubmitChatPad)
        {
            w.Write((byte)request.ChatPad.Modifiers);
            w.Write(request.ChatPad.Key1); w.Write(request.ChatPad.Key2); w.Write(request.ChatPad.Key3);
            w.Write(request.ChatPad.Key4); w.Write(request.ChatPad.Key5); w.Write(request.ChatPad.Key6);
        }
        return stream.ToArray();
    }

    public static Request DecodeRequest(byte[] data)
    {
        using var stream = new MemoryStream(data);
        using var r = new BinaryReader(stream, Encoding.UTF8);
        CheckVersion(r);
        var operation = (Operation)r.ReadByte();
        if (!Enum.IsDefined(operation)) throw new InvalidDataException("Unknown operation.");
        var id = ReadGuid(r); var lease = ReadGuid(r); var generation = ReadGuid(r);
        var sequence = r.ReadUInt64();
        var state = new GamepadState((Buttons)r.ReadUInt32(), (DPad)r.ReadByte(),
            r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        var name = ReadText(r); var autoConnect = r.ReadBoolean();
        var chatPad = operation == Operation.SubmitChatPad
            ? new ChatPadState((ChatPadModifiers)r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte())
            : default;
        if (stream.Position != stream.Length) throw new InvalidDataException("Trailing request bytes.");
        return new(operation, id, lease, generation, sequence, state, name, autoConnect, chatPad);
    }

    public static byte[] Encode(Response response)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8);
        w.Write(Version); w.Write((int)response.Code); WriteText(w, response.Message);
        w.Write(response.Lease.ToByteArray()); w.Write(response.Generation.ToByteArray());
        var controllers = response.Controllers ?? [];
        w.Write(controllers.Length);
        foreach (var c in controllers)
        {
            w.Write(c.Id.ToByteArray()); WriteText(w, c.Name); w.Write(c.AutoConnect); w.Write(c.Connected);
            w.Write(c.Generation.ToByteArray()); w.Write(c.HasWriter); WriteText(w, c.Error);
        }
        var output = response.Output ?? [];
        w.Write(output.Length);
        foreach (var p in output)
        {
            w.Write(p.Sequence); w.Write(p.Source); w.Write(p.ReportId); w.Write(p.Data.Length); w.Write(p.Data);
        }
        return stream.ToArray();
    }

    public static Response DecodeResponse(byte[] data)
    {
        using var stream = new MemoryStream(data);
        using var r = new BinaryReader(stream, Encoding.UTF8);
        CheckVersion(r);
        var code = (ErrorCode)r.ReadInt32();
        if (!Enum.IsDefined(code)) throw new InvalidDataException("Unknown error code.");
        var message = ReadText(r); var lease = ReadGuid(r); var generation = ReadGuid(r);
        int count = ReadCount(r, 4);
        var controllers = new ControllerInfo[count];
        for (int i = 0; i < count; i++)
            controllers[i] = new(ReadGuid(r), ReadText(r), r.ReadBoolean(), r.ReadBoolean(), ReadGuid(r), r.ReadBoolean(), ReadText(r));
        count = ReadCount(r, 64);
        var output = new OutputReport[count];
        for (int i = 0; i < count; i++)
        {
            var sequence = r.ReadUInt32(); var source = r.ReadByte(); var reportId = r.ReadByte();
            int size = ReadCount(r, 256); var bytes = r.ReadBytes(size);
            if (bytes.Length != size) throw new EndOfStreamException();
            output[i] = new(sequence, source, reportId, bytes);
        }
        if (stream.Position != stream.Length) throw new InvalidDataException("Trailing response bytes.");
        return new(code, message, lease, generation, controllers, output);
    }

    public static async Task WriteFrameAsync(Stream stream, byte[] payload, CancellationToken cancellation = default)
    {
        if (payload.Length is <= 0 or > MaxFrame) throw new InvalidDataException("Invalid frame size.");
        var header = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, cancellation);
        await stream.WriteAsync(payload, cancellation);
        await stream.FlushAsync(cancellation);
    }

    public static async Task<byte[]> ReadFrameAsync(Stream stream, CancellationToken cancellation = default)
    {
        var header = new byte[4]; await stream.ReadExactlyAsync(header, cancellation);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaxFrame) throw new InvalidDataException("Invalid frame size.");
        var payload = new byte[length]; await stream.ReadExactlyAsync(payload, cancellation);
        return payload;
    }

    private static void CheckVersion(BinaryReader r)
    {
        if (r.ReadUInt16() != Version) throw new InvalidDataException("Incompatible protocol version.");
    }
    private static Guid ReadGuid(BinaryReader r)
    {
        var bytes = r.ReadBytes(16);
        if (bytes.Length != 16) throw new EndOfStreamException();
        return new(bytes);
    }
    private static int ReadCount(BinaryReader r, int max)
    {
        int count = r.ReadInt32();
        if (count < 0 || count > max) throw new InvalidDataException("Invalid collection size.");
        return count;
    }
    private static void WriteText(BinaryWriter w, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > 4096) throw new InvalidDataException("Text exceeds protocol limit.");
        w.Write(bytes.Length); w.Write(bytes);
    }
    private static string ReadText(BinaryReader r)
    {
        int length = ReadCount(r, 4096); var bytes = r.ReadBytes(length);
        if (bytes.Length != length) throw new EndOfStreamException();
        return new UTF8Encoding(false, true).GetString(bytes);
    }
}
