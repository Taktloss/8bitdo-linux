using System.Buffers.Binary;
using EightBitDo.Devices.Pro3;

namespace EightBitDo.Devices;

/// <summary>Step data of one Pro 3 macro; it lives in its own flash block, not in the config record.</summary>
public sealed record MacroData(int Profile, int Index, byte[] Steps);

/// <summary>
/// Everything needed to put a controller back: the record exactly as the device sent it plus, for the Pro 3, the macro steps.
/// File: the record, then optionally <c>"8BMACRO1"</c>, u8 count, count × (u8 profile, u8 index, u16 length, data).
/// Ultimate files hold the 0x674-byte cable record, which contains its macros.
/// </summary>
public sealed class ConfigBackup
{
    private static readonly byte[] Magic = "8BMACRO1"u8.ToArray();

    public byte[] Image { get; }
    public IReadOnlyList<MacroData> Macros { get; }
    public bool IsUltimate { get; }
    /// <summary>Ultimate backup written before 1.7.1: converted to the Pro 3 layout, its macros were not saved.</summary>
    public bool IsOldUltimate { get; }
    public Pro3Config Config { get; }

    public ConfigBackup(byte[] image, IReadOnlyList<MacroData>? macros = null)
    {
        Image = image;
        Macros = macros ?? [];
        bool cable = image.Length == UltimateLayout.CableSize;
        Config = new Pro3Config(cable ? UltimateLayout.ExpandCable(image) : image);
        // a Pro 3 with a profile always has the X vibration block at the end; the converted record is empty after the key maps
        IsOldUltimate = !cable && Enumerable.Range(0, Pro3Layout.ProfileCount).Any(Config.IsEnabled)
                        && image.AsSpan(Pro3Layout.Macro).IndexOfAnyExcept((byte)0xFF) < 0;
        IsUltimate = cable || IsOldUltimate;
    }

    /// <summary>Macros the record mentions but whose steps are not in the file (all backups before 1.7.1).</summary>
    public IReadOnlyList<string> MissingMacros => IsUltimate ? [] :
        (from p in Enumerable.Range(0, Pro3Layout.ProfileCount)
         from i in Enumerable.Range(0, Pro3Layout.MacroSlots)
         let h = Config.IsEnabled(p) ? Config.MacroHeader(p, i) : null
         where h != null && !Macros.Any(m => m.Profile == p && m.Index == i && m.Steps.Length == h.Steps * MacroStep.Size)
         select $"Profil {p + 1} „{h.Name}“").ToList();

    public byte[] ToBytes()
    {
        if (Macros.Count == 0) return (byte[])Image.Clone();
        using var ms = new MemoryStream();
        ms.Write(Image);
        ms.Write(Magic);
        ms.WriteByte((byte)Macros.Count);
        Span<byte> len = stackalloc byte[2];
        foreach (var m in Macros)
        {
            ms.WriteByte((byte)m.Profile);
            ms.WriteByte((byte)m.Index);
            BinaryPrimitives.WriteUInt16LittleEndian(len, (ushort)m.Steps.Length);
            ms.Write(len);
            ms.Write(m.Steps);
        }
        return ms.ToArray();
    }

    /// <summary>Reads a file and refuses everything that does not look like the record of a Pro 3 or Ultimate.</summary>
    public static ConfigBackup Parse(byte[] file)
    {
        static InvalidDataException Bad(string why) => new("Das ist keine brauchbare Sicherung eines Pro 3 oder Ultimate Bluetooth: " + why);

        ConfigBackup b;
        if (file.Length == UltimateLayout.CableSize) b = new(file);
        else if (file.Length == Pro3Layout.Size) b = new(file);
        else if (file.Length > Pro3Layout.Size && file.AsSpan(Pro3Layout.Size).StartsWith(Magic))
            b = new(file[..Pro3Layout.Size], ReadMacros(file.AsSpan(Pro3Layout.Size + Magic.Length)) ?? throw Bad("die Makros sind beschädigt"));
        else throw Bad($"falsche Größe ({file.Length} Byte)");

        // the arcade model has exactly the Pro 3 offsets
        var img = b.Config.ToArray();
        var problems = PadModel.Arcade.LayoutProblems(img);
        if (problems.Count > 0) throw Bad("der Aufbau passt nicht (" + string.Join(", ", problems.Take(4)) + (problems.Count > 4 ? " …" : "") + ")");
        if (img.AsSpan(Pro3Layout.Map, Pro3Layout.ProfileCount * Pro3Layout.MapSize).IndexOfAnyExcept((byte)0) < 0) throw Bad("sie ist leer");
        return b;
    }

    private static List<MacroData>? ReadMacros(ReadOnlySpan<byte> s)
    {
        var list = new List<MacroData>();
        if (s.IsEmpty) return null;
        int count = s[0];
        s = s[1..];
        for (; count > 0; count--)
        {
            if (s.Length < 4 || s[0] >= Pro3Layout.ProfileCount || s[1] >= Pro3Layout.MacroSlots) return null;
            int n = BinaryPrimitives.ReadUInt16LittleEndian(s[2..]);
            if (n == 0 || n % MacroStep.Size != 0 || n > 200 * MacroStep.Size || s.Length < 4 + n) return null;
            list.Add(new MacroData(s[0], s[1], s.Slice(4, n).ToArray()));
            s = s[(4 + n)..];
        }
        return s.IsEmpty ? list : null;
    }
}
