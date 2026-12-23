using EightBitDo.Devices;

namespace EightBitDo.Tests;

public class AppSettingsTests
{
    static string Temp() => Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json");

    [Fact]
    public void Flashing_is_off_until_switched_on()
    {
        var p = Temp();
        Assert.False(AppSettings.Load(p).ExperimentalFlashing);
        new AppSettings { ExperimentalFlashing = true }.Save(p);
        Assert.True(AppSettings.Load(p).ExperimentalFlashing);
    }

    [Theory]
    [InlineData("")]
    [InlineData("kaputt")]
    [InlineData("null")]
    [InlineData("{}")]
    public void Damaged_file_means_off(string content)
    {
        var p = Temp();
        File.WriteAllText(p, content);
        Assert.False(AppSettings.Load(p).ExperimentalFlashing);
    }
}
