using System.Buffers.Binary;
using EightBitDo.Firmware;

namespace EightBitDo.Tests;

public class Pro3AdapterFlasherTests
{
    static FirmwareFile File(uint start = 0x3000, uint pid = 0x600A)
    {
        const int size = 0x9010;
        var f = new byte[0x1C + size];
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(8), (uint)size);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(12), pid);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(0), 104);
        BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(4), start);
        "0319284K"u8.CopyTo(f.AsSpan(16)); // as in the real 1.04 header
        new Random(3).NextBytes(f.AsSpan(0x1C));
        return FirmwareFile.Parse(f, FirmwareTarget.Pro3Adapter);
    }

    static bool Touched(SimulatedPro3Adapter d) => d.Requests.Any(r => r.Cmd is BootCmd.Erase or BootCmd.Write or BootCmd.SaveHead4K or BootCmd.Reset);

    [Theory]
    [InlineData(0x3000u, 0x1000u)]
    [InlineData(0x2000u, 0x2000u)]
    public void Writes_only_the_app_part_and_restarts(uint start, uint block)
    {
        var fw = File(start);
        var dev = new SimulatedPro3Adapter(start, block);
        new Pro3AdapterFlasher(dev, fw).Run();
        var app = fw.Main.Data[(int)start..];
        Assert.Equal(app, dev.ReadBack(app.Length));
        Assert.True(dev.Reset);
        Assert.Equal([BootCmd.BootPid, BootCmd.Init, BootCmd.Erase, BootCmd.Write, BootCmd.SaveHead4K, BootCmd.Crc, BootCmd.Reset],
            dev.Requests.Select(r => r.Cmd).Distinct().ToArray());
    }

    [Theory]
    [InlineData(0u, 0x1000u)]
    [InlineData(0x4001u, 0x1000u)]
    [InlineData(0x8000u, 0x1000u)] // more than half of the image
    [InlineData(0x4000u, 0u)]
    [InlineData(0x4000u, 0x1800u)]
    [InlineData(0x4000u, 0xFFFFFFFFu)]
    public void Implausible_geometry_stops_before_erasing(uint start, uint block)
    {
        var dev = new SimulatedPro3Adapter(start, block);
        Assert.Throws<InvalidDataException>(() => new Pro3AdapterFlasher(dev, File(start)).Run());
        Assert.False(Touched(dev));
    }

    [Fact]
    public void App_start_differing_from_the_file_stops_before_erasing()
    {
        var dev = new SimulatedPro3Adapter(0x4000);
        Assert.Throws<InvalidDataException>(() => new Pro3AdapterFlasher(dev, File(0x3000)).Run());
        Assert.False(Touched(dev));
    }

    [Fact]
    public void File_for_another_device_is_refused()
    {
        Assert.Equal("1.04", File().VersionText);
        Assert.Throws<InvalidDataException>(() => File(pid: 0x6008));
    }

    [Fact]
    public void Bootloader_of_another_device_is_left_alone()
    {
        var dev = new SimulatedPro3Adapter(bootPid: 0x6009);
        Assert.Throws<IOException>(() => new Pro3AdapterFlasher(dev, File()).Run());
        Assert.False(Touched(dev));
    }

    [Theory]
    [InlineData(BootCmd.Erase)]
    [InlineData(BootCmd.SaveHead4K)]
    [InlineData(BootCmd.Crc)]
    public void Failed_step_aborts_without_restart(ushort cmd)
    {
        var dev = new SimulatedPro3Adapter { Fail = (cmd, 1) };
        Assert.Throws<IOException>(() => new Pro3AdapterFlasher(dev, File()).Run());
        Assert.False(dev.Reset);
        Assert.Single(dev.Requests, r => r.Cmd == cmd);
    }
}
