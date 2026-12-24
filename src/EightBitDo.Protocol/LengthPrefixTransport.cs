using System.Buffers.Binary;
using EightBitDo.Hid;

namespace EightBitDo.Protocol;

/// <summary>
/// Framing "with length byte" (Ultimate BT dock 2dc8:3109 and others, re/PROTOCOL.md):
/// <c>81 | n | 04 | header | payload</c>, n = 0x04 marker + 16-byte header + payload. Answers come unchanged, so only writes are adapted.
/// 45 payload bytes still fit (2 + 0x11 + 45 = 64), as the Ultimate Software V1 sends them; the dock's DLL used 44.
/// </summary>
public sealed class LengthPrefixTransport(IReportTransport inner) : IReportTransport
{
    public const int MaxPayload = Frame.MaxPayload;

    public void Write(ReadOnlySpan<byte> frame)
    {
        // only the two write commands carry data; elsewhere len is the wanted size. The crc field cannot tell them apart:
        // 0 and 0xFFFF are also valid checksums of real data
        ushort cmd = BinaryPrimitives.ReadUInt16LittleEndian(frame[2..]);
        ushort len = BinaryPrimitives.ReadUInt16LittleEndian(frame[6..]);
        int payload = cmd is Cmd.WriteConfig or Cmd.WriteMacro ? len : 0;
        if (payload > MaxPayload) throw new ArgumentException($"höchstens {MaxPayload} Datenbytes mit Längenbyte");
        var f = new byte[Frame.ReportSize];
        f[0] = frame[0];
        f[1] = (byte)(Frame.HeaderSize - 1 + payload);   // 0x04 + 16-byte header + payload (DLL FUN_1040d290: n + 1)
        frame.Slice(1, Frame.HeaderSize - 1 + payload).CopyTo(f.AsSpan(2));
        inner.Write(f);
    }

    public int Read(Span<byte> buffer, int timeoutMs) => inner.Read(buffer, timeoutMs);
    public void Dispose() => inner.Dispose();
}
