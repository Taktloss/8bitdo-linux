using System.Globalization;
using System.Text;

namespace EightBitDo.Devices.Pro3;

/// <summary>Human-readable names for buttons and a line format for macro steps.</summary>
public static class Pro3Text
{
    /// <summary>Internal back-button names P1–P4 → names printed on the Pro 3 (PR, PL, L4, R4); others unchanged.</summary>
    public static string Printed(string name) => name switch
    {
        "P1" => "PR", "P2" => "PL", "P3" => "L4", "P4" => "R4", _ => name,
    };

    private static readonly Pro3Button[] Singles =
        Enum.GetValues<Pro3Button>().Where(b => b != Pro3Button.None).ToArray();

    /// <summary>"A+B", "-" for none, "0x…" for unknown bits.</summary>
    public static string FormatButtons(uint mask)
    {
        if (mask == 0) return "-";
        var parts = new List<string>();
        foreach (var b in Singles)
            if ((mask & (uint)b) != 0) { parts.Add(b.ToString()); mask &= ~(uint)b; }
        if (mask != 0) parts.Add($"0x{mask:x}");
        return string.Join("+", parts);
    }

    public static uint ParseButtons(string s)
    {
        s = s.Trim();
        if (s is "" or "-" or "None" or "none") return 0;
        uint mask = 0;
        foreach (var part in s.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                mask |= uint.TryParse(part[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var bits)
                    ? bits : throw new FormatException($"„{part}“ ist kein gültiger Wert");
            else if (!char.IsAsciiDigit(part[0]) && Enum.TryParse<Pro3Button>(part, true, out var b) && Enum.IsDefined(b))
                mask |= (uint)b;
            else
                throw new FormatException($"Unbekannte Taste „{part}“. Erlaubt: {string.Join(", ", Singles)}");
        }
        return mask;
    }

    /// <summary>
    /// One step per line: <c>BUTTONS MS [L=x,y] [R=x,y] [T=value]</c>, e.g. <c>A+B 120</c>, <c>- 500</c> (pause),
    /// <c>- 200 L=0,127</c> (left stick fully left). Sticks 0..255, 127 = centre. <c>#</c> starts a comment.
    /// </summary>
    public static string FormatSteps(IEnumerable<MacroStep> steps)
    {
        var sb = new StringBuilder();
        foreach (var st in steps)
        {
            sb.Append(FormatButtons(st.Buttons)).Append(' ').Append(st.Milliseconds);
            if (st.LeftStick != MacroStep.Centre) sb.Append($" L={st.LeftStick & 0xFF},{st.LeftStick >> 8}");
            if (st.RightStick != MacroStep.Centre) sb.Append($" R={st.RightStick & 0xFF},{st.RightStick >> 8}");
            if (st.TriggerValue != 0) sb.Append($" T={st.TriggerValue}");
            sb.Append('\n');
        }
        return sb.ToString();
    }

    public static List<MacroStep> ParseSteps(string text)
    {
        var steps = new List<MacroStep>();
        int lineNo = 0;
        foreach (var raw in text.Split('\n'))
        {
            lineNo++;
            var line = raw.Split('#')[0].Trim();
            if (line.Length == 0) continue;
            var tok = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            try
            {
                if (tok.Length < 2) throw new FormatException("erwartet: TASTEN MILLISEKUNDEN");
                ushort ms = ushort.Parse(tok[1], CultureInfo.InvariantCulture);
                ushort buttons = checked((ushort)ParseButtons(tok[0]));
                ushort l = MacroStep.Centre, r = MacroStep.Centre, t = 0;
                foreach (var opt in tok.Skip(2))
                {
                    var kv = opt.Split('=', 2);
                    if (kv.Length != 2) throw new FormatException($"„{opt}“ verstehe ich nicht");
                    switch (kv[0].ToUpperInvariant())
                    {
                        case "L": l = ParseStick(kv[1]); break;
                        case "R": r = ParseStick(kv[1]); break;
                        case "T": t = ushort.Parse(kv[1], CultureInfo.InvariantCulture); break;
                        default: throw new FormatException($"„{opt}“ verstehe ich nicht");
                    }
                }
                steps.Add(new MacroStep(ms, buttons, t, l, r));
            }
            catch (Exception e) when (e is FormatException or OverflowException)
            {
                throw new FormatException($"Makro-Zeile {lineNo}: {e.Message}", e);
            }
        }
        if (steps.Count > 200) throw new FormatException("Ein Makro darf höchstens 200 Schritte haben");
        return steps;
    }

    private static ushort ParseStick(string v)
    {
        var xy = v.Split(',');
        if (xy.Length != 2) throw new FormatException($"Stick „{v}“: erwartet x,y");
        return (ushort)(byte.Parse(xy[0], CultureInfo.InvariantCulture) | byte.Parse(xy[1], CultureInfo.InvariantCulture) << 8);
    }
}
