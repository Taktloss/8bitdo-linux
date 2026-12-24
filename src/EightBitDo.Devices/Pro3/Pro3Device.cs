using EightBitDo.Hid;
using EightBitDo.Protocol;

namespace EightBitDo.Devices.Pro3;

/// <summary>High-level access to a Pro 3 via its receiver/cable config interface.</summary>
public sealed class Pro3Device : IDisposable
{
    public HidrawInfo Info { get; }
    public AdvanceClient Client { get; }

    /// <summary>Ultimate Bluetooth on the cable in config mode (2dc8:6007): 20 key slots, no macros here.</summary>
    public bool IsUltimate { get; }

    private readonly HidrawDevice? _raw;
    private byte[]? _cableImage;   // last record read from the Ultimate; its macro area is written back unchanged

    private Pro3Device(HidrawInfo info, AdvanceClient client, HidrawDevice? ultimateRaw = null)
    {
        Info = info;
        Client = client;
        _raw = ultimateRaw;
        IsUltimate = ultimateRaw != null;
    }

    /// <summary>
    /// Config interfaces of a Pro 3 only. Other 8BitDo devices share PIDs (e.g. 0x3109 = idle receiver/dock of
    /// the Ultimate too), so the product name decides – never talk Pro 3 protocol to another controller.
    /// </summary>
    public static IEnumerable<HidrawInfo> Find() =>
        HidrawEnumerator.Find8BitDoConfigInterfaces().Where(i => IsPro3(i) || IsUltimateCable(i));

    public static bool IsPro3(HidrawInfo info) => info.Name.Contains("Pro 3", StringComparison.OrdinalIgnoreCase);

    /// <summary>Ultimate Bluetooth on the cable after <see cref="UltimateSwitch.SendKnock"/> (config mode 6007).
    /// While in this mode the controller sends no gamepad input – <see cref="ReturnToGamepad"/> ends it.</summary>
    public static bool IsUltimateCable(HidrawInfo info) =>
        info.ProductId == UltimateSwitch.ConfigPid && info.Name.Contains("Ultimate", StringComparison.OrdinalIgnoreCase);

    public static Pro3Device Open(HidrawInfo info)
    {
        if (!IsUltimateCable(info)) return new(info, AdvanceClient.Open(info.DevicePath));
        var raw = new HidrawDevice(info.DevicePath);
        var dev = new Pro3Device(info, new AdvanceClient(new LengthPrefixTransport(raw)) { ChunkSize = Frame.MaxPayload }, raw);
        // like the Ultimate Software V1: channel-0 hello (00 21 01), then input reports off (Reportstate 0)
        dev.SendRaw(0x00, 0x21, 0x01);
        // its answer carries the firmware version like the dock's: 02 xx VV … (0x6F → 1.11, verified 2026-12-13)
        var buf = new byte[Frame.ReportSize];
        for (var end = Environment.TickCount64 + 300; dev.UltimateFirmware == null && Environment.TickCount64 < end;)
        {
            int n = raw.Read(buf, (int)Math.Max(1, end - Environment.TickCount64));
            if (n == 0) break;
            dev.UltimateFirmware = InstalledFirmware.ParseDockVersion(buf.AsSpan(0, n));
        }
        dev.Client.Drain();
        dev.Client.Transfer(Frame.Plain(Cmd.ReportState, Cmd.ReportsPause), Cmd.ReportState);
        return dev;
    }

    /// <summary>
    /// Ultimate on the cable: returns its config interface, switching it into config mode first if it is a
    /// normal gamepad right now. Null when no Ultimate is on the cable (dock/2.4 GHz do not work here).
    /// </summary>
    public static HidrawInfo? EnterUltimateConfig(TimeSpan? timeout = null)
    {
        static HidrawInfo? Cable() => HidrawEnumerator.Find8BitDoConfigInterfaces().FirstOrDefault(IsUltimateCable);
        if (Cable() is { } ready) return ready;
        // right after a switch back the gamepad node takes a moment to appear
        string? ev = null;
        UltimateSwitch.WaitFor(() => (ev = UltimateSwitch.FindXInput()) != null, TimeSpan.FromSeconds(3));
        if (ev == null) return null;
        UltimateSwitch.SendKnock(ev);
        HidrawInfo? found = null;
        UltimateSwitch.WaitFor(() => (found = Cable()) != null, timeout ?? TimeSpan.FromSeconds(8));
        if (found != null) Thread.Sleep(300);   // let udev finish the permissions
        return found;
    }

