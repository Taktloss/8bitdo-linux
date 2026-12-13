using System.Buffers.Binary;
using EightBitDo.Devices.Pro3;

namespace EightBitDo.Tests;

public class UltimateMacroTests
{
    /// <summary>Record as the Ultimate Software V1 wrote it (capture 2026-12-13): P1 → A, B, X.</summary>
    private static byte[] V1Image()
    {
        var c = new byte[UltimateLayout.CableSize];
        int f = UltimateMacros.FunAt(0);
        BinaryPrimitives.WriteUInt32LittleEndian(c.AsSpan(f), Pro3Layout.EnableFlag);
        c[f + 4] = 1;
        var r = c.AsSpan(f + 8);
        BinaryPrimitives.WriteUInt32LittleEndian(r, 0x02000000);
        ushort[] times = [50, 50, 51, 51, 51, 51, 51, 51, 51, 51, 51, 51, 51, 51, 51, 51, 51, 51];
        for (int i = 0; i < 18; i++) BinaryPrimitives.WriteUInt16LittleEndian(r[(4 + 2 * i)..], times[i]);
        BinaryPrimitives.WriteUInt16LittleEndian(r[0x28..], 0x2000);
        BinaryPrimitives.WriteUInt16LittleEndian(r[0x2A..], 0x1000);
        BinaryPrimitives.WriteUInt16LittleEndian(r[0x2C..], 0x0010);
        r[0x5E] = 3;
        return c;
    }

    [Fact]
    public void Reads_the_V1_macro()
    {
        var m = Assert.Single(UltimateMacros.Read(V1Image(), 0));
        Assert.Equal(Pro3MacroTrigger.P1, m.Trigger);
        Assert.Equal([(ushort)Pro3Button.A, (ushort)Pro3Button.B, (ushort)Pro3Button.X], m.Steps.Select(s => s.Buttons));
        Assert.All(m.Steps, s => Assert.Equal(50, s.Milliseconds));
        Assert.Empty(UltimateMacros.Read(V1Image(), 1));
    }

    [Fact]
    public void Writes_the_V1_layout()
    {
        var v1 = V1Image();
        var c = new byte[UltimateLayout.CableSize];
        UltimateMacros.Write(c, 0, [new Pro3Macro("x", Pro3MacroTrigger.P1,
            [MacroStep.Press(Pro3Button.A, 50), MacroStep.Press(Pro3Button.B, 50), MacroStep.Press(Pro3Button.X, 51)])]);
        Assert.Equal(v1, c);
    }

    [Fact]
    public void Sticks_and_triggers_round_trip()
    {
        var c = new byte[UltimateLayout.CableSize];
        var step = new MacroStep(120, (ushort)Pro3Button.Up, 0x00FF, LeftStick: 0x7F00 /* left */, RightStick: 0xFF7F /* down */);
        UltimateMacros.Write(c, 2, [new Pro3Macro("x", Pro3MacroTrigger.P2, [step])]);
        var back = Assert.Single(UltimateMacros.Read(c, 2)).Steps.Single();
        Assert.Equal(120, back.Milliseconds);
        Assert.Equal((ushort)(Pro3Button.Up | Pro3Button.L2), back.Buttons);
        Assert.Equal(0x7F00, back.LeftStick);
        Assert.Equal(0xFF7F, back.RightStick);
    }

    [Fact]
    public void Rejects_what_the_Ultimate_cannot_do()
    {
        Assert.NotNull(UltimateMacros.Problem([new Pro3Macro("x", Pro3MacroTrigger.P3, [MacroStep.Press(Pro3Button.A, 50)])]));
        Assert.NotNull(UltimateMacros.Problem([new Pro3Macro("x", Pro3MacroTrigger.P1, Enumerable.Repeat(MacroStep.Press(Pro3Button.A, 50), 19).ToList())]));
        Assert.NotNull(UltimateMacros.Problem([new Pro3Macro("x", Pro3MacroTrigger.P1, [MacroStep.Press(Pro3Button.A, 50)], Cycles: 3)]));
    }

    [Fact]
    public void Gamepad_events_become_step_buttons()
    {
        var g = new UltimateGamepad();
        Assert.False(g.Apply(1, 304, 1));          // BTN_SOUTH
        Assert.True(g.Apply(0, 0, 0));
        Assert.Equal((ushort)Pro3Button.A, g.Buttons);
        g.Apply(3, 17, -1);                          // hat up
        g.Apply(3, 5, 200);                          // right trigger pulled
        g.Apply(1, 316, 1);                          // Home: cannot be in a macro
        g.Apply(0, 0, 0);
        Assert.Equal((ushort)(Pro3Button.A | Pro3Button.Up | Pro3Button.R2), g.Buttons);
        g.Apply(1, 304, 0); g.Apply(3, 17, 0); g.Apply(3, 5, 10);
        g.Apply(0, 0, 0);
        Assert.Equal(0, g.Buttons);
    }

    [Fact]
    public void Hello_answer_in_config_mode_carries_the_firmware_version()
    {
        // answer of the Ultimate (6007) to 81 05 00 21 01, from the V1 capture of 2026-12-13
        var reply = Convert.FromHexString("02226f0000002202010000001c10020002000000ab880201");
        Assert.Equal("1.11", EightBitDo.Devices.InstalledFirmware.ParseDockVersion(reply));
    }
}
