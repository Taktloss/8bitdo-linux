using System.Buffers.Binary;
using EightBitDo.Hid;
using EightBitDo.Protocol;

namespace EightBitDo.Devices.Pro3;

/// <summary>High-level access to a Pro 3 via its receiver/cable config interface.</summary>
public sealed class Pro3Device : IDisposable
{
    public HidrawInfo Info { get; }
    public AdvanceClient Client { get; }

    /// <summary>Ultimate Bluetooth via its idle dock (2dc8:3109, controller off): 20 key slots, no macros here.</summary>
    public bool IsUltimate { get; }

    /// <summary>True when the dock was empty and <see cref="ReadConfig"/> returned the last image written by this tool.</summary>
    public bool FromLocalCopy { get; private set; }

    private Pro3Device(HidrawInfo info, AdvanceClient client, bool ultimate)
    {
        Info = info;
        Client = client;
        IsUltimate = ultimate;
    }

    /// <summary>
    /// Config interfaces of a Pro 3 only. Other 8BitDo devices share PIDs (e.g. 0x3109 = idle receiver/dock of
    /// the Ultimate too), so the product name decides – never talk Pro 3 protocol to another controller.
    /// </summary>
    public static IEnumerable<HidrawInfo> Find() =>
        HidrawEnumerator.Find8BitDoConfigInterfaces().Where(i => IsPro3(i) || IsUltimateDock(i));

    public static bool IsPro3(HidrawInfo info) => info.Name.Contains("Pro 3", StringComparison.OrdinalIgnoreCase);

    /// <summary>Idle dock of the Ultimate Bluetooth: only reachable while the controller is off.</summary>
    public static bool IsUltimateDock(HidrawInfo info) =>
        info.ProductId == 0x3109 && info.Name.Contains("Ultimate", StringComparison.OrdinalIgnoreCase);

    public static Pro3Device Open(HidrawInfo info) => IsUltimateDock(info)
        ? new(info, new AdvanceClient(new LengthPrefixTransport(new HidrawDevice(info.DevicePath))) { ChunkSize = LengthPrefixTransport.MaxPayload }, true)
        : new(info, AdvanceClient.Open(info.DevicePath), false);

