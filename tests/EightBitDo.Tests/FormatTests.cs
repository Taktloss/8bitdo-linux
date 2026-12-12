using EightBitDo.Devices.Pro3;

namespace EightBitDo.Tests;

public class FormatTests
{
    [Theory]
    [InlineData("A", 0x2000u)]
    [InlineData("a+b", 0x3000u)]
    [InlineData("-", 0u)]
    [InlineData("L2+R2", 0xC000u)]
    public void ParseButtons(string s, uint mask) => Assert.Equal(mask, Pro3Text.ParseButtons(s));

    [Fact]
    public void ParseButtons_RejectsUnknown() => Assert.Throws<FormatException>(() => Pro3Text.ParseButtons("Q"));

    [Fact]
    public void FormatButtons_RoundTrips() =>
        Assert.Equal(0x2000u | 0x400u, Pro3Text.ParseButtons(Pro3Text.FormatButtons(0x2000u | 0x400u)));

    [Fact]
    public void Steps_RoundTripIncludingSticks()
    {
        var steps = new List<MacroStep>
        {
            MacroStep.Press(Pro3Button.A, 164), MacroStep.Pause(4026),
            new(200, 0, 0, 0x7F00, 0xFF7F), new(50, (ushort)(Pro3Button.L1 | Pro3Button.R1), 0x1234),
        };
        var text = Pro3Text.FormatSteps(steps);
        Assert.Contains("A 164", text);
        Assert.Equal(steps, Pro3Text.ParseSteps(text));
    }

    [Fact]
    public void Steps_ReportLineOnError()
    {
        var e = Assert.Throws<FormatException>(() => Pro3Text.ParseSteps("A 100\n# Kommentar\nB zehn"));
        Assert.Contains("Zeile 3", e.Message);
    }

    [Fact]
    public void Json_RoundTripIsByteExact()
    {
        var prof = Pro3ConfigTests.FeatureProfile();
        var json = Pro3ProfileJson.Serialize(prof);
        Assert.Contains("\"PL\": \"Select\"", json);   // printed name of P2
        Assert.Contains("SwapTriggers", json);
        var back = Pro3ProfileJson.Deserialize(json);

        var a = Pro3Config.Factory(); a.SetProfile(1, prof);
        var b = Pro3Config.Factory(); b.SetProfile(1, back);
        Assert.Equal(a.ToArray(), b.ToArray());
        Assert.Equal(prof.Macros[0].Steps, back.Macros[0].Steps);
    }

    [Fact]
    public void Json_MinimalFileUsesDefaults()
    {
        var p = Pro3ProfileJson.Deserialize("""{ "name": "Kurz", "mapping": { "A": "A", "B": "B" } }""");
        Assert.Equal((uint)Pro3Button.A, p.Keys[(int)Pro3KeySlot.A]);
        Assert.Equal((uint)Pro3Button.Y, p.Keys[(int)Pro3KeySlot.X]);
        Assert.Equal(1.0f, p.RumbleLeft);
    }

    [Fact]
    public void RumbleLevels_UseExactFloats()
    {
        Assert.Equal(0.6f, Pro3Profile.RumbleLevel(3));
        Assert.Equal(3, Pro3Profile.RumbleToLevel(0.6f));
    }

    [Fact]
    public void Factory_MatchesDump()
    {
        var dump = Fixtures.Bytes("dumps/pro3_config_310b.bin");
        if (dump == null) return;
        Assert.Equal(dump, Pro3Config.Factory().ToArray());
    }
}

public class MacroRecorderTests
{
    [Xunit.Fact]
    public void Recorder_BuildsStepsFromChanges()
    {
        var r = new EightBitDo.Devices.Pro3.MacroRecorder();
        const ushort A = (ushort)EightBitDo.Devices.Pro3.Pro3Button.A, B = (ushort)EightBitDo.Devices.Pro3.Pro3Button.B;
        r.Feed(0, 0); r.Feed(0, 500);            // idle before first press is ignored
        r.Feed(A, 1000); r.Feed(A, 1100);
        r.Feed(0, 1160);                          // A held 160 ms
        r.Feed(B, 5160);                          // pause 4000 ms
        r.Feed(0, 5280);                          // B 120 ms
        var steps = r.Finish(9000);               // trailing pause dropped
        Xunit.Assert.Equal("160:8192 4000:0 120:4096",
            string.Join(" ", steps.Select(s => $"{s.Milliseconds}:{s.Buttons}")));
    }

