using EightBitDo.Devices.Pro3;

namespace EightBitDo.Tests;

public class UltimateLayoutTests
{
    static byte[] Pattern(int n) => Enumerable.Range(0, n).Select(i => (byte)(i * 7 + 3)).ToArray();

    [Fact]
    public void Expand_then_compress_is_identity()
    {
        var ult = Pattern(UltimateLayout.Size);
        var pro = UltimateLayout.Expand(ult);
        Assert.Equal(Pro3Layout.Size, pro.Length);
        Assert.Equal(ult, UltimateLayout.Compress(pro));
    }

    [Fact]
    public void Expand_keeps_header_and_first_20_keys_and_shifts_the_tail()
    {
        var ult = Pattern(UltimateLayout.Size);
        var pro = UltimateLayout.Expand(ult);
        Assert.Equal(ult[..Pro3Layout.Map], pro[..Pro3Layout.Map]);
        for (int p = 0; p < 3; p++)
            Assert.Equal(ult.AsSpan(Pro3Layout.Map + p * 0x54, 0x54).ToArray(), pro.AsSpan(Pro3Layout.Map + p * 0x5C, 0x54).ToArray());
        Assert.Equal(ult[UltimateLayout.Macro..], pro[Pro3Layout.Macro..]);
    }

    [Fact]
    public void Extra_keys_are_unmapped_in_enabled_profiles()
    {
        var cfg = new Pro3Config(Pro3Config.Factory().ToArray());
        cfg.SetProfile(0, new Pro3Profile { Name = "U", Mode = GamepadMode.Mode0, Keys = Pro3Defaults.Keys(GamepadMode.Mode0) });
        var back = new Pro3Config(UltimateLayout.Expand(UltimateLayout.Compress(cfg.ToArray())));
        var p = back.GetProfile(0)!;
        Assert.Equal(0u, p.Keys[20]);
        Assert.Equal(0u, p.Keys[21]);
        Assert.Equal(Pro3Defaults.Keys(GamepadMode.Mode0)[..20], p.Keys[..20]);
    }
}
