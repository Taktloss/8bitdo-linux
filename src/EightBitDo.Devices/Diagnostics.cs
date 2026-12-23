using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using EightBitDo.Devices.Pro3;
using EightBitDo.Firmware;
using EightBitDo.Hid;
using EightBitDo.Protocol;

namespace EightBitDo.Devices;

public sealed record DiagRead(int Total, string Data, string? Error);

/// <param name="Frames">First raw reports in both directions: "&gt; hex" sent, "&lt; hex" received.</param>
public sealed record DiagDevice(string Usb, string Name, string Descriptor, bool ConfigInterface, string Framing,
                                string? Version, string? PadPid, IReadOnlyList<DiagRead> Reads, IReadOnlyList<string> Frames, string? Error);

/// <summary>
/// Diagnostic file a user with an unknown controller can attach to a GitHub issue. Collected with read commands only
/// (<see cref="ReadOnlyTransport"/>); nothing is sent anywhere from here. Holds no serial numbers, user names or paths,
/// but the raw config does contain the profile and macro names.
/// </summary>
public sealed record Diagnostics(int Format, string Program, IReadOnlyList<DiagDevice> Devices)
{
    public const int CurrentFormat = 1;
    private const int MaxFrames = 24, MaxImage = 0x4000;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public const string FileName = "8bitdo-diagnose.json";

    /// <summary>What the user should know before sharing the file.</summary>
    public const string Contents = "Inhalt: Kennungen der 8BitDo-Geräte und ihre gelesenen Einstellungen, auch Profil- und Makronamen. " +
                                   "Keine Seriennummern, Benutzernamen oder Pfade. GitHub-Meldungen sind öffentlich.";

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Files come from strangers: anything malformed ends in a <see cref="FormatException"/>.</summary>
    public static Diagnostics FromJson(string json)
    {
        Diagnostics? d;
        try { d = JsonSerializer.Deserialize<Diagnostics>(json, Json); }
        catch (JsonException e) { throw new FormatException("Keine gültige Diagnose-Datei: " + e.Message); }
        if (d is not { Format: CurrentFormat, Devices: not null }
            || d.Devices.Any(x => x is not { Usb: not null, Name: not null, Descriptor: not null, Reads: not null, Frames: not null }
                                  || x.Reads.Any(r => r is not { Data: not null } || r.Data.Length > 2 * MaxImage)))
            throw new FormatException("Keine gültige Diagnose-Datei (Format unbekannt)");
        return d;
    }

    // ------------------------------------------------------------------ collecting

    /// <summary>Record sizes to try for a pad PID; empty = the Windows software gives no hint, so nothing is read.</summary>
    public static int[] Sizes(int pid) => pid switch
    {
        0x6012 or 0x6013 => [0x638],
        0x600F or 0x6011 => [0xAD0],
        0x600B or 0x600C or 0x6009 or 0x600A => [0x92C],
        0x2062 => [0xA68],
        0x6003 or 0x6006 or 0x3010 or 0x3011 or 0x3012 or 0x3013 => [0x674, 0x914],
        _ => [],
    };

    /// <summary>Only what the Windows software itself asks this way gets a command; everything else is just listed.</summary>
    public static bool MayAsk(HidrawInfo i) => i.IsConfigInterface
        && (i.ProductId == 0x310B || Sizes(i.ProductId).Length > 0 || Pro3Device.IsPro3(i));

    /// <summary>Length byte after 0x81: the DLL leaves it out only for these pads (FUN_1040d290).</summary>
    private static bool HasLengthByte(ushort pid) => pid is 0x6003 or 0x6006 or (>= 0x3010 and <= 0x3013);
    /// <summary>Old pads have a u32 length where newer ones have u16 length + u16 CRC.</summary>
    private static bool HasCrc(ushort pid) => pid is not (0x6003 or 0x3012 or 0x3013);

    public static Diagnostics Collect()
    {
        var hid = HidrawEnumerator.Enumerate().Where(d => d.VendorId == HidrawEnumerator.Vendor8BitDo).ToList();
        var d = Collect(hid, i => new HidrawDevice(i.DevicePath));
        return d with { Devices = [.. d.Devices, .. UsbOnly(hid.Select(h => h.ProductId).ToHashSet())] };
    }