    /// <summary>Channel-0 frame <c>81 05 | bytes</c> of the Ultimate (not an Advance frame).</summary>
    private void SendRaw(params byte[] bytes)
    {
        var f = new byte[Frame.ReportSize];
        f[0] = Frame.OutReportId;
        f[1] = 0x05;
        bytes.CopyTo(f, 2);
        _raw!.Write(f);
    }

    /// <summary>Ultimate only: leaves config mode (Reportstate 1, then <c>00 51 02</c> three times as V1 does).
    /// The controller re-enumerates as the normal gamepad 2dc8:3106; this object is unusable afterwards.</summary>
    public void ReturnToGamepad()
    {
        if (!IsUltimate) return;
        try
        {
            Client.Send(Frame.Plain(Cmd.ReportState, Cmd.ReportsResume));
            for (int i = 0; i < 3; i++)
            {
                SendRaw(0x00, 0x51, 0x02);
                Thread.Sleep(10);
            }
        }
        catch (IOException) { /* already gone */ }
    }

    /// <summary>Optional choice for <see cref="OpenFirst"/>: "receiver", "kabel", "ultimate" or a /dev/hidrawN path.</summary>
    public static string? Preferred { get; set; }

    public static bool IsReceiver(HidrawInfo info) => info.Name.Contains("Receiver", StringComparison.OrdinalIgnoreCase);

    public static Pro3Device OpenFirst() => Open(Pick(Find().ToList(), Preferred));

    /// <summary>The wanted device; throws when none or more than one fits – never guesses which one is meant.</summary>
    public static HidrawInfo Pick(IReadOnlyList<HidrawInfo> all, string? preferred)
    {
        var fit = preferred?.ToLowerInvariant() switch
        {
            null => all.ToList(),
            "receiver" => all.Where(i => IsPro3(i) && IsReceiver(i)).ToList(),
            "kabel" => all.Where(i => !IsReceiver(i)).ToList(),
            "ultimate" => all.Where(IsUltimateCable).ToList(),
            _ => all.Where(i => i.DevicePath == preferred).ToList(),
        };
        if (fit.Count == 1) return fit[0];
        if (fit.Count == 0) throw new IOException(preferred == null
            ? "Kein Pro 3 gefunden (Receiver eingesteckt, Pad an?)"
            : $"Kein Controller für --geraet {preferred} gefunden");
        throw new InvalidOperationException("Mehrere Controller passen – bitte mit --geraet receiver | kabel | ultimate | /dev/hidrawN auswählen:\n" +
                                            string.Join("\n", fit.Select(i => $"  {i.DevicePath}  {i.Name}")));
    }

    public void Dispose() => Client.Dispose();

    /// <summary>The Ultimate on the cable does not answer cmd 0x100 (V1 never asks), so null there.</summary>
    public AdvanceClient.VersionInfo? ReadVersion() => IsUltimate ? null : Client.ReadVersion();

    /// <summary>Ultimate on the cable: firmware version from the answer to the hello in <see cref="Open"/>
    /// (e.g. "1.11"), null if it did not answer. The Ultimate does not answer the version command.</summary>
    public string? UltimateFirmware { get; private set; }

    public Pro3Config ReadConfig()
    {
        if (!IsUltimate) return new(Client.ReadConfig(Pro3Layout.Size));
        _cableImage = Client.ReadConfig(UltimateLayout.CableSize);
        return new(UltimateLayout.ExpandCable(_cableImage));
    }