    /// <summary>Last image written to the Ultimate: the dock forgets it on unplug, the controller keeps it.</summary>
    public static string UltimateCopyPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "8bitdo-linux", "ultimate_last.bin");

    /// <summary>Optional choice for <see cref="OpenFirst"/>: "receiver", "kabel" or a /dev/hidrawN path.</summary>
    public static string? Preferred { get; set; }

    public static bool IsReceiver(HidrawInfo info) => info.Name.Contains("Receiver", StringComparison.OrdinalIgnoreCase);

    public static Pro3Device OpenFirst()
    {
        var all = Find().ToList();
        var pick = Preferred?.ToLowerInvariant() switch
        {
            null => all.FirstOrDefault(),
            "receiver" => all.FirstOrDefault(IsReceiver),
            "kabel" => all.FirstOrDefault(i => !IsReceiver(i)),
            var path => all.FirstOrDefault(i => i.DevicePath == path),
        };
        return Open(pick ?? throw new IOException(Preferred == null
            ? "Kein Pro 3 gefunden (Receiver eingesteckt, Pad an?)"
            : $"Kein Pro 3 für --geraet {Preferred} gefunden"));
    }

    public void Dispose() => Client.Dispose();

    public AdvanceClient.VersionInfo? ReadVersion() => Client.ReadVersion();

    public Pro3Config ReadConfig()
    {
        if (!IsUltimate) return new(Client.ReadConfig(Pro3Layout.Size));
        var cfg = new Pro3Config(UltimateLayout.Expand(Client.ReadConfig(UltimateLayout.Size)));
        FromLocalCopy = false;
        bool empty = Enumerable.Range(0, Pro3Layout.ProfileCount).All(p => !cfg.IsEnabled(p));
        if (empty && File.Exists(UltimateCopyPath) && new FileInfo(UltimateCopyPath).Length == Pro3Layout.Size)
        {
            FromLocalCopy = true;
            return new(File.ReadAllBytes(UltimateCopyPath));
        }
        return cfg;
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
        var img = cfg.ToArray();
        if (IsUltimate)
        {
            WriteUltimate(img, macros);
            return;
        }
        using (Client.PauseReports())
        {
            Client.WriteConfig(0, img, img.Length);
            Client.Commit();
            if (macros != null && macroProfile >= 0)
            {
                ushort sub = (ushort)((byte)cfg.Mode << 8 | macroProfile);
                for (int i = 0; i < macros.Count; i++)
                {
                    Client.EraseMacro(sub, i);
                    Client.WriteMacro(sub, i, Pro3Config.EncodeSteps(macros[i].Steps));
                }
            }
        }
        var back = Client.ReadConfig(Pro3Layout.Size);
        if (!SameIgnoringSlot(back, img))
            throw new IOException("Zurückgelesene Config weicht vom geschriebenen Image ab");
        if (macros != null && macroProfile >= 0)
        {
            ushort sub = (ushort)((byte)cfg.Mode << 8 | macroProfile);
            using (Client.PauseReports())
                for (int i = 0; i < macros.Count; i++)
                {
                    var want = Pro3Config.EncodeSteps(macros[i].Steps);
                    if (!Client.ReadMacro(sub, i, want.Length).AsSpan().SequenceEqual(want))
                        throw new IOException($"Makro {i}: zurückgelesene Schritte weichen ab");
                }
        }
    }

    private void WriteUltimate(byte[] img, IReadOnlyList<Pro3Macro>? macros)
    {
        if (macros is { Count: > 0 }) throw new NotSupportedException("Makros werden beim Ultimate noch nicht unterstützt");
        var ult = UltimateLayout.Compress(img);
        // crc_value: the Windows software sets CRC-16/MODBUS over the whole record (old field included) before
        // every write. The controller seems to take the dock's record only when this value changes.
        BinaryPrimitives.WriteUInt32LittleEndian(ult.AsSpan(Pro3Layout.Crc), Crc16Modbus.Compute(ult));
        img.AsSpan(Pro3Layout.Crc, 4).Clear();
        ult.AsSpan(Pro3Layout.Crc, 4).CopyTo(img.AsSpan(Pro3Layout.Crc));
        // Windows software in idle mode (m_IDLE): Reportstate(1) before, Reportstate(0) after the write
        Client.Transfer(Frame.Plain(Cmd.ReportState, 1), Cmd.ReportState);
        try
        {
            Client.WriteConfig(0, ult, ult.Length);
            // the idle dock never acks the commit (re/PROTOCOL.md)
            try { Client.Commit(); } catch (IOException) { }
        }
        finally { Client.Transfer(Frame.Plain(Cmd.ReportState, 0), Cmd.ReportState); }
        var back = Client.ReadConfig(UltimateLayout.Size);
        if (!SameIgnoringSlot(back, ult)) throw new IOException("Zurückgelesene Config weicht vom geschriebenen Image ab");
        Directory.CreateDirectory(Path.GetDirectoryName(UltimateCopyPath)!);
        File.WriteAllBytes(UltimateCopyPath, img);
        FromLocalCopy = false;
    }

    /// <summary>Reads one profile including the macro step data (null = profile not created).</summary>
    public Pro3Profile? ReadProfile(int profile, Pro3Config? cfg = null)
    {
        cfg ??= ReadConfig();
        var p = cfg.GetProfile(profile);
        if (p == null || p.Macros.Count == 0) return p;
        if (IsUltimate) return p with { Macros = [] };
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
    /// Returns the config image before the change, so callers can keep it as backup.
    /// </summary>
    public byte[] WriteProfile(int profile, Pro3Profile prof)
    {
        if (prof.Macros.Any(m => m.Steps.Count == 0)) throw new ArgumentException("Makro ohne Schritte");
        var before = ReadConfig();
        var cfg = new Pro3Config(before.ToArray());
        cfg.SetProfile(profile, prof);
        WriteConfig(cfg, profile, prof.Macros);
        return before.ToArray();
    }

    /// <summary>Deletes one profile on the device. Returns the previous image (backup).</summary>
    public byte[] DeleteProfile(int profile)
    {
        var before = ReadConfig();
        var cfg = new Pro3Config(before.ToArray());
        cfg.ClearProfile(profile);
        WriteConfig(cfg);
        return before.ToArray();
    }

    /// <summary>Starts live mode; dispose to return to normal input. Poll with <see cref="PollLive"/>.</summary>
    public IDisposable StartLive() => Client.StartLive();

    public Pro3LiveState? PollLive(int timeoutMs = 100) => Pro3LiveState.Parse(Client.PollLive(timeoutMs));

    public static bool SameIgnoringSlot(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) =>
        a.Length == b.Length &&
        a[..Pro3Layout.SlotOffset].SequenceEqual(b[..Pro3Layout.SlotOffset]) &&
        a[Pro3Layout.Name..].SequenceEqual(b[Pro3Layout.Name..]);
}
