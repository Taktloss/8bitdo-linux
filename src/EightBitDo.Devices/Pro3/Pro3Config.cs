using System.Buffers.Binary;
using System.Text;
using static EightBitDo.Devices.Pro3.Pro3Layout;

namespace EightBitDo.Devices.Pro3;

/// <summary>
/// The Pro 3 config record. <see cref="SetProfile"/> reproduces byte-exactly what the Windows software
/// writes (verified against captures, see tests). crc_value and macro_fun are left untouched.
/// </summary>
public sealed class Pro3Config
{
    private readonly byte[] _b;

    public Pro3Config(byte[] image)
    {
        if (image.Length != Size) throw new ArgumentException($"Config muss {Size} Byte groß sein, nicht {image.Length}");
        _b = (byte[])image.Clone();
    }

    /// <summary>Factory state: everything 0xFF except the header fields.</summary>
    public static Pro3Config Factory()
    {
        var b = Enumerable.Repeat((byte)0xFF, Size).ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(ModeOffset), 0x00060000); // mode 0, slot 6
        return new Pro3Config(b);
    }

    public byte[] ToArray() => (byte[])_b.Clone();
    public ReadOnlySpan<byte> Bytes => _b;

    public GamepadMode Mode => (GamepadMode)(byte)U16(ModeOffset);
    public int CurrentSlot => U16(SlotOffset);
    public bool IsEnabled(int p) => U32(At(Flag, 4, p)) == EnableFlag;

    // ------------------------------------------------------------------ write

    /// <summary>The mode is one field for the whole record: a profile saved next to others takes over theirs,
    /// otherwise saving one (e.g. an imported file) would switch the mode of all.</summary>
    public Pro3Profile WithDeviceMode(int p, Pro3Profile prof) =>
        prof.Mode != Mode && Enum.IsDefined(Mode) && Enumerable.Range(0, ProfileCount).Any(i => i != p && IsEnabled(i))
            ? prof with { Mode = Mode } : prof;

    public void SetProfile(int p, Pro3Profile prof)
    {
        CheckProfile(p);
        var mode = prof.Mode;
        W16(ModeOffset, (ushort)mode);
        W32(At(Flag, 4, p), EnableFlag);

        Encoding.BigEndianUnicode.GetBytes(Truncate(prof.Name)).CopyTo(Clear(At(Name, NameSize, p), NameSize));

        int r = At(Rumble, RumbleSize, p);
        W32(r, EnableFlag);
        BinaryPrimitives.WriteSingleLittleEndian(_b.AsSpan(r + 4), prof.RumbleLeft);
        BinaryPrimitives.WriteSingleLittleEndian(_b.AsSpan(r + 8), prof.RumbleRight);

        WriteRanges(At(Joy, JoySize, p), prof.LeftStick, prof.RightStick);
        var dt = Pro3Defaults.Trigger(mode);
        WriteRanges(At(Trigger, TriggerSize, p), prof.LeftTrigger ?? dt, prof.RightTrigger ?? dt);

        W32(At(Special, SpecialSize, p), EnableFlag);
        W32(At(Special, SpecialSize, p) + 4, (uint)prof.Special);

        int m = At(Map, MapSize, p);
        if (prof.Keys.Length != KeySlots) throw new ArgumentException($"Keys braucht {KeySlots} Einträge");
        W32(m, EnableFlag);
        for (int i = 0; i < KeySlots; i++) W32(m + 4 + 4 * i, prof.Keys[i]);

        WriteMacroHeaders(p, mode, prof.Macros);
        WriteRanges(At(XRumble, XRumbleSize, p), prof.XRumbleLeft, prof.XRumbleRight);
        ZeroPadding();
    }

    /// <summary>
    /// Deletes a profile like the Windows software (Current Profile → Delete): every flag of the profile 0,
    /// values back to defaults, macro_fun zeroed, macro records keep name/mode/cycles but lose steps and trigger.
    /// The Windows software also stores a crc_value here; the firmware ignores it, so it is left untouched.
    /// </summary>
    public void ClearProfile(int p)
    {
        CheckProfile(p);
        var mode = Mode;
        W32(At(Flag, 4, p), 0);
        Clear(At(Name, NameSize, p), NameSize);

        int r = At(Rumble, RumbleSize, p);
        W32(r, 0);
        BinaryPrimitives.WriteSingleLittleEndian(_b.AsSpan(r + 4), 1.0f);
        BinaryPrimitives.WriteSingleLittleEndian(_b.AsSpan(r + 8), 1.0f);

        WriteRanges(At(Joy, JoySize, p), new AxisRange(0, 128), new AxisRange(0, 128), 0);
        var dt = Pro3Defaults.Trigger(mode);
        WriteRanges(At(Trigger, TriggerSize, p), dt, dt, 0);
        W32(At(Special, SpecialSize, p), 0);
        W32(At(Special, SpecialSize, p) + 4, 0);

        int m = At(Map, MapSize, p);
        var keys = Pro3Defaults.Keys(mode);
        W32(m, 0);
        for (int i = 0; i < KeySlots; i++) W32(m + 4 + 4 * i, keys[i]);

        Clear(At(Macro, MacroSize, p), MacroSize);

        int rm = At(RecMacro, RecMacroSize, p);
        W32(rm, 0);
        _b[rm + 4] = 0;                                          // total_cnt
        for (int i = 0; i < MacroSlots; i++)
        {
            int e = rm + 8 + MacroRecordSize * i;
            W16(e + 0x22, 0);                                    // max_steps
            W32(e + 0x28, 0);                                    // key_map
        }
        WriteRanges(At(XRumble, XRumbleSize, p), new AxisRange(1, 100), new AxisRange(1, 100), 0);
        ZeroPadding();
    }

    private void WriteMacroHeaders(int p, GamepadMode mode, IReadOnlyList<Pro3Macro> macros)
    {
        if (macros.Count > MacroSlots) throw new ArgumentException($"höchstens {MacroSlots} Makros");
        int r = At(RecMacro, RecMacroSize, p);
        Clear(r, RecMacroSize);
        W32(r, EnableFlag);
        _b[r + 4] = MacroSlots;                                  // total_cnt
        for (int i = 0; i < MacroSlots; i++)
        {
            int e = r + 8 + MacroRecordSize * i;
            _b[e + 0x20] = (byte)mode;
            if (i >= macros.Count) continue;
            var mac = macros[i];
            if (mac.Steps.Count > 200) throw new ArgumentException("höchstens 200 Makro-Schritte");
            Encoding.BigEndianUnicode.GetBytes(Truncate(mac.Name)).CopyTo(_b.AsSpan(e));
            _b[e + 0x21] = 0;                                    // special_flag
            W16(e + 0x22, (ushort)mac.Steps.Count);              // max_steps
            W16(e + 0x24, (ushort)(i * 4096));                   // offset of the step block
            W32(e + 0x28, (uint)mac.Trigger);                    // key_map
            W32(e + 0x2C, mac.Cycles);
            W32(e + 0x30, mac.IntervalMs);
        }
    }

    /// <summary>The Windows software re-marshals the whole struct: padding bytes become 0 in every profile.</summary>
    private void ZeroPadding()
    {
        for (int p = 0; p < ProfileCount; p++)
        {
            int m = At(Macro, MacroSize, p);
            Clear(m + 5, 3);
            for (int i = 0; i < 4; i++) _b[m + 8 + MacroKeyRecordSize * i + 95] = 0;
            int r = At(RecMacro, RecMacroSize, p);
            Clear(r + 5, 3);
            for (int i = 0; i < MacroSlots; i++) Clear(r + 8 + MacroRecordSize * i + 0x26, 2);
        }
    }

    public static byte[] EncodeSteps(IEnumerable<MacroStep> steps)
    {
        var list = steps.ToList();
        var b = new byte[list.Count * MacroStep.Size];
        for (int i = 0; i < list.Count; i++)
        {
            var s = b.AsSpan(i * MacroStep.Size);
            BinaryPrimitives.WriteUInt16LittleEndian(s, list[i].Milliseconds);
            BinaryPrimitives.WriteUInt16LittleEndian(s[2..], list[i].Buttons);
            BinaryPrimitives.WriteUInt16LittleEndian(s[4..], list[i].TriggerValue);
            BinaryPrimitives.WriteUInt16LittleEndian(s[6..], list[i].LeftStick);
            BinaryPrimitives.WriteUInt16LittleEndian(s[8..], list[i].RightStick);
        }
        return b;
    }

    public static IReadOnlyList<MacroStep> DecodeSteps(ReadOnlySpan<byte> b)
    {
        var steps = new List<MacroStep>();
        for (int o = 0; o + MacroStep.Size <= b.Length; o += MacroStep.Size)
        {
            var s = b[o..];
            steps.Add(new MacroStep(BinaryPrimitives.ReadUInt16LittleEndian(s), BinaryPrimitives.ReadUInt16LittleEndian(s[2..]),
                BinaryPrimitives.ReadUInt16LittleEndian(s[4..]), BinaryPrimitives.ReadUInt16LittleEndian(s[6..]),
                BinaryPrimitives.ReadUInt16LittleEndian(s[8..])));
        }
        return steps;
    }

    // ------------------------------------------------------------------ read

    /// <summary>Decodes a profile. Macro steps are not part of the config (see <see cref="MacroHeader"/>).</summary>
    public Pro3Profile? GetProfile(int p)
    {
        CheckProfile(p);
        if (!IsEnabled(p)) return null;
        int r = At(Rumble, RumbleSize, p);
        int m = At(Map, MapSize, p);
        var keys = new uint[KeySlots];
        for (int i = 0; i < KeySlots; i++) keys[i] = U32(m + 4 + 4 * i);
        return new Pro3Profile
        {
            Name = DecodeName(_b.AsSpan(At(Name, NameSize, p), NameSize)),
            Mode = Mode,
            Keys = keys,
            LeftStick = ReadRange(At(Joy, JoySize, p) + 4),
            RightStick = ReadRange(At(Joy, JoySize, p) + 6),
            LeftTrigger = ReadRange(At(Trigger, TriggerSize, p) + 4),
            RightTrigger = ReadRange(At(Trigger, TriggerSize, p) + 6),
            RumbleLeft = BinaryPrimitives.ReadSingleLittleEndian(_b.AsSpan(r + 4)),
            RumbleRight = BinaryPrimitives.ReadSingleLittleEndian(_b.AsSpan(r + 8)),
            XRumbleLeft = ReadRange(At(XRumble, XRumbleSize, p) + 4),
            XRumbleRight = ReadRange(At(XRumble, XRumbleSize, p) + 6),
            Special = (Pro3Special)U32(At(Special, SpecialSize, p) + 4),
            Macros = Enumerable.Range(0, MacroSlots).Select(i => MacroHeader(p, i)).OfType<Pro3MacroHeader>()
                .Select(h => new Pro3Macro(h.Name, h.Trigger, Array.Empty<MacroStep>(), h.Cycles, h.IntervalMs)).ToList(),
        };
    }

    public sealed record Pro3MacroHeader(string Name, Pro3MacroTrigger Trigger, int Steps, int Offset, uint Cycles, uint IntervalMs);

    public Pro3MacroHeader? MacroHeader(int p, int i)
    {
        int r = At(RecMacro, RecMacroSize, p);
        if (U32(r) != EnableFlag) return null;
        int e = r + 8 + MacroRecordSize * i;
        int steps = U16(e + 0x22);
        uint trig = U32(e + 0x28);
        if (steps == 0 || trig == 0) return null;
        return new Pro3MacroHeader(DecodeName(_b.AsSpan(e, 32)), (Pro3MacroTrigger)trig, steps, U16(e + 0x24),
            U32(e + 0x2C), U32(e + 0x30));
    }

    // ------------------------------------------------------------------ helpers

    private static string Truncate(string s) => s.Length > 16 ? s[..16] : s;

    private static string DecodeName(ReadOnlySpan<byte> raw)
    {
        if (raw.IndexOfAnyExcept((byte)0xFF) < 0) return "";
        var s = Encoding.BigEndianUnicode.GetString(raw);
        int z = s.IndexOf('\0');
        return z >= 0 ? s[..z] : s;
    }

    private AxisRange ReadRange(int o) => new(_b[o], _b[o + 1]);

    private void WriteRanges(int o, AxisRange a, AxisRange b, uint flag = EnableFlag)
    {
        W32(o, flag);
        _b[o + 4] = a.Start; _b[o + 5] = a.End; _b[o + 6] = b.Start; _b[o + 7] = b.End;
    }

    private Span<byte> Clear(int o, int n)
    {
        var s = _b.AsSpan(o, n);
        s.Clear();
        return s;
    }

    private static void CheckProfile(int p)
    {
        if (p is < 0 or >= ProfileCount) throw new ArgumentOutOfRangeException(nameof(p));
    }

    private ushort U16(int o) => BinaryPrimitives.ReadUInt16LittleEndian(_b.AsSpan(o));
    private uint U32(int o) => BinaryPrimitives.ReadUInt32LittleEndian(_b.AsSpan(o));
    private void W16(int o, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(_b.AsSpan(o), v);
    private void W32(int o, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(_b.AsSpan(o), v);
}
