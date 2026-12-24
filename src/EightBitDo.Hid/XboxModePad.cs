namespace EightBitDo.Hid;

/// <summary>
/// An 8BitDo pad on the cable that poses as a Microsoft Xbox 360 controller (045e:028e), e.g. the SF30 Pro started
/// with START+X. It has no config interface; only the USB manufacturer string tells who made it.
/// </summary>
/// <param name="Name">Model without the brand, e.g. "SF30 Pro".</param>
/// <remarks>bcdDevice is no firmware version: it is 0x0114 for every pad in this mode, copied from Microsoft's.</remarks>
public sealed record XboxModePad(string EventPath, string Name)
{
    private const string Brand = "8bitdo";

    /// <summary>SNES-style pads print A/B and X/Y the other way round than Xbox pads.</summary>
    public bool NintendoLetters => Name.Contains("SF30", StringComparison.OrdinalIgnoreCase)
                                   || Name.Contains("SN30", StringComparison.OrdinalIgnoreCase);

    public static XboxModePad? Find(string sysClass = "/sys/class/input") => FindAll(sysClass).FirstOrDefault();

    public static List<XboxModePad> FindAll(string sysClass = "/sys/class/input")
    {
        var found = new List<XboxModePad>();
        if (!Directory.Exists(sysClass)) return found;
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
                found.Add(new XboxModePad("/dev/input/" + ev.Name, name));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return found;
    }

    private static string? Read(DirectoryInfo dir, string file)
    {
        var path = Path.Combine(dir.FullName, file);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
    }
}