    public int ReadCurrentSlot()
    {
        var head = Client.ReadConfig(0x14);
        return head[Pro3Layout.SlotOffset] | head[Pro3Layout.SlotOffset + 1] << 8;
    }

    /// <summary>
    /// Writes a complete config image (+ commit), then the macro step blocks of <paramref name="macroProfile"/>,
    /// and verifies by reading back. cur_slot is ignored in the comparison (the pad owns it).
    /// </summary>
    public void WriteConfig(Pro3Config cfg, int macroProfile = -1, IReadOnlyList<Pro3Macro>? macros = null)
    {
        if (IsUltimate)
        {
            WriteUltimate(cfg.ToArray(), macroProfile, macros);
            return;
        }
        WritePro3(cfg, macros == null || macroProfile < 0 ? []
            : macros.Select((m, i) => new MacroData(macroProfile, i, Pro3Config.EncodeSteps(m.Steps))).ToList());
    }

    private void WritePro3(Pro3Config cfg, IReadOnlyList<MacroData> macros)
    {
        var img = cfg.ToArray();
        ushort Sub(MacroData m) => (ushort)((byte)cfg.Mode << 8 | m.Profile);
        using (Client.PauseReports())
        {
            Client.WriteConfig(0, img, img.Length);
            Client.Commit();
            foreach (var m in macros)
            {
                Client.EraseMacro(Sub(m), m.Index);
                Client.WriteMacro(Sub(m), m.Index, m.Steps);
            }
        }
        var back = Client.ReadConfig(Pro3Layout.Size);
        if (!SameIgnoringSlot(back, img))
            throw new IOException("Zurückgelesene Config weicht vom geschriebenen Image ab");
        if (macros.Count == 0) return;
        using (Client.PauseReports())
            foreach (var m in macros)
                if (!Client.ReadMacro(Sub(m), m.Index, m.Steps.Length).AsSpan().SequenceEqual(m.Steps))
                    throw new IOException($"Makro {m.Index + 1} in Profil {m.Profile + 1}: zurückgelesene Schritte weichen ab");
    }

    /// <summary>Complete state for a backup. With <paramref name="allowMissingMacros"/> macros that cannot be read
    /// (controller off) are left out, see <see cref="ConfigBackup.MissingMacros"/>; before a write they are required.</summary>
    public ConfigBackup ReadBackup(bool allowMissingMacros = false)
    {
        var cfg = ReadConfig();
        if (IsUltimate) return new ConfigBackup(_cableImage!);
        var macros = new List<MacroData>();
        var wanted = (from p in Enumerable.Range(0, Pro3Layout.ProfileCount) where cfg.IsEnabled(p)
                      from i in Enumerable.Range(0, Pro3Layout.MacroSlots)
                      let h = cfg.MacroHeader(p, i) where h != null select (p, i, h.Steps)).ToList();
        if (wanted.Count > 0)
            using (Client.PauseReports())
                try
                {
                    foreach (var (p, i, steps) in wanted)
                        macros.Add(new MacroData(p, i, Client.ReadMacro((ushort)((byte)cfg.Mode << 8 | p), i, steps * MacroStep.Size)));
                }
                catch (IOException) when (allowMissingMacros) { }
        return new ConfigBackup(cfg.ToArray(), macros);
    }

    /// <summary>Puts a backup back, including the macros it contains, and verifies it.</summary>
    public void Restore(ConfigBackup b)
    {
        if (b.IsUltimate != IsUltimate)
            throw new InvalidOperationException($"Die Sicherung stammt von einem {(b.IsUltimate ? "Ultimate Bluetooth" : "Pro 3")}, " +
                                                $"angeschlossen ist ein {(IsUltimate ? "Ultimate Bluetooth" : "Pro 3")} – nichts geschrieben");
        if (!IsUltimate) WritePro3(b.Config, b.Macros);
        else if (b.IsOldUltimate) WriteUltimate(b.Image, -1, null);
        else WriteCable(b.Image);
    }

