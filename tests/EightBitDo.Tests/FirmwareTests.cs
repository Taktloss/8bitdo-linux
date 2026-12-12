using System.Buffers.Binary;
using EightBitDo.Firmware;
using Xunit;

namespace EightBitDo.Tests;

public class FirmwareTests
{
    /// <summary>Synthetic Pro 3 .dat with the real layout (header 0x600E + image, header 0x6009 + image).</summary>
    internal static byte[] MakePro3File(int size1 = 0x2810, int size2 = 0x1F20, uint ver = 0xCA)
    {
        var rnd = new Random(7);
        var f = new byte[2 * 0x1C + size1 + size2];
        void Header(int at, uint v, uint addr, int size, uint pid)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(at), v);
            BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(at + 4), addr);
            BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(at + 8), (uint)size);
            BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(at + 12), pid);
        }
        Header(0, 1, 0x40004000, size1, 0x600E);
        rnd.NextBytes(f.AsSpan(0x1C, size1));
        Header(0x1C + size1, ver, 0x01018000, size2, 0x6009);
        rnd.NextBytes(f.AsSpan(0x38 + size1, size2));
        return f;
    }

    [Fact]
    public void Crc16_MatchesModbusVectors()
    {
        Assert.Equal(0x4B37, Crc16.Compute("123456789"u8));
        Assert.Equal(0x7CED, Crc16.Compute(Enumerable.Range(0, 46).Select(i => (byte)i).ToArray()));
        Assert.Equal(0x3D9E, Crc16.Compute(Enumerable.Repeat((byte)0xCC, 20).ToArray()));
    }

    [Fact]
    public void Pro3File_ParsesBothImagesAndRejectsDamage()
    {
        var f = MakePro3File();
        var fw = FirmwareFile.Parse(f, FirmwareTarget.Pro3);
        Assert.Equal(0x600Eu, fw.Secondary!.Pid);
        Assert.Equal(0x6009u, fw.Main.Pid);
        Assert.Equal("2.02", fw.VersionText);
        Assert.Equal(f.AsSpan(0x38 + 0x2810, 0x1F20).ToArray(), fw.Main.Data);

        Assert.Throws<InvalidDataException>(() => FirmwareFile.Parse(f[..^1], FirmwareTarget.Pro3));
        var wrong = (byte[])f.Clone();
        wrong[0x0C] = 0x0A; // header 1 pid → 0x600A
        Assert.Throws<InvalidDataException>(() => FirmwareFile.Parse(wrong, FirmwareTarget.Pro3));
    }

    [Fact]
    public void Packet_HasDocumentedLayout()
    {
        var data = Enumerable.Range(0, 46).Select(i => (byte)i).ToArray();
        var p = new BootRequest(BootCmd.Write, Param: 0x1F200, Addr: 0x1234, Data: data).ToPayload();
        Assert.Equal(64, p.Length);
        Assert.Equal("05 03 00 00 00 2E 00 ED 7C 00 F2 01 00 34 12 00 00 00 01",
            string.Join(" ", p.Take(19).Select(b => b.ToString("X2"))));
        var reset = new BootRequest(BootCmd.Reset, Param: 8, LenField: 8, WithCrc: false).ToPayload();
        Assert.Equal("05 07 00 00 00 08 00 00 00 08 00", string.Join(" ", reset.Take(11).Select(b => b.ToString("X2"))));
    }

    [Fact]
    public void Reply_ParsesAppAndShiftedBootAnswers()
    {
        var r = new byte[64];
        r[0] = 0x05; r[3] = 0xC3; r[5] = 2; r[0x11] = 0x34; r[0x12] = 0x12;
        var a = BootReply.Parse(r, bootMode: false)!;
        Assert.Equal((0, 0xC3, 0x1234), (a.Status, a.Cmd, BinaryPrimitives.ReadUInt16LittleEndian(a.Data)));

        var s = new byte[64];
        s[1] = 0x05; s[4] = 0x08; s[6] = 2; s[0x12] = 0x09; s[0x13] = 0x60;
        var b = BootReply.Parse(s, bootMode: true)!;
        Assert.Equal((0, 0x08, 0x6009), (b.Status, b.Cmd, BinaryPrimitives.ReadUInt16LittleEndian(b.Data)));
        Assert.Null(BootReply.Parse(s, bootMode: false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pro3Flash_WritesBothImagesToTheirAreas(bool bootMode)
    {
        var fw = FirmwareFile.Parse(MakePro3File(), FirmwareTarget.Pro3);
        var dev = new SimulatedPro3(bootMode);
        var res = new Pro3Flasher(dev, fw).Run();

        uint mainBase = bootMode ? Pro3Flasher.BootMainBase : 0;
        Assert.Equal(fw.Main.Data, dev.ReadBack(mainBase, fw.Main.Size));
        Assert.Equal(fw.Secondary!.Data, dev.ReadBack(Pro3Flasher.SecondaryBase, fw.Secondary.Size));
        Assert.True(dev.Reset);
        Assert.Equal(BootCmd.SaveCodeBlock, dev.Requests[^2].Cmd);
        Assert.Equal(0, res.BlocksSkipped);
        // chunking restarts in every 4 KiB block: 89 × 46 + 2
        Assert.Equal(90, dev.Requests.Count(r => r.Cmd == BootCmd.Write && r.Addr >= Pro3Flasher.SecondaryBase
                                                 && r.Addr < Pro3Flasher.SecondaryBase + 0x1000));
    }

    [Fact]
    public void Pro3Flash_SkipsUnchangedBlocksLikeTheOriginal()
    {
        var fw = FirmwareFile.Parse(MakePro3File(), FirmwareTarget.Pro3);
        var dev = new SimulatedPro3();
        dev.Preload(0, fw.Main.Data);
        // preloaded data must be erasable again for rewritten blocks: the simulator erases on cmd 4
        var res = new Pro3Flasher(dev, fw).Run();
        // the last partial block never matches (file side padded with 0xCC, flash with 0xFF) – same as the DLL
        Assert.Equal(1, res.BlocksSkipped);
        Assert.Equal(fw.Main.Data, dev.ReadBack(0, fw.Main.Size));
    }

    [Fact]
    public void Pro3Flash_RefusesUnknownBootAddress()
    {
        var f = MakePro3File();
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(0x1C + 0x2810 + 4), 0x00000000);
        var fw = FirmwareFile.Parse(f, FirmwareTarget.Pro3);
        var dev = new SimulatedPro3(bootMode: true);
        Assert.Throws<InvalidDataException>(() => new Pro3Flasher(dev, fw).Run());
        Assert.Empty(dev.Requests);
    }
}

public class BootLinkTests
{
    private sealed class FakeHid(byte[] answer) : EightBitDo.Hid.IReportTransport
    {
        public List<byte[]> Written { get; } = [];
        public void Write(ReadOnlySpan<byte> report) => Written.Add(report.ToArray());
        public int Read(Span<byte> buffer, int timeoutMs) { answer.CopyTo(buffer); return answer.Length; }
        public void Dispose() { }
    }

    [Fact]
    public void BootMode_WritesWithoutReportIdAndParsesShiftedAnswer()
    {
        // real answer of the Pro 3 bootloader (0x3208) to the boot-PID query, 5.12.2026
        var answer = Convert.FromHexString("0005000008000400" + "03A6040000000000" + "0000096000000000" + new string('0', 80));
        var hid = new FakeHid(answer);
        var link = new HidBootLink(hid, bootMode: true);
        var r = link.Exchange(new BootRequest(BootCmd.BootPid, Param: 2, LenField: 2, WithCrc: false));
        Assert.NotNull(r);
        Assert.Equal(65, hid.Written[0].Length);
        Assert.Equal("00 05 08 00 00 00 02 00 00 00 02", string.Join(" ", hid.Written[0].Take(11).Select(b => b.ToString("X2"))));
        Assert.Equal(0x6009, r!.Data[0] | r.Data[1] << 8);
    }
}
