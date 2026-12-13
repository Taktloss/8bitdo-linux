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
        Assert.Equal(Frame.HeaderSize, cap.Last[1]);            // 17 header bytes after the ID + 1
        Assert.Equal(new byte[] { 0x04, 0x00, 0x01 }, cap.Last[2..5]);
    }

    [Fact]
    public void Length_counts_payload()
    {
        var cap = new Capture();
        new LengthPrefixTransport(cap).Write(Frame.Request(Cmd.WriteConfig, 0, new byte[10], 100, 0));
        Assert.Equal(Frame.HeaderSize + 10, cap.Last![1]);
        Assert.Equal(0, cap.Last[2 + Frame.HeaderSize - 1 + 10]);   // nothing beyond the payload
    }

    [Fact]
    public void Rejects_frames_that_would_lose_bytes() =>
        Assert.Throws<ArgumentException>(() =>
            new LengthPrefixTransport(new Capture()).Write(Frame.Request(Cmd.WriteConfig, 0, new byte[45], 100, 0)));
}