    /// <summary>cmd 6 sub 0x15: the Ultimate's commit (the Pro 3 uses 0x123); acked within ~100 ms.</summary>
    public const ushort UltimateCommitSub = 0x15;

    private void WriteUltimate(byte[] img, int macroProfile, IReadOnlyList<Pro3Macro>? macros)
    {
        _cableImage ??= Client.ReadConfig(UltimateLayout.CableSize);
        var cable = UltimateLayout.CompressCable(img, _cableImage);
        // macros are part of the record here; other profiles keep theirs (from the controller's own image)
        if (macros != null && macroProfile >= 0) UltimateMacros.Write(cable, macroProfile, macros);
        WriteCable(cable);
    }

    private void WriteCable(byte[] cable)
    {
        // as the Ultimate Software V1: plain write (per-chunk CRC in the frame), commit, no record CRC
        Client.WriteConfig(0, cable, cable.Length);
        Client.Send(Frame.Plain(Cmd.Commit, UltimateCommitSub));
        if (Client.Receive(Cmd.Commit, 3500) == null) throw new IOException("kein Ack auf Commit");
        var back = Client.ReadConfig(UltimateLayout.CableSize);
        if (!SameIgnoringSlot(back, cable)) throw new IOException("Zurückgelesene Config weicht vom geschriebenen Image ab");
        _cableImage = back;
    }

    /// <summary>Reads one profile including the macro step data (null = profile not created).</summary>
    public Pro3Profile? ReadProfile(int profile, Pro3Config? cfg = null)
    {
        cfg ??= ReadConfig();
        var p = cfg.GetProfile(profile);
        if (p == null || (p.Macros.Count == 0 && !IsUltimate)) return p;
        if (IsUltimate) return p with { Macros = UltimateMacros.Read(_cableImage ??= Client.ReadConfig(UltimateLayout.CableSize), profile) };
        ushort sub = (ushort)((byte)cfg.Mode << 8 | profile);
        var macros = new List<Pro3Macro>();
        using (Client.PauseReports())
            for (int i = 0; i < Pro3Layout.MacroSlots; i++)
                if (cfg.MacroHeader(profile, i) is { } h)
                {
                    var steps = Pro3Config.DecodeSteps(Client.ReadMacro(sub, i, h.Steps * MacroStep.Size));
                    macros.Add(new Pro3Macro(h.Name, h.Trigger, steps, h.Cycles, h.IntervalMs));
                }
        return p with { Macros = macros };
    }

    /// <summary>
    /// Creates/overwrites one profile on the device (other profiles stay as they are) and verifies it.
    /// Callers save a backup first (<see cref="Backups.Save(Pro3Device)"/>).
    /// </summary>
    public void WriteProfile(int profile, Pro3Profile prof)
    {
        if (prof.Macros.Any(m => m.Steps.Count == 0)) throw new ArgumentException("Makro ohne Schritte");
        var before = ReadConfig();
        var cfg = new Pro3Config(before.ToArray());
        cfg.SetProfile(profile, cfg.WithDeviceMode(profile, prof));
        WriteConfig(cfg, profile, prof.Macros);
    }

    /// <summary>Deletes one profile on the device. Callers save a backup first.</summary>
    public void DeleteProfile(int profile)
    {
        var before = ReadConfig();
        var cfg = new Pro3Config(before.ToArray());
        cfg.ClearProfile(profile);
        WriteConfig(cfg, IsUltimate ? profile : -1, IsUltimate ? [] : null);
    }

    /// <summary>Starts live mode; dispose to return to normal input. Poll with <see cref="PollLive"/>.</summary>
    public IDisposable StartLive() => Client.StartLive();

    public Pro3LiveState? PollLive(int timeoutMs = 100) => Pro3LiveState.Parse(Client.PollLive(timeoutMs));

    public static bool SameIgnoringSlot(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) =>
        a.Length == b.Length &&
        a[..Pro3Layout.SlotOffset].SequenceEqual(b[..Pro3Layout.SlotOffset]) &&
        a[Pro3Layout.Name..].SequenceEqual(b[Pro3Layout.Name..]);
}
