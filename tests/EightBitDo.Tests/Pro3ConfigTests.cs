using EightBitDo.Devices.Pro3;

namespace EightBitDo.Tests;

public class Pro3ConfigTests
{
    private const string FactoryDump = "dumps/pro3_config_310b.bin";

    [Fact]
    public void Layout_AddsUpToRecordSize() =>
        Assert.Equal(Pro3Layout.Size, Pro3Layout.XRumble + 3 * Pro3Layout.XRumbleSize);

    [Fact]
    public void DefaultKeys_XInput()
    {
        var k = Pro3Defaults.Keys(GamepadMode.XInput);
        Assert.Equal((uint)Pro3Button.B, k[0]);
        Assert.Equal((uint)Pro3Button.A, k[1]);
        Assert.Equal((uint)Pro3Button.R2, k[7]);
        Assert.Equal(0x8000u, k[7]);
        Assert.Equal(0x20000u, k[13]);
        Assert.All(k[18..], v => Assert.Equal(0u, v));
    }

    /// <summary>A/B swap created with the Windows software (first Wine capture).</summary>
    [FixtureFact(FactoryDump, "dumps/windows_abswap_image.bin")]
    public void AbSwap_IsByteExactWithWindows()
    {
        var cfg = new Pro3Config(Fixtures.Bytes(FactoryDump)!);
        var keys = Pro3Defaults.Keys(GamepadMode.XInput);
        (keys[0], keys[1]) = (keys[1], keys[0]);
        cfg.SetProfile(0, new Pro3Profile { Name = "teest", Keys = keys });
        AssertSame(Fixtures.Bytes("dumps/windows_abswap_image.bin")!, cfg.ToArray());
    }

    /// <summary>The feature capture: sticks, triggers, vibration, special bits, back button, macro (final state, save #8).</summary>
    [FixtureFact(FactoryDump, "captures/features_20261205_104630_hid_save8.bin")]
    public void FeatureProfile_IsByteExactWithWindows()
    {
        var cfg = new Pro3Config(Fixtures.Bytes(FactoryDump)!);
        cfg.SetProfile(0, FeatureProfile());
        AssertSame(Fixtures.Bytes("captures/features_20261205_104630_hid_save8.bin")!, cfg.ToArray());
    }

    [FixtureFact("captures/features_20261205_104630_hid_macro0.bin")]
    public void MacroSteps_MatchWindows()
    {
        var want = Fixtures.Bytes("captures/features_20261205_104630_hid_macro0.bin")!;
        var ours = Pro3Config.EncodeSteps(FeatureProfile().Macros[0].Steps);
        Assert.Equal(140, ours.Length);
        Assert.Equal(want[..140], ours);   // the rest of Windows' 160 bytes is heap garbage
    }

    [FixtureFact(FactoryDump)]
    public void GetProfile_RoundTrips()
    {
        var cfg = new Pro3Config(Fixtures.Bytes(FactoryDump)!);
        Assert.Null(cfg.GetProfile(0));
        var prof = FeatureProfile();
        cfg.SetProfile(0, prof);
        var back = cfg.GetProfile(0)!;
        Assert.Equal("Test", back.Name);
        Assert.Equal(prof.Keys, back.Keys);
        Assert.Equal(new AxisRange(15, 62), back.LeftStick);
        Assert.Equal(49, back.LeftTrigger!.Value.TriggerEndPercent);
        Assert.Equal(48, back.LeftStick.StickEndPercent);
        Assert.Equal(67, back.RightStick.StickEndPercent);
        Assert.Equal(69, back.RightTrigger!.Value.TriggerEndPercent);
        Assert.Equal(prof.Special, back.Special);
        Assert.Equal(0.6f, back.RumbleLeft);
        var h = cfg.MacroHeader(0, 0)!;
        Assert.Equal(("MacroTest", Pro3MacroTrigger.P1, 14, 1u), (h.Name, h.Trigger, h.Steps, h.Cycles));
    }

    /// <summary>Windows: profile loaded to slot 1, then "Current Profile → Delete" (crc_value differs, see ClearProfile).</summary>
    [FixtureFact("captures/delete_before.bin", "captures/delete_after.bin")]
    public void ClearProfile_MatchesWindowsDelete()
    {
        var cfg = new Pro3Config(Fixtures.Bytes("captures/delete_before.bin")!);
        cfg.ClearProfile(0);
        var want = Fixtures.Bytes("captures/delete_after.bin")!;
        var got = cfg.ToArray();
        want.AsSpan(Pro3Layout.Crc, 4).CopyTo(got.AsSpan(Pro3Layout.Crc));
        AssertSame(want, got);
        Assert.Null(cfg.GetProfile(0));
    }

    internal static Pro3Profile FeatureProfile()
    {
        var keys = Pro3Defaults.Keys(GamepadMode.XInput);
        (keys[0], keys[1]) = (keys[1], keys[0]);
        keys[(int)Pro3KeySlot.P2] = (uint)Pro3Button.Select;
        MacroStep P(Pro3Button b, ushort ms) => MacroStep.Press(b, ms);
        MacroStep W(ushort ms) => MacroStep.Pause(ms);
        return new Pro3Profile
        {
            Name = "Test",
            Keys = keys,
            LeftStick = new AxisRange(15, 62),
            RightStick = new AxisRange(15, 86),
            LeftTrigger = AxisRange.TriggerPercent(0, 49),
            RightTrigger = AxisRange.TriggerPercent(0, 69),
            RumbleLeft = Pro3Profile.RumbleLevel(3),
            RumbleRight = Pro3Profile.RumbleLevel(3),
            Special = Pro3Special.SwapTriggers | Pro3Special.SwapLeftStickDpad,
            Macros =
            [
                new Pro3Macro("MacroTest", Pro3MacroTrigger.P1,
                [
                    P(Pro3Button.A, 164), W(4026), P(Pro3Button.B, 122), W(5760), P(Pro3Button.L1, 288), W(5264),
                    P(Pro3Button.R2, 208), W(1136), P(Pro3Button.L2, 256), W(1108), P(Pro3Button.R1, 128), W(1488),
                    P(Pro3Button.A, 128), W(0),
                ]),
            ],
        };
    }

    private static void AssertSame(byte[] want, byte[] got)
    {
        var diff = Enumerable.Range(0, want.Length).Where(i => want[i] != got[i]).Take(10).Select(i => $"0x{i:x}").ToList();
        Assert.True(diff.Count == 0, "Abweichungen bei " + string.Join(", ", diff));
    }
}

public class SlotTextTests
{
    [Theory]
    [InlineData(0, "Profil 1")]
    [InlineData(1, "Profil 2")]
    [InlineData(2, "Profil 3")]
    [InlineData(6, "Werkseinstellung")]   // after power-on
    [InlineData(9, "Werkseinstellung")]   // fw 2.02 after cycling past the last profile
    [InlineData(0xFFFF, "Werkseinstellung")]
    public void Maps_raw_cur_slot(int slot, string text) =>
        Assert.Equal(text, EightBitDo.Devices.Pro3.Pro3Layout.SlotText(slot));
}
