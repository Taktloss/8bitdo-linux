using System.Text.Json;
using System.Text.Json.Serialization;

namespace EightBitDo.Devices.Pro3;

/// <summary>Readable JSON representation of a <see cref="Pro3Profile"/> (own format, not the Windows export).</summary>
public static class Pro3ProfileJson
{
    public sealed class RangeDto { public byte Start { get; set; } public byte End { get; set; } }

    public sealed class MacroDto
    {
        public string Name { get; set; } = "";
        public string Trigger { get; set; } = "P1";
        /// <summary>1 = once, 0 = forever, N = N times.</summary>
        public uint Cycles { get; set; } = 1;
        public uint IntervalMs { get; set; }
        public List<string> Steps { get; set; } = [];
    }

    public sealed class ProfileDto
    {
        public int Format { get; set; } = 1;
        public string Device { get; set; } = "Pro 3";
        /// <summary>Parts contained in this file (written since partial export); missing = derived from the fields.</summary>
        public List<string>? Parts { get; set; }
        public string? Name { get; set; }
        public string Mode { get; set; } = nameof(GamepadMode.XInput);
        /// <summary>Physical button → output, e.g. "A": "B", "P2": "Select". Missing entries = default.</summary>
        public Dictionary<string, string>? Mapping { get; set; }
        /// <summary>Raw bytes: start = deadzone, end = range; 0..128 = 0..100 %.</summary>
        public RangeDto? LeftStick { get; set; }
        public RangeDto? RightStick { get; set; }
        /// <summary>Raw bytes 0..255 = 0..100 %.</summary>
        public RangeDto? LeftTrigger { get; set; }
        public RangeDto? RightTrigger { get; set; }
        /// <summary>Vibration level 0..5.</summary>
        public int? RumbleLeft { get; set; }
        public int? RumbleRight { get; set; }
        public RangeDto? XRumbleLeft { get; set; }
        public RangeDto? XRumbleRight { get; set; }
        public List<string>? Special { get; set; }
        public List<MacroDto>? Macros { get; set; }
    }

    private static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Writes the selected parts of a profile (default: everything).</summary>
    public static string Serialize(Pro3Profile p, Pro3Parts parts = Pro3Parts.All)
    {
        bool Has(Pro3Parts x) => (parts & x) != 0;
        var dto = new ProfileDto
        {
            Parts = parts == Pro3Parts.All ? null : PartNames(parts),
            Name = Has(Pro3Parts.Name) ? p.Name : null,
            Mode = p.Mode.ToString(),
            Mapping = !Has(Pro3Parts.Mapping) ? null : Enumerable.Range(0, Pro3Layout.KeySlots)
                .ToDictionary(i => Pro3Text.Printed(((Pro3KeySlot)i).ToString()), i => Pro3Text.FormatButtons(p.Keys[i])),
            LeftStick = Has(Pro3Parts.Sticks) ? R(p.LeftStick) : null,
            RightStick = Has(Pro3Parts.Sticks) ? R(p.RightStick) : null,
            LeftTrigger = Has(Pro3Parts.Triggers) ? R(p.LeftTrigger ?? Pro3Defaults.Trigger(p.Mode)) : null,
            RightTrigger = Has(Pro3Parts.Triggers) ? R(p.RightTrigger ?? Pro3Defaults.Trigger(p.Mode)) : null,
            RumbleLeft = Has(Pro3Parts.Vibration) ? Pro3Profile.RumbleToLevel(p.RumbleLeft) : null,
            RumbleRight = Has(Pro3Parts.Vibration) ? Pro3Profile.RumbleToLevel(p.RumbleRight) : null,
            XRumbleLeft = Has(Pro3Parts.Vibration) ? R(p.XRumbleLeft) : null,
            XRumbleRight = Has(Pro3Parts.Vibration) ? R(p.XRumbleRight) : null,
            Special = !Has(Pro3Parts.Special) ? null
                : Enum.GetValues<Pro3Special>().Where(f => f != 0 && p.Special.HasFlag(f)).Select(f => f.ToString()).ToList(),
            Macros = !Has(Pro3Parts.Macros) ? null : p.Macros.Select(m => new MacroDto
            {
                Name = m.Name, Trigger = Pro3Text.Printed(m.Trigger.ToString()), IntervalMs = m.IntervalMs,
                Cycles = m.Cycles == Pro3Macro.Forever ? 0 : m.Cycles,
                Steps = Pro3Text.FormatSteps(m.Steps).TrimEnd('\n').Split('\n').Where(l => l.Length > 0).ToList(),
            }).ToList(),
        };
        return JsonSerializer.Serialize(dto, Opts);
    }

