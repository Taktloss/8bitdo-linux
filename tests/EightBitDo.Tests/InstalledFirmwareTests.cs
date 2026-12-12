using EightBitDo.Devices;

namespace EightBitDo.Tests;

public class InstalledFirmwareTests
{
    [Fact]
    public void Parses_dock_reply() =>
        Assert.Equal("1.04", InstalledFirmware.ParseDockVersion(Convert.FromHexString("0222680000802300015300")));

    [Fact]
    public void Rejects_other_reports() =>
        Assert.Null(InstalledFirmware.ParseDockVersion(Convert.FromHexString("8122680000802300015300")));
}
