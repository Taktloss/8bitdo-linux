using System.Buffers.Binary;
using EightBitDo.Devices.Pro3;

namespace EightBitDo.Devices;

/// <summary>
/// Another 8BitDo controller whose config record is built from the Pro 3 blocks (re/PROTOCOL.md "Weitere Controller").
/// Everything up to the end of the key maps is identical; only the later blocks move. Sizes and offsets come from the
/// Windows software and are NOT verified on a device, so these pads are read-only here.
/// </summary>
/// <param name="PadPid">PID the pad reports in the answer to the version command (also its USB PID on the cable).</param>
public sealed record PadModel(string Name, string Key, ushort PadPid, int Size, int RecMacro, int XRumble)
{
    public static readonly PadModel Ultimate2 = new("Ultimate 2 Wireless", "ultimate2", 0x6012, 0x638, 0x1F4, 0x47C);
    public static readonly PadModel Ultimate2Bt = new("Ultimate 2 Bluetooth", "ultimate2bt", 0x600F, 0xAD0, 0x68C, 0x914);
    public static readonly PadModel Arcade = new("Arcade-Controller", "arcade", 0x600B, 0x92C, 0x68C, 0x914);
    public static IReadOnlyList<PadModel> All { get; } = [Ultimate2, Ultimate2Bt, Arcade];

    public static PadModel? FromPid(int pid) => All.FirstOrDefault(m => m.PadPid == pid);

    /// <summary>Record of this pad → Pro 3 record, so the Pro 3 code can decode it. Motion and light settings are dropped.</summary>
    public Pro3Config ToPro3(ReadOnlySpan<byte> image)
    {
        if (image.Length != Size) throw new ArgumentException($"{Name}: Konfiguration muss {Size} Byte haben, nicht {image.Length}");
        var pro = new byte[Pro3Layout.Size];
        Array.Fill(pro, (byte)0xFF);
        image[..Pro3Layout.Macro].CopyTo(pro);
        image.Slice(RecMacro, Pro3Layout.ProfileCount * Pro3Layout.RecMacroSize).CopyTo(pro.AsSpan(Pro3Layout.RecMacro));
        image.Slice(XRumble, Pro3Layout.ProfileCount * Pro3Layout.XRumbleSize).CopyTo(pro.AsSpan(Pro3Layout.XRumble));
        return new Pro3Config(pro);
    }

    /// <summary>
    /// Every block starts with a flag that is either set, 0 or erased (0xFFFFFFFF). Anything else means that the
    /// assumed layout does not fit this device. Returns the names of the blocks that do not fit.
    /// </summary>
    public IReadOnlyList<string> LayoutProblems(ReadOnlySpan<byte> image)
    {
        var bad = new List<string>();
        (string Name, int Offset, int Size)[] blocks =
        [
            ("Profil", Pro3Layout.Flag, 4), ("Vibration", Pro3Layout.Rumble, Pro3Layout.RumbleSize), ("Sticks", Pro3Layout.Joy, Pro3Layout.JoySize),
            ("Trigger", Pro3Layout.Trigger, Pro3Layout.TriggerSize), ("Spezial", Pro3Layout.Special, Pro3Layout.SpecialSize),
            ("Belegung", Pro3Layout.Map, Pro3Layout.MapSize), ("Makros", RecMacro, Pro3Layout.RecMacroSize), ("X-Vibration", XRumble, Pro3Layout.XRumbleSize),
        ];
        foreach (var (name, offset, size) in blocks)
            for (int p = 0; p < Pro3Layout.ProfileCount; p++)
                if (BinaryPrimitives.ReadUInt32LittleEndian(image[(offset + p * size)..]) is not (0 or 0xFFFFFFFF or Pro3Layout.EnableFlag))
                    bad.Add($"{name} {p + 1}");
        return bad;
    }

    /// <summary>One profile as text lines (CLI and GUI). The extra keys have no confirmed names on these pads.</summary>
    public static IReadOnlyList<string> Describe(Pro3Config c, int profile)
    {
        if (c.GetProfile(profile) is not { } p) return ["nicht belegt"];
        var def = Pro3Defaults.Keys(p.Mode);
        static string Slot(int k) => k < 18 ? ((Pro3KeySlot)k).ToString() : $"Zusatztaste {k - 17}";
        var keys = string.Join(", ", Enumerable.Range(0, Pro3Layout.KeySlots).Where(k => p.Keys[k] != def[k])
            .Select(k => $"{Slot(k)} → {Pro3Text.FormatButtons(p.Keys[k])}"));
        var lines = new List<string>
        {
            $"Belegung: {(keys.Length == 0 ? "Standard" : keys)}",
            $"Sticks: links {p.LeftStick.StickStartPercent}–{p.LeftStick.StickEndPercent} %, rechts {p.RightStick.StickStartPercent}–{p.RightStick.StickEndPercent} %",
            $"Trigger: links {p.LeftTrigger?.TriggerStartPercent}–{p.LeftTrigger?.TriggerEndPercent} %, rechts {p.RightTrigger?.TriggerStartPercent}–{p.RightTrigger?.TriggerEndPercent} %",
            $"Vibration: links {p.RumbleLeft * 5:0}/5, rechts {p.RumbleRight * 5:0}/5",
        };
        var macros = Enumerable.Range(0, Pro3Layout.MacroSlots).Select(i => c.MacroHeader(profile, i)).OfType<Pro3Config.Pro3MacroHeader>().ToList();
        if (macros.Count > 0) lines.Add("Makros: " + string.Join(", ", macros.Select(m => $"„{m.Name}“ ({m.Steps} Schritte)")));
        return lines;
    }
}
