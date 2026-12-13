using EightBitDo.Hid;
using EightBitDo.Protocol;

namespace EightBitDo.Tests;

public class LengthPrefixTests
{
    sealed class Capture : IReportTransport
    {
        public byte[]? Last;
        public void Write(ReadOnlySpan<byte> r) => Last = r.ToArray();
        public int Read(Span<byte> b, int t) => 0;
        public void Dispose() { }
    }

    [Fact]
    public void Inserts_length_byte_after_report_id()
    {
        var cap = new Capture();
        new LengthPrefixTransport(cap).Write(Frame.Plain(Cmd.Version));
        Assert.Equal(64, cap.Last!.Length);
        Assert.Equal(0x81, cap.Last[0]);
        Assert.Equal(0x11, cap.Last[1]);                         // DLL: commit (16-byte header) → 0x11
        Assert.Equal(new byte[] { 0x04, 0x00, 0x01 }, cap.Last[2..5]);
    }

    [Fact]
    public void Length_counts_payload()
    {
        var cap = new Capture();
        new LengthPrefixTransport(cap).Write(Frame.Request(Cmd.WriteConfig, 0, new byte[10], 100, 0));
        Assert.Equal(0x11 + 10, cap.Last![1]);
        Assert.Equal(0, cap.Last[2 + Frame.HeaderSize - 1 + 10]);   // nothing beyond the payload
    }

    [Fact]
    public void Full_45_byte_chunk_fills_the_report()
    {
        // Ultimate Software V1 on the cable: n = 0x3e, last payload byte at index 63
        var cap = new Capture();
        var data = Enumerable.Repeat((byte)0xAB, 45).ToArray();
        new LengthPrefixTransport(cap).Write(Frame.Request(Cmd.WriteConfig, 0, data, 0x674, 0));
        Assert.Equal(0x3e, cap.Last![1]);
        Assert.Equal(0xAB, cap.Last[63]);
    }
}
