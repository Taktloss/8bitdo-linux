using System.Buffers.Binary;

namespace EightBitDo.Protocol;

/// <summary>Command ids of the "Advance" protocol (see re/PROTOCOL.md).</summary>
public static class Cmd
{
    public const ushort WriteConfig = 0x0001;
    public const ushort ReadConfig = 0x0002;
    public const ushort KeyPoll = 0x0003;
    public const ushort Commit = 0x0006;
    public const ushort ReportState = 0x0007;
    public const ushort MemRead = 0x000B;
    public const ushort StartConfig = 0x0013;
    public const ushort PreRead = 0x0014;
    public const ushort Version = 0x0100;
    public const ushort ReadMacro = 0x0102;
    public const ushort WriteMacro = 0x0103;
    public const ushort EraseMacro = 0x0104;
    public const ushort Connected = 0x0120;

    public const ushort CommitSub = 0x0123;
    public const ushort ReportsPause = 0x0000;
    public const ushort ReportsResume = 0x0001;
    public const ushort ReportsLive = 0xAA01;
}

/// <summary>
/// Request: <c>81 04 | u16 cmd | u16 sub | u16 len | u16 crc | u32 total | u32 offset | payload</c>, padded to 64.
/// Response: <c>02 04 | u16 kind=4 | u16 cmd | u16 len | u16 ? | u32 total | u32 offset | data@18</c>.
/// </summary>
public static class Frame
{
    public const int ReportSize = 64;
    public const int HeaderSize = 18;
    public const int MaxPayload = 45;            // 0x2D, ReportSize - HeaderSize - 1
    public const byte OutReportId = 0x81;
    public const byte InReportId = 0x02;
    public const byte Marker = 0x04;

    public static byte[] Request(ushort cmd, ushort sub = 0, ReadOnlySpan<byte> payload = default,
                                 uint total = 0, uint offset = 0, ushort? lengthField = null, ushort? crcField = null)
    {
        if (payload.Length > MaxPayload) throw new ArgumentException("payload > 45 Byte", nameof(payload));
        var f = new byte[ReportSize];
        f[0] = OutReportId;
        f[1] = Marker;
        var s = f.AsSpan(2);
        BinaryPrimitives.WriteUInt16LittleEndian(s[0..], cmd);
        BinaryPrimitives.WriteUInt16LittleEndian(s[2..], sub);
        BinaryPrimitives.WriteUInt16LittleEndian(s[4..], lengthField ?? (ushort)payload.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(s[6..], crcField ?? (payload.IsEmpty ? (ushort)0xFFFF : Crc16Modbus.Compute(payload)));
        BinaryPrimitives.WriteUInt32LittleEndian(s[8..], total);
        BinaryPrimitives.WriteUInt32LittleEndian(s[12..], offset);
        payload.CopyTo(f.AsSpan(HeaderSize));
        return f;
    }

    /// <summary>Header-only frame (cmd + sub, rest zero) as the Windows software sends for commit/reportstate.</summary>
    public static byte[] Plain(ushort cmd, ushort sub = 0) =>
        Request(cmd, sub, default, 0, 0, lengthField: 0, crcField: 0);
}

/// <summary>Parsed input report 02 04 …</summary>
public readonly record struct Response(ushort Kind, ushort Cmd, ushort Length, uint Total, uint Offset, byte[] Data)
{
    public static Response? TryParse(ReadOnlySpan<byte> r)
    {
        if (r.Length < Frame.HeaderSize || r[0] != Frame.InReportId || r[1] != Frame.Marker) return null;
        ushort kind = BinaryPrimitives.ReadUInt16LittleEndian(r[2..]);
        ushort cmd = BinaryPrimitives.ReadUInt16LittleEndian(r[4..]);
        ushort len = BinaryPrimitives.ReadUInt16LittleEndian(r[6..]);   // only the low 16 bits count!
        uint total = BinaryPrimitives.ReadUInt32LittleEndian(r[10..]);
        uint off = BinaryPrimitives.ReadUInt32LittleEndian(r[14..]);
        int n = Math.Min(len, r.Length - Frame.HeaderSize);
        return new Response(kind, cmd, len, total, off, r.Slice(Frame.HeaderSize, n).ToArray());
    }
}
