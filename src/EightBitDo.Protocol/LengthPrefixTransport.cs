using System.Buffers.Binary;
using EightBitDo.Hid;

namespace EightBitDo.Protocol;

/// <summary>
/// Framing "with length byte" (Ultimate BT dock 2dc8:3109 and others, re/PROTOCOL.md):
/// <c>81 | n | 04 | header | payload</c>, n = header + payload + 1. Answers come unchanged, so only writes are adapted.
/// One byte less room: payloads of more than 44 bytes are rejected instead of being cut.
/// </summary>
public sealed class LengthPrefixTransport(IReportTransport inner) : IReportTransport
{
    public const int MaxPayload = Frame.MaxPayload - 1;

    public void Write(ReadOnlySpan<byte> frame)
    {
        // payload length: the frame's len field, unless the crc field says "no payload" (0 = plain, 0xFFFF = empty)
        ushort len = BinaryPrimitives.ReadUInt16LittleEndian(frame[6..]);
        ushort crc = BinaryPrimitives.ReadUInt16LittleEndian(frame[8..]);
        int payload = crc is 0 or 0xFFFF ? 0 : len;
        if (payload > MaxPayload) throw new ArgumentException($"höchstens {MaxPayload} Datenbytes mit Längenbyte");
        var f = new byte[Frame.ReportSize];
        f[0] = frame[0];
        f[1] = (byte)(Frame.HeaderSize + payload);
        frame.Slice(1, Frame.HeaderSize - 1 + payload).CopyTo(f.AsSpan(2));
        inner.Write(f);
    }

    public int Read(Span<byte> buffer, int timeoutMs) => inner.Read(buffer, timeoutMs);
    public void Dispose() => inner.Dispose();
}
