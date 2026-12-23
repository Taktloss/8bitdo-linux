using EightBitDo.Devices.Pro3;
using EightBitDo.Firmware;
using EightBitDo.Hid;

namespace EightBitDo.Devices;

/// <summary>A device seen on USB and its firmware version (null = not readable in this state).</summary>
public sealed record InstalledDevice(FirmwareTarget Target, string? Version, string Note);

/// <summary>Reads the firmware versions of the connected 8BitDo devices (read-only queries).</summary>
public static class InstalledFirmware
{
    const ushort Vendor = 0x2DC8, PidIdle = 0x3109, PidUltimateXinput = 0x3106;

    /// <summary>Last version read from the Ultimate in config mode (as a gamepad it cannot be asked).</summary>
    static string? LastUltimate;

    /// <summary>After an update the remembered Ultimate version is out of date.</summary>
    public static void ForgetUltimate() => LastUltimate = null;

    public static IReadOnlyList<InstalledDevice> Read()
    {
        var list = new List<InstalledDevice>();
        foreach (var info in Pro3Device.Find())
        {
            try
            {
                using var dev = Pro3Device.Open(info);
                if (dev.IsUltimate)
                {
                    if (dev.UltimateFirmware is { } uv) LastUltimate = uv;
                    list.Add(new InstalledDevice(FirmwareTarget.UltimateBt, dev.UltimateFirmware, "per Kabel, Einstellungsmodus"));
                    continue;
                }
                if (dev.ReadVersion() is not { } v) continue;
                var target = v.PadProductId == FirmwareFile.PidPro3Adapter ? FirmwareTarget.Pro3Adapter : FirmwareTarget.Pro3;
                if (list.All(d => d.Target != target))
                    list.Add(new InstalledDevice(target, $"{v.Firmware:0.00}".Replace(',', '.'),
                        target == FirmwareTarget.Pro3 ? (Pro3Device.IsReceiver(info) ? "über den Receiver" : "per Kabel") : "Receiver"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException) { }
        }
        var all = HidrawEnumerator.Enumerate().Where(d => d.VendorId == Vendor).ToList();
        foreach (var dock in all.Where(d => d.ProductId == PidIdle && d.IsConfigInterface && !Pro3Device.IsPro3(d)
                                            && d.Name.Contains("Ultimate", StringComparison.OrdinalIgnoreCase)))
            list.Add(new InstalledDevice(FirmwareTarget.UltimateBtDock, TryReadDock(dock.DevicePath), "Dock im Leerlauf"));
        if (UsbHasDevice(Vendor, PidUltimateXinput) && list.All(d => d.Target != FirmwareTarget.UltimateBt))
            list.Add(LastUltimate is { } last
                ? new InstalledDevice(FirmwareTarget.UltimateBt, last, "zuletzt im Einstellungsmodus gelesen")
                : new InstalledDevice(FirmwareTarget.UltimateBt, null,
                    "Version nur im Einstellungsmodus lesbar – „Ultimate einstellen“ klicken"));
        return list;
    }

    /// <summary>Answer to <c>81 05 00 21 01 00 …</c>: report 0x02, version byte at [2] (0x68 → "1.04").</summary>
    public static string? ParseDockVersion(ReadOnlySpan<byte> reply) =>
        reply.Length >= 3 && reply[0] == 0x02 && reply[2] > 0 ? FirmwareVersion.FromNumber(reply[2]) : null;

    static string? TryReadDock(string path)
    {
        try
        {
            using var hid = new HidrawDevice(path);
            var req = new byte[64];
            req[0] = 0x81; req[1] = 0x05; req[3] = 0x21; req[4] = 0x01;
            var buf = new byte[64];
            for (int attempt = 0; attempt < 3; attempt++)
            {
                hid.Write(req);
                var end = Environment.TickCount64 + 300;
                while (Environment.TickCount64 < end)
                {
                    int n = hid.Read(buf, (int)Math.Max(1, end - Environment.TickCount64));
                    if (n == 0) break;
                    if (ParseDockVersion(buf.AsSpan(0, n)) is { } v) return v;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    static bool UsbHasDevice(ushort vid, ushort pid)
    {
        foreach (var d in Directory.EnumerateDirectories("/sys/bus/usb/devices"))
        {
            try
            {
                if (File.ReadAllText(Path.Combine(d, "idVendor")).Trim() == $"{vid:x4}" &&
                    File.ReadAllText(Path.Combine(d, "idProduct")).Trim() == $"{pid:x4}") return true;
            }
            catch (IOException) { }
        }
        return false;
    }
}
