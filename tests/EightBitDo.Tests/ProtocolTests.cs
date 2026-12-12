using EightBitDo.Protocol;

namespace EightBitDo.Tests;

public class ProtocolTests
{
    [Fact]
    public void Crc16Modbus_StandardCheckValue() =>
        Assert.Equal(0x4B37, Crc16Modbus.Compute("123456789"u8));

    [Fact]
    public void Crc_OfEmptyPayload_IsInit() => Assert.Equal(0xFFFF, Crc16Modbus.Compute([]));

    [Fact]
    public void Request_HeaderLayout()
    {
        var f = Frame.Request(Cmd.WriteConfig, 0, new byte[] { 1, 2, 3 }, 0x92C, 0x2D);
        Assert.Equal(64, f.Length);
        Assert.Equal(new byte[] { 0x81, 0x04, 0x01, 0x00, 0x00, 0x00, 0x03, 0x00 }, f[..8]);
        Assert.Equal(new byte[] { 0x2C, 0x09, 0, 0, 0x2D, 0, 0, 0, 1, 2, 3 }, f[10..21]);
    }

    [Fact]
    public void Plain_MatchesWindowsCommitFrame()
    {
        var f = Frame.Plain(Cmd.Commit, Cmd.CommitSub);
        Assert.Equal(new byte[] { 0x81, 0x04, 0x06, 0x00, 0x23, 0x01 }, f[..6]);
        Assert.All(f[6..], b => Assert.Equal(0, b));
    }

    [Fact]
    public void EraseMacro_MatchesCapturedFrame()
    {
        // captured: 81 04 04 01 00 03 00 10 00 00 00 00 00 00 00 00 00 00
        var f = Frame.Request(Cmd.EraseMacro, 0x0300, default, 0, 0, lengthField: 4096, crcField: 0);
        Assert.Equal(Convert.FromHexString("8104040100030010000000000000000000000"[..36]), f[..18]);
    }

    [Fact]
    public void Response_UsesOnlyLow16BitsOfLength()
    {
        var r = new byte[64];
        r[0] = 0x02; r[1] = 0x04; r[2] = 4; r[4] = 0x01; r[6] = 0x2D; r[8] = 0xE0; r[9] = 0x01;
        var resp = Response.TryParse(r)!.Value;
        Assert.Equal(Cmd.WriteConfig, resp.Cmd);
        Assert.Equal(45, resp.Length);
    }

    /// <summary>All WRITE frames of the Windows A/B capture, rebuilt from the image they wrote.</summary>
    [FixtureFact("captures/REFERENZ_windows_abswap_hid.log")]
    public void WriteFrames_MatchWindowsCapture()
    {
        var frames = HidLog.Writes("captures/REFERENZ_windows_abswap_hid.log")
            .Where(f => f[2] == 0x01 && f[3] == 0x00).ToList();
        Assert.Equal(53, frames.Count);
        var image = new byte[0x92C];
        foreach (var f in frames)
        {
            int len = f[6], off = BitConverter.ToInt32(f, 14);
            Array.Copy(f, 18, image, off, len);
        }
        foreach (var f in frames)
        {
            int len = f[6], off = BitConverter.ToInt32(f, 14);
            var ours = Frame.Request(Cmd.WriteConfig, 0, image.AsSpan(off, len), 0x92C, (uint)off);
            Assert.Equal(f[..(18 + len)], ours[..(18 + len)]);
        }
    }
}

internal static class HidLog
{
    /// <summary>Output reports (81 04 …) from a hidlog capture.</summary>
    public static IEnumerable<byte[]> Writes(string rel)
    {
        foreach (var line in File.ReadLines(Fixtures.Path_(rel)!))
        {
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 7 || p[2] != "W" || p[5] != "81" || p[6] != "04") continue;
            yield return Convert.FromHexString(string.Concat(p.Skip(5)));
        }
    }
}