    /// <summary>Which parts the file contains.</summary>
    public static Pro3Parts PartsIn(string json) => PartsIn(Parse(json));

    private static Pro3Parts PartsIn(ProfileDto d)
    {
        var parts = Pro3Parts.None;
        if (d.Name != null) parts |= Pro3Parts.Name;
        if (d.Mapping != null) parts |= Pro3Parts.Mapping;
        if (d.LeftStick != null || d.RightStick != null) parts |= Pro3Parts.Sticks;
        if (d.LeftTrigger != null || d.RightTrigger != null) parts |= Pro3Parts.Triggers;
        if (d.RumbleLeft != null || d.RumbleRight != null || d.XRumbleLeft != null || d.XRumbleRight != null) parts |= Pro3Parts.Vibration;
        if (d.Special != null) parts |= Pro3Parts.Special;
        if (d.Macros != null) parts |= Pro3Parts.Macros;
        return parts;
    }

    /// <summary>Full profile from a file; parts missing in the file get the defaults.</summary>
    public static Pro3Profile Deserialize(string json, bool ultimate = false, Pro3Parts parts = Pro3Parts.All)
    {
        var dto = Parse(json);
        var mode = ultimate ? UltimateDefaults.Mode : ModeOf(dto);
        var basis = new Pro3Profile { Name = "", Mode = mode, Keys = DefaultKeys(mode, ultimate) };
        if (ultimate) basis = basis with { LeftTrigger = UltimateDefaults.Trigger, RightTrigger = UltimateDefaults.Trigger };
        return Apply(basis, dto, parts, ultimate);
    }

    private static uint[] DefaultKeys(GamepadMode mode, bool ultimate) => ultimate ? UltimateDefaults.Keys() : Pro3Defaults.Keys(mode);

    /// <summary>Copies the selected parts of the file onto <paramref name="target"/>; everything else stays.</summary>
    public static Pro3Profile ApplyTo(Pro3Profile target, string json, Pro3Parts parts, bool ultimate = false) =>
        Apply(target, Parse(json), parts, ultimate);

    private static Pro3Profile Apply(Pro3Profile t, ProfileDto dto, Pro3Parts parts, bool ultimate)
    {
        parts &= PartsIn(dto);
        bool Has(Pro3Parts x) => (parts & x) != 0;
        if (Has(Pro3Parts.Name)) t = t with { Name = dto.Name! };
        if (Has(Pro3Parts.Mapping))
        {
            var keys = DefaultKeys(t.Mode, ultimate);
            foreach (var (slot, output) in dto.Mapping!)
            {
                var s = Named<Pro3KeySlot>(Alias(slot)) ?? throw new FormatException($"Taste „{slot}“ unbekannt");
                keys[(int)s] = Pro3Text.ParseButtons(output ?? throw new FormatException($"Taste „{slot}“ hat keinen Wert"));
            }
            t = t with { Keys = keys };
        }
        if (Has(Pro3Parts.Sticks))
            t = t with { LeftStick = dto.LeftStick is { } l ? A(l, 128) : t.LeftStick, RightStick = dto.RightStick is { } r ? A(r, 128) : t.RightStick };
        if (Has(Pro3Parts.Triggers))
            t = t with { LeftTrigger = dto.LeftTrigger is { } l ? A(l) : t.LeftTrigger, RightTrigger = dto.RightTrigger is { } r ? A(r) : t.RightTrigger };
        if (Has(Pro3Parts.Vibration))
            t = t with
            {
                RumbleLeft = dto.RumbleLeft is { } rl ? Pro3Profile.RumbleLevel(rl) : t.RumbleLeft,
                RumbleRight = dto.RumbleRight is { } rr ? Pro3Profile.RumbleLevel(rr) : t.RumbleRight,
                XRumbleLeft = dto.XRumbleLeft is { } xl ? A(xl) : t.XRumbleLeft,
                XRumbleRight = dto.XRumbleRight is { } xr ? A(xr) : t.XRumbleRight,
            };
        if (Has(Pro3Parts.Special))
        {
            var special = Pro3Special.None;
            foreach (var f in dto.Special!)
                special |= Named<Pro3Special>(f) ?? throw new FormatException($"Spezialfunktion „{f}“ unbekannt");
            t = t with { Special = special };
        }
        if (Has(Pro3Parts.Macros))
        {
            if (dto.Macros!.Count > Pro3Layout.MacroSlots) throw new FormatException("höchstens 4 Makros");
            if (dto.Macros.Any(m => m?.Name == null || m.Trigger == null || m.Steps == null || m.Steps.Contains(null!)))
                throw new FormatException("Ein Makro in der Datei ist unvollständig");
            t = t with
            {
                Macros = dto.Macros.Select(m => new Pro3Macro(m.Name,
                    Named<Pro3MacroTrigger>(Alias(m.Trigger)) ?? throw new FormatException($"Makro-Auslöser „{m.Trigger}“ unbekannt (PR, PL, L4, R4)"),
                    Pro3Text.ParseSteps(string.Join('\n', m.Steps)),
                    m.Cycles == 0 ? Pro3Macro.Forever : m.Cycles, m.IntervalMs)).ToList(),
            };
            if (t.Macros.Select(m => m.Trigger).Distinct().Count() != t.Macros.Count) throw new FormatException("Zwei Makros liegen auf derselben Taste");
        }
        return t;
    }