    /// <summary>8BitDo devices without any hidraw node, e.g. a pad in a mode that has no config interface: USB IDs only.</summary>
    public static IEnumerable<DiagDevice> UsbOnly(IReadOnlySet<ushort> known, string sysRoot = "/sys/bus/usb/devices")
    {
        if (!Directory.Exists(sysRoot)) yield break;
        foreach (var dir in Directory.GetFileSystemEntries(sysRoot).Order(StringComparer.Ordinal))
        {
            string Attr(string n)
            {
                try { return File.ReadAllText(Path.Combine(dir, n)).Trim(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
            }
            if (Attr("idVendor") != "2dc8" || !ushort.TryParse(Attr("idProduct"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var pid)
                || known.Contains(pid)) continue;
            yield return new DiagDevice($"2dc8:{pid:x4}", Attr("product"), "", false, $"nur USB, Geräteversion {Attr("bcdDevice")}", null, null, [], [], null);
        }
    }

    public static Diagnostics Collect(IEnumerable<HidrawInfo> devices, Func<HidrawInfo, IReportTransport> open) =>
        new(CurrentFormat, AppUpdateCheck.Current.ToString(), devices.Select(i => Ask(i, open)).ToList());

    private static DiagDevice Ask(HidrawInfo info, Func<HidrawInfo, IReportTransport> open)
    {
        bool len = HasLengthByte(info.ProductId), crc = HasCrc(info.ProductId);
        var result = new DiagDevice($"{info.VendorId:x4}:{info.ProductId:x4}", info.Name, Convert.ToHexString(info.ReportDescriptor),
            info.IsConfigInterface, (len ? "Längenbyte" : "ohne Längenbyte") + (crc ? "" : ", Länge u32"), null, null, [], [], null);
        if (!MayAsk(info)) return result with { Framing = "nicht abgefragt" };

        var frames = new List<string>();
        var reads = new List<DiagRead>();
        AdvanceClient.VersionInfo? version = null;
        string? error = null;
        try
        {
            IReportTransport io = new Recorder(open(info), frames);
            if (len) io = new LengthPrefixTransport(io);
            using var client = new AdvanceClient(new ReadOnlyTransport(io));
            version = client.ReadVersion();
            var sizes = version != null ? Sizes(version.PadProductId) : [];
            if (sizes.Length == 0) sizes = Sizes(info.ProductId);
            foreach (int total in sizes) reads.Add(ReadImage(client, total, crc));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // keep device paths and system texts out of the file
            error = e is UnauthorizedAccessException ? "keine Zugriffsrechte (udev-Regel?)" : e.GetType().Name;
        }
        return result with
        {
            Version = version == null ? null : Convert.ToHexString(version.Raw), PadPid = version?.PadProductId.ToString("x4"),
            Reads = reads, Frames = frames, Error = error,
        };
    }

    /// <summary>Like <see cref="AdvanceClient.ReadConfig"/>, but gives up quickly and keeps what arrived.</summary>
    private static DiagRead ReadImage(AdvanceClient client, int total, bool crc)
    {
        var buf = new List<byte>(total);
        for (int fails = 0; buf.Count < total;)
        {
            client.Send(Frame.Request(Cmd.ReadConfig, 0, default, (uint)total, (uint)buf.Count,
                lengthField: (ushort)Math.Min(Frame.MaxPayload, total - buf.Count), crcField: crc ? null : (ushort)0));
            if (client.Receive(Cmd.ReadConfig) is { Data.Length: > 0 } r)
            {
                buf.AddRange(r.Data.Take(total - buf.Count));
                fails = 0;
            }
            else if (++fails >= 5) return new DiagRead(total, Convert.ToHexString(buf.ToArray()), $"keine Antwort bei 0x{buf.Count:x}");
        }
        return new DiagRead(total, Convert.ToHexString(buf.ToArray()), null);
    }

    private sealed class Recorder(IReportTransport inner, List<string> log) : IReportTransport
    {
        private int _skipped;

        public void Write(ReadOnlySpan<byte> f)
        {
            Add('>', f);
            inner.Write(f);
        }

        public int Read(Span<byte> buffer, int timeoutMs)
        {
            int n = inner.Read(buffer, timeoutMs);
            // stick and button reports would fill the log: keep a few samples only
            if (n > 0 && (buffer[0] == Frame.InReportId || _skipped++ < 3)) Add('<', buffer[..n]);
            return n;
        }

        private void Add(char dir, ReadOnlySpan<byte> f)
        {
            if (log.Count < MaxFrames) log.Add($"{dir} {Convert.ToHexString(f)}");
        }

        public void Dispose() => inner.Dispose();
    }

    // ------------------------------------------------------------------ issue

    /// <summary>GitHub form; the user attaches the file and sends it. Questions cover what the bytes cannot tell.</summary>
    public string IssueUrl()
    {
        var list = string.Join("\n", Devices.Select(d => $"- {d.Usb} {d.Name}" + (d.PadPid == null ? "" : $" (Pad 0x{d.PadPid})")));
        var body = $"""
            **Bitte die Diagnose-Datei (.json) hier in das Textfeld ziehen.**

            **Welcher Controller ist es genau?** (Modell, Farbe, per Kabel oder Empfänger)

            **Was ist in Profil 1 eingestellt?** (Name, umgelegte Tasten, Makros – so lassen sich die Daten zuordnen)

            **Gefunden:**
            {(list.Length == 0 ? "- nichts" : list)}

            **Programmversion:** {Program}
            """;
        return $"{AppUpdateCheck.RepoUrl}/issues/new?title={Uri.EscapeDataString("Controller-Diagnose")}&body={Uri.EscapeDataString(body)}";
    }

    // ------------------------------------------------------------------ evaluating a received file

    /// <summary>Text report for us: known layouts decoded, for all others the positions of block flags and texts.</summary>
    public IReadOnlyList<string> Analyse()
    {
        var o = new List<string> { $"Programmversion {Clean(Program)}, {Devices.Count} Interface(s)" };
        foreach (var d in Devices)
        {
            o.Add("");
            o.Add($"== {Clean(d.Usb)} {Clean(d.Name)}{(d.ConfigInterface ? " [Konfiguration]" : "")}");
            o.Add($"   Rahmen: {Clean(d.Framing)}; Version: {Clean(d.Version ?? "keine Antwort")}; Pad: {Clean(d.PadPid ?? "?")}{(d.Error == null ? "" : $"; Fehler: {Clean(d.Error)}")}");
            foreach (var r in d.Reads)
            {
                byte[] img;
                try { img = Convert.FromHexString(r.Data); }
                catch (FormatException) { o.Add($"   0x{r.Total:x}: beschädigte Daten"); continue; }
                o.Add($"   Lesen mit Größe 0x{r.Total:x}: {img.Length} Byte{(r.Error == null ? "" : $", {Clean(r.Error)}")}");
                _ = int.TryParse(d.PadPid, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int pid);
                if (Decode(pid, img) is { } known)
                {
                    o.Add($"   Aufbau {known.Name}: {(known.Problems.Count == 0 ? "passt" : "passt nicht: " + string.Join(", ", known.Problems))}");
                    for (int p = 0; p < Pro3Layout.ProfileCount; p++)
                    {
                        o.Add($"   Profil {p + 1}: {Clean(known.Config.GetProfile(p)?.Name ?? "")}");
                        o.AddRange(PadModel.Describe(known.Config, p).Select(l => "     " + Clean(l)));
                    }
                }
                o.Add("   Block-Kennungen bei: " + string.Join(" ", FlagOffsets(img).Select(x => $"{x:x}")));
                foreach (var (off, text) in Texts(img)) o.Add($"   Text bei 0x{off:x}: „{text}“");
            }
        }
        return o;
    }

    /// <summary>The layout that belongs to the pad, or for the Pro 2 family the Ultimate layout of the same size as a guess.</summary>
    private static (string Name, Pro3Config Config, IReadOnlyList<string> Problems)? Decode(int pid, byte[] img)
    {
        if (PadModel.FromPid(pid) is { } m && m.Size == img.Length) return (m.Name, m.ToPro3(img), m.LayoutProblems(img));
        (string Name, byte[] Image)? pro = img.Length switch
        {
            Pro3Layout.Size when pid is 0x6009 or 0x600A => ("Pro 3", img),
            UltimateLayout.Size => ("wie Ultimate Bluetooth (Vermutung)", UltimateLayout.Expand(img)),
            UltimateLayout.CableSize => ("wie Ultimate am Kabel (Vermutung)", UltimateLayout.ExpandCable(img)),
            _ => null,
        };
        if (pro is not { } g) return null;
        // the arcade model has exactly the Pro 3 offsets, so it can check the expanded image
        return (g.Name, new Pro3Config(g.Image), PadModel.Arcade.LayoutProblems(g.Image));
    }

    public static IEnumerable<int> FlagOffsets(byte[] img)
    {
        for (int i = 0; i + 4 <= img.Length; i += 4)
            if (BinaryPrimitives.ReadUInt32LittleEndian(img.AsSpan(i)) == Pro3Layout.EnableFlag) yield return i;
    }

    /// <summary>Names are UTF-16BE; three or more printable Latin characters in a row count as text.</summary>
    public static IEnumerable<(int Offset, string Text)> Texts(byte[] img)
    {
        var sb = new StringBuilder();
        for (int i = 0; i + 2 <= img.Length + 2; i += 2)
        {
            int c = i + 2 <= img.Length ? img[i] << 8 | img[i + 1] : 0;
            if (c is (>= 0x20 and < 0x7F) or (>= 0xA0 and < 0x180)) { sb.Append((char)c); continue; }
            if (sb.Length >= 3) yield return (i - 2 * sb.Length, sb.ToString());
            sb.Clear();
        }
    }

    /// <summary>No control characters from a foreign file on the terminal.</summary>
    private static string Clean(string s) => new(s.Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format ? '?' : c).ToArray());
}
