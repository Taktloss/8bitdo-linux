namespace EightBitDo.Hid;

/// <summary>
/// An 8BitDo pad on the cable that poses as a Microsoft Xbox 360 controller (045e:028e), e.g. the SF30 Pro started
/// with START+X. It has no config interface; only the USB manufacturer string tells who made it.
/// </summary>
/// <param name="Name">Model without the brand, e.g. "SF30 Pro".</param>
/// <param name="Version">USB device version as the pad reports it, e.g. "1.14" (matches its firmware).</param>
public sealed record XboxModePad(string EventPath, string Name, string? Version)
{
    private const string Brand = "8bitdo";

    /// <summary>SNES-style pads print A/B and X/Y the other way round than Xbox pads.</summary>
    public bool NintendoLetters => Name.Contains("SF30", StringComparison.OrdinalIgnoreCase)
                                   || Name.Contains("SN30", StringComparison.OrdinalIgnoreCase);

    public static XboxModePad? Find(string sysClass = "/sys/class/input")
    {
        if (!Directory.Exists(sysClass)) return null;
        foreach (var dir in Directory.GetDirectories(sysClass, "event*").OrderBy(d => d.Length).ThenBy(d => d))
        {
            try
            {
                // real path …/<usb device>/<interface>/input/inputN/eventN: walk up instead of following "device" links
                var ev = new DirectoryInfo(Directory.ResolveLinkTarget(dir, true)?.FullName ?? dir);
                if (ev.Parent is not { } input || Read(input, "id/vendor") != "045e" || Read(input, "id/product") != "028e") continue;
                var usb = input.Parent;
                while (usb != null && !File.Exists(Path.Combine(usb.FullName, "idVendor"))) usb = usb.Parent;
                if (usb == null) continue;
                var maker = Read(usb, "manufacturer") ?? "";
                if (!maker.StartsWith(Brand, StringComparison.OrdinalIgnoreCase)) continue;
                var name = maker[Brand.Length..].Trim();
                if (name == "") name = Read(usb, "product") is { Length: > 0 } p ? p : "Controller";
                return new XboxModePad("/dev/input/" + ev.Name, name, FormatVersion(Read(usb, "bcdDevice")));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return null;
    }

    private static string? Read(DirectoryInfo dir, string file)
    {
        var path = Path.Combine(dir.FullName, file);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
    }

    /// <summary>bcdDevice "0114" → "1.14"</summary>
    private static string? FormatVersion(string? bcd) =>
        bcd is { Length: 4 } && int.TryParse(bcd[..2], out var major) ? $"{major}.{bcd[2..]}" : null;
}