    private static ProfileDto Parse(string json)
    {
        try { return JsonSerializer.Deserialize<ProfileDto>(json, Opts) ?? throw new FormatException("leere JSON-Datei"); }
        catch (JsonException e)
        {
            throw new FormatException("Das ist keine gültige Profil-Datei" + (e.LineNumber is { } n ? $" (Zeile {n + 1}{(e.Path is { Length: > 1 } p ? $", {p[2..]}" : "")})" : ""), e);
        }
    }

    /// <summary>Exactly one of the names; Enum.TryParse would also take any number and lists like "A,B".</summary>
    private static T? Named<T>(string? s) where T : struct, Enum =>
        Enum.GetNames<T>().FirstOrDefault(n => n.Equals(s?.Trim(), StringComparison.OrdinalIgnoreCase)) is { } name ? Enum.Parse<T>(name) : null;

    private static GamepadMode ModeOf(ProfileDto dto) =>
        Named<GamepadMode>(dto.Mode) ?? throw new FormatException($"Modus „{dto.Mode}“ unbekannt");

    private static readonly (Pro3Parts Part, string Name)[] PartNameTable =
    [
        (Pro3Parts.Name, "name"), (Pro3Parts.Mapping, "mapping"), (Pro3Parts.Sticks, "sticks"),
        (Pro3Parts.Triggers, "triggers"), (Pro3Parts.Vibration, "vibration"), (Pro3Parts.Special, "special"),
        (Pro3Parts.Macros, "macros"),
    ];

    private static List<string> PartNames(Pro3Parts parts) =>
        PartNameTable.Where(x => (parts & x.Part) != 0).Select(x => x.Name).ToList();

    /// <summary>"mapping,macros" → parts (also accepts the German UI words).</summary>
    public static Pro3Parts ParseParts(string list)
    {
        var parts = Pro3Parts.None;
        foreach (var raw in list.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var w = raw.ToLowerInvariant();
            parts |= w switch
            {
                "alles" or "all" => Pro3Parts.All,
                "belegung" => Pro3Parts.Mapping,
                "trigger" => Pro3Parts.Triggers,
                "vibration" or "rumble" => Pro3Parts.Vibration,
                "spezial" => Pro3Parts.Special,
                "makros" => Pro3Parts.Macros,
                _ => PartNameTable.FirstOrDefault(x => x.Name == w).Part is var p && p != Pro3Parts.None ? p
                    : throw new FormatException($"Teil „{raw}“ unbekannt (name, mapping, sticks, triggers, vibration, special, macros)"),
            };
        }
        return parts != Pro3Parts.None ? parts : throw new FormatException("Keine Teile angegeben (name, mapping, sticks, triggers, vibration, special, macros)");
    }

    /// <summary>Names as printed on the Pro 3 (verified on the device 2026-12-05): back paddles PR = P1, PL = P2;
    /// small top-edge buttons L4 = P3, R4 = P4.</summary>
    private static string Alias(string s) => s.Trim().ToUpperInvariant() switch
    {
        "PR" => "P1", "PL" => "P2", "L4" => "P3", "R4" => "P4", _ => s,
    };

    private static RangeDto R(AxisRange r) => new() { Start = r.Start, End = r.End };
    private static AxisRange A(RangeDto r, int max = 255) => r.Start <= r.End && r.End <= max ? new(r.Start, r.End)
        : throw new FormatException($"Bereich {r.Start}–{r.End} geht nicht (0 bis {max}, Anfang vor Ende)");
}