    [Xunit.Fact]
    public void LiveState_DerivesTriggersAndKeepsPhysicalBits()
    {
        var d = new byte[24];
        d[1] = 0x20;                              // 0x2000 = A
        d[3] = 0x04;                              // PL paddle (not storable in a step)
        d[9] = 200;                               // L2 analog
        var s = EightBitDo.Devices.Pro3.Pro3LiveState.Parse(d)!.Value;
        Xunit.Assert.Equal((ushort)(EightBitDo.Devices.Pro3.Pro3Button.A | EightBitDo.Devices.Pro3.Pro3Button.L2), s.StepButtons);
    }
}

public class PartialJsonTests
{
    private static Pro3Profile Sample() => new()
    {
        Name = "Quelle",
        Keys = Pro3Defaults.Keys(GamepadMode.XInput).Select((k, i) => i == (int)Pro3KeySlot.P3 ? (uint)Pro3Button.Down : k).ToArray(),
        LeftStick = new(30, 120),
        RumbleLeft = 0.4f,
        Special = Pro3Special.SwapTriggers,
        Macros = [new Pro3Macro("M", Pro3MacroTrigger.P1, [MacroStep.Press(Pro3Button.A, 100)])],
    };

    [Fact]
    public void Export_only_selected_parts()
    {
        var json = Pro3ProfileJson.Serialize(Sample(), Pro3Parts.Macros | Pro3Parts.Sticks);
        Assert.Equal(Pro3Parts.Macros | Pro3Parts.Sticks, Pro3ProfileJson.PartsIn(json));
        Assert.DoesNotContain("mapping", json);
        Assert.DoesNotContain("rumbleLeft", json);
    }

    [Fact]
    public void Import_selected_parts_keeps_the_rest()
    {
        var json = Pro3ProfileJson.Serialize(Sample());
        var target = new Pro3Profile { Name = "Ziel", RumbleLeft = 1.0f };
        var merged = Pro3ProfileJson.ApplyTo(target, json, Pro3Parts.Macros | Pro3Parts.Mapping);
        Assert.Equal("Ziel", merged.Name);                         // name not selected
        Assert.Equal(1.0f, merged.RumbleLeft);                      // vibration not selected
        Assert.Equal(target.LeftStick, merged.LeftStick);           // sticks not selected
        Assert.Equal((uint)Pro3Button.Down, merged.Keys[(int)Pro3KeySlot.P3]);
        Assert.Single(merged.Macros);
    }

    [Fact]
    public void Selecting_a_part_missing_in_the_file_changes_nothing()
    {
        var json = Pro3ProfileJson.Serialize(Sample(), Pro3Parts.Macros);
        var target = new Pro3Profile { Name = "Ziel", LeftStick = new(5, 100) };
        var merged = Pro3ProfileJson.ApplyTo(target, json, Pro3Parts.All);
        Assert.Equal("Ziel", merged.Name);
        Assert.Equal(new AxisRange(5, 100), merged.LeftStick);
        Assert.Single(merged.Macros);
    }

    [Fact]
    public void Full_round_trip_still_works()
    {
        var back = Pro3ProfileJson.Deserialize(Pro3ProfileJson.Serialize(Sample()));
        Assert.Equal("Quelle", back.Name);
        Assert.Equal(new AxisRange(30, 120), back.LeftStick);
        Assert.Equal(Pro3Special.SwapTriggers, back.Special);
    }

    [Theory]
    [InlineData("makros,sticks", Pro3Parts.Macros | Pro3Parts.Sticks)]
    [InlineData("belegung", Pro3Parts.Mapping)]
    [InlineData("alles", Pro3Parts.All)]
    public void Parses_part_lists(string list, Pro3Parts expected) =>
        Assert.Equal(expected, Pro3ProfileJson.ParseParts(list));
}
