using System.Buffers.Binary;

namespace EightBitDo.Devices.Pro3;

/// <summary>
/// Macros of the Ultimate Bluetooth: unlike the Pro 3 they live inside the config record (cable image),
/// as <c>macro_fun[3]</c> right after the key maps (re/PROTOCOL.md "Ultimate: Makros").
/// <code>
/// macro_fun (0x188 per profile): u32 flag, u8 total_cnt, pad[3], record[4] × 96
/// record (macro_key_record_t_Pro2): u32 key_map (trigger), u16 time[18], u16 key[18], u8 joy[18], u8 max_index, pad
/// </code>
/// One step = buttons held together for <c>time</c> ms (field-tested: 50 → 50 ms), then the next step.
/// joy: left stick 1 up, 2 down, 4 left, 8 right; right stick 0x10/0x20/0x40/0x80. Buttons are 16 bit, so
/// Home, Menu and Screenshot cannot be part of a macro. No name, no repeat.
/// </summary>
public static class UltimateMacros
{
    public const int Offset = UltimateLayout.Macro;       // 0x1DC
    public const int FunSize = 0x188;
    public const int RecordSize = 96;
    public const int MaxMacros = 4;
    public const int MaxSteps = 18;
    /// <summary>"No own time" marker the V1 software fills unused steps with (time_index 5 · 10 + 1).</summary>
    public const ushort DefaultTime = 51;

    /// <summary>Back buttons of the Ultimate that can start a macro.</summary>
    public static readonly Pro3MacroTrigger[] Triggers = [Pro3MacroTrigger.P1, Pro3MacroTrigger.P2];

    private const int TimeAt = 4, KeyAt = 4 + 2 * MaxSteps, JoyAt = KeyAt + 2 * MaxSteps, CountAt = JoyAt + MaxSteps;

    public static int FunAt(int profile) => Offset + FunSize * profile;

    public static IReadOnlyList<Pro3Macro> Read(ReadOnlySpan<byte> cable, int profile)
    {
        var f = cable.Slice(FunAt(profile), FunSize);
        if (BinaryPrimitives.ReadUInt32LittleEndian(f) != Pro3Layout.EnableFlag) return [];
        int count = Math.Min((int)f[4], MaxMacros);
        var list = new List<Pro3Macro>();
        for (int i = 0; i < count; i++)
        {
            var r = f.Slice(8 + RecordSize * i, RecordSize);
            var trigger = (Pro3MacroTrigger)BinaryPrimitives.ReadUInt32LittleEndian(r);
            int n = Math.Min((int)r[CountAt], MaxSteps);
            if (trigger == 0 || n == 0) continue;
            var steps = new List<MacroStep>();
            for (int s = 0; s < n; s++)
            {
                ushort ms = BinaryPrimitives.ReadUInt16LittleEndian(r[(TimeAt + 2 * s)..]);
                ushort keys = BinaryPrimitives.ReadUInt16LittleEndian(r[(KeyAt + 2 * s)..]);
                byte joy = r[JoyAt + s];
                steps.Add(new MacroStep(ms == DefaultTime ? (ushort)50 : ms, keys, 0, Stick(joy & 0xF), Stick(joy >> 4)));
            }
            list.Add(new Pro3Macro($"Makro {trigger}", trigger, steps));
        }
        return list;
    }

    /// <summary>Checks that the macros fit the Ultimate; returns a readable German message or null.</summary>
    public static string? Problem(IReadOnlyList<Pro3Macro> macros)
    {
        if (macros.Count > MaxMacros) return $"höchstens {MaxMacros} Makros";
        if (macros.Select(m => m.Trigger).Distinct().Count() != macros.Count) return "Zwei Makros liegen auf derselben Taste";
        foreach (var m in macros)
        {
            if (!Triggers.Contains(m.Trigger)) return $"Makro „{m.Name}“: der Ultimate hat nur P1 und P2 als Auslöser";
            if (m.Steps.Count == 0) return $"Makro „{m.Name}“ hat keine Schritte";
            if (m.Steps.Count > MaxSteps) return $"Makro „{m.Name}“: höchstens {MaxSteps} Schritte beim Ultimate";
            if (m.Cycles != 1 || m.IntervalMs != 0) return $"Makro „{m.Name}“: Wiederholen kann der Ultimate nicht";
        }
        return null;
    }

    public static void Write(Span<byte> cable, int profile, IReadOnlyList<Pro3Macro> macros)
    {
        if (Problem(macros) is { } p) throw new ArgumentException(p);
        var f = cable.Slice(FunAt(profile), FunSize);
        f.Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(f, Pro3Layout.EnableFlag);
        f[4] = (byte)macros.Count;
        for (int i = 0; i < macros.Count; i++)
        {
            var r = f.Slice(8 + RecordSize * i, RecordSize);
            BinaryPrimitives.WriteUInt32LittleEndian(r, (uint)macros[i].Trigger);
            for (int s = 0; s < MaxSteps; s++) BinaryPrimitives.WriteUInt16LittleEndian(r[(TimeAt + 2 * s)..], DefaultTime);
            var steps = macros[i].Steps;
            for (int s = 0; s < steps.Count; s++)
            {
                var st = steps[s];
                uint keys = st.Buttons;
                if ((st.TriggerValue & 0xFF) >= 0x80) keys |= (uint)Pro3Button.L2;
                if (st.TriggerValue >> 8 >= 0x80) keys |= (uint)Pro3Button.R2;
                BinaryPrimitives.WriteUInt16LittleEndian(r[(TimeAt + 2 * s)..], Math.Clamp(st.Milliseconds, (ushort)1, (ushort)60000));
                BinaryPrimitives.WriteUInt16LittleEndian(r[(KeyAt + 2 * s)..], (ushort)keys);
                r[JoyAt + s] = (byte)(Bits(st.LeftStick) | Bits(st.RightStick) << 4);
            }
            r[CountAt] = (byte)steps.Count;
        }
    }

    /// <summary>Direction bits (1 up, 2 down, 4 left, 8 right) → stick position (low byte x, high byte y).</summary>
    private static ushort Stick(int bits)
    {
        int x = (bits & 4) != 0 ? 0x00 : (bits & 8) != 0 ? 0xFF : 0x7F;
        int y = (bits & 1) != 0 ? 0x00 : (bits & 2) != 0 ? 0xFF : 0x7F;
        return (ushort)(x | y << 8);
    }

    private static int Bits(ushort stick)
    {
        int x = stick & 0xFF, y = stick >> 8, b = 0;
        if (y < 0x40) b |= 1; else if (y > 0xC0) b |= 2;
        if (x < 0x40) b |= 4; else if (x > 0xC0) b |= 8;
        return b;
    }
}
