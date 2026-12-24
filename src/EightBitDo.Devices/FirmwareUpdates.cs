using EightBitDo.Devices.Pro3;
using EightBitDo.Firmware;
using EightBitDo.Hid;

namespace EightBitDo.Devices;

/// <summary>Pro 3 pad found on the cable, ready to flash.</summary>
public sealed record Pro3Target(HidrawInfo Pad, double Before, string Backup);

/// <summary>Pro 3 firmware update in app mode (re/FIRMWARE.md §4.1 A), shared by CLI and GUI.</summary>
public static class Pro3Update
{
    /// <summary>Finds the pad on the cable, checks that the receiver is plugged in and backs up the config.</summary>
    public static Pro3Target Prepare(FirmwareFile fw, bool allowWithoutReceiver = false)
    {
        if (fw.Target != FirmwareTarget.Pro3) throw new InvalidOperationException("keine Pro-3-Firmware");
        var all = Pro3Device.Find().ToList();
        if (all.Count == 0) throw new InvalidOperationException("kein Pro 3 gefunden");
        HidrawInfo? pad = null;
        string? backup = null;
        double before = 0;
        bool receiverSeen = false;
        foreach (var cand in all)
        {
            using var dev = Pro3Device.Open(cand);
            var v = dev.ReadVersion();
            if (v == null) continue;
            if (v.PadProductId != FirmwareFile.PidPro3) { receiverSeen = true; continue; }
            if (pad != null) throw new InvalidOperationException("Mehr als ein Pro 3 per Kabel gefunden – bitte nur einen anschließen");
            pad = cand;
            before = v.Firmware;
            backup = Backups.Save(dev);
        }
        if (pad == null)
            throw new InvalidOperationException("Kein Pro 3 per USB-Kabel gefunden – bitte den Controller selbst per Kabel anschließen (nicht nur den Receiver)");
        // Field test 2026-12-05: on 2.02 the pad on the cable resets every ~2.4 s while its receiver/base is not plugged in.
        if (!receiverSeen && !allowWithoutReceiver)
            throw new InvalidOperationException("Pro-3-Receiver/Base nicht gefunden. Bitte zusätzlich zum Kabel anstecken – ohne ihn startet der Pro 3 " +
                "mit Firmware 2.02 alle paar Sekunden neu. (Erzwingen: --ohne-receiver)");
        return new Pro3Target(pad, before, backup!);
    }

    public static bool IsSamePad(HidrawInfo a, HidrawInfo b) =>
        (a.DevicePath, a.VendorId, a.ProductId, a.Name) == (b.DevicePath, b.VendorId, b.ProductId, b.Name);

    public static FlashResult Run(Pro3Target t, FirmwareFile fw, IProgress<FlashProgress>? progress, Action<string>? log = null)
    {
        // the node may belong to another device by now (the user had time to replug before confirming)
        if (!HidrawEnumerator.Enumerate().Any(d => IsSamePad(d, t.Pad)))
            throw new InvalidOperationException("Der Pro 3 ist nicht mehr an derselben Stelle angeschlossen – nichts geschrieben, bitte neu starten");
        using (var dev = Pro3Device.Open(t.Pad))
            if (dev.ReadVersion()?.PadProductId != FirmwareFile.PidPro3)
                throw new InvalidOperationException("Der Pro 3 meldet sich nicht mehr am Kabel – nichts geschrieben");
        using var hid = new HidrawDevice(t.Pad.DevicePath);
        var link = new HidBootLink(hid, bootMode: false, trace: log);
        return new Pro3Flasher(link, fw, p => progress?.Report(p), log).Run();
    }
}

/// <summary>Ultimate BT firmware update in the bootloader 2dc8:3208 (re/FIRMWARE.md U14), shared by CLI and GUI.</summary>
public static class UltimateUpdate
{
    public const ushort BootloaderPid = 0x3208;

    static IEnumerable<HidrawInfo> Bootloaders() =>
        HidrawEnumerator.Enumerate().Where(d => d.VendorId == 0x2DC8 && d.ProductId == BootloaderPid);

    /// <summary>Polls until the bootloader shows up (user holds L1 + R1 + Start while plugging in); null on timeout.</summary>
    public static async Task<HidrawInfo?> WaitForBootloaderAsync(TimeSpan timeout, CancellationToken ct,
                                                                 Func<IEnumerable<HidrawInfo>>? enumerate = null)
    {
        enumerate ??= Bootloaders;
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            if (enumerate().FirstOrDefault() is { } d) return d;
            await Task.Delay(100, ct);
        }
        return null;
    }

    public static void Run(HidrawInfo boot, FirmwareFile fw, IProgress<FlashProgress>? progress, Action<string>? log = null)
    {
        Thread.Sleep(800);   // let the bootloader settle after enumeration
        using var hid = new HidrawDevice(boot.DevicePath);
        Run(new HidRawBootPort(hid), fw, progress, log);
    }

    public static void Run(IRawBootPort port, FirmwareFile fw, IProgress<FlashProgress>? progress, Action<string>? log = null)
    {
        try
        {
            new UltimateBootFlasher(port, fw, pc => progress?.Report(new FlashProgress(pc, pc < 99 ? "Schreiben" : "Abschluss")), log).Run();
        }
        catch (IOException e)
        {
            throw new IOException(e.Message + " – der Bootloader bleibt aktiv, das Update kann einfach erneut gestartet werden.", e);
        }
    }
}

/// <summary>hidraw transport for the 3208 bootloader: [00] + 64 bytes out, 64 bytes in.</summary>
public sealed class HidRawBootPort(HidrawDevice hid) : IRawBootPort
{
    public void Write(ReadOnlySpan<byte> payload64)
    {
        var b = new byte[65]; payload64.CopyTo(b.AsSpan(1)); hid.Write(b);
    }
    public int Read(Span<byte> buffer, int timeoutMs) => hid.Read(buffer, timeoutMs);
}
