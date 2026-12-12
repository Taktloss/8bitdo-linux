namespace EightBitDo.Hid;

/// <summary>One hidraw node as seen in sysfs.</summary>
public sealed record HidrawInfo(string DevicePath, ushort VendorId, ushort ProductId, string Name, byte[] ReportDescriptor)
{
    /// <summary>The 8BitDo configuration interface declares output report 0x81 (descriptor bytes 85 81).</summary>
    public bool IsConfigInterface => ReportDescriptor.AsSpan().IndexOf(new byte[] { 0x85, 0x81 }) >= 0;

    public override string ToString() => $"{DevicePath} {VendorId:x4}:{ProductId:x4} {Name}";
}

/// <summary>Enumerates hidraw nodes via /sys/class/hidraw (no libudev needed).</summary>
public static class HidrawEnumerator
{
    public const ushort Vendor8BitDo = 0x2DC8;

    public static IEnumerable<HidrawInfo> Enumerate(string sysRoot = "/sys/class/hidraw")
    {
        if (!Directory.Exists(sysRoot)) yield break;
        // entries are symlinks (DT_LNK), so GetDirectories() would skip them
        foreach (var dir in Directory.GetFileSystemEntries(sysRoot, "hidraw*").Order(StringComparer.Ordinal))
        {
            var info = TryRead(dir);
            if (info != null) yield return info;
        }
    }

    /// <summary>All 8BitDo configuration interfaces (receiver or wired pad).</summary>
    public static IEnumerable<HidrawInfo> Find8BitDoConfigInterfaces() =>
        Enumerate().Where(d => d.VendorId == Vendor8BitDo && d.IsConfigInterface);

    /// <summary>sysfs reports a fake size of 4096, so File.ReadAllBytes throws – read until EOF instead.</summary>
    private static byte[] ReadSysfs(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, FileOptions.None);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    private static HidrawInfo? TryRead(string dir)
    {
        try
        {
            var uevent = File.ReadAllLines(System.IO.Path.Combine(dir, "device", "uevent"))
                .Select(l => l.Split('=', 2)).Where(p => p.Length == 2)
                .ToDictionary(p => p[0], p => p[1]);
            if (!uevent.TryGetValue("HID_ID", out var id)) return null;
            var parts = id.Split(':');                          // bus:vvvvvvvv:pppppppp
            if (parts.Length != 3) return null;
            var desc = ReadSysfs(System.IO.Path.Combine(dir, "device", "report_descriptor"));
            return new HidrawInfo("/dev/" + System.IO.Path.GetFileName(dir),
                (ushort)Convert.ToUInt32(parts[1], 16), (ushort)Convert.ToUInt32(parts[2], 16),
                uevent.GetValueOrDefault("HID_NAME", ""), desc);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
