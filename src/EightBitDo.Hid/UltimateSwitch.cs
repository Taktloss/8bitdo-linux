using System.Runtime.InteropServices;

namespace EightBitDo.Hid;

/// <summary>
/// Puts the Ultimate Bluetooth controller (on the cable, XInput 2dc8:3106) into its config mode, where it
/// re-enumerates as 2dc8:6007 with a HID config interface (re/PROTOCOL.md "Ultimate am Kabel").
/// The trigger is a fixed rumble "knock" the 8BitDo Ultimate Software V1 sends; here it goes through the
/// xpad force-feedback interface, so no driver has to be detached. Timing matters: one rumble value per 16 ms.
/// </summary>
public static unsafe class UltimateSwitch
{
    public const ushort XInputPid = 0x3106, ConfigPid = 0x6007;

    private const int O_RDWR = 2, O_CLOEXEC = 0x80000;
    private const ushort EvFf = 0x15, FfRumble = 0x50;
    private const nuint EviocSff = 0x40304580;   // _IOW('E', 0x80, struct ff_effect), 48 bytes on 64-bit

    /// <summary>(strong, weak) rumble values of one knock; the V1 software sends it three times.</summary>
    private static readonly (byte Strong, byte Weak)[] Knock = [(1, 0), (0, 1), (1, 1), (5, 1), (0, 0)];

    /// <summary>Event node of the Ultimate in XInput mode (vendor 2dc8, product 3106), or null.</summary>
    public static string? FindXInput(string sysClass = "/sys/class/input")
    {
        if (!Directory.Exists(sysClass)) return null;
        foreach (var dir in Directory.GetDirectories(sysClass, "event*").OrderBy(d => d.Length).ThenBy(d => d))
        {
            try
            {
                var id = Path.Combine(dir, "device", "id");
                if (File.ReadAllText(Path.Combine(id, "vendor")).Trim() == "2dc8"
                    && File.ReadAllText(Path.Combine(id, "product")).Trim() == "3106")
                    return "/dev/input/" + Path.GetFileName(dir);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return null;
    }

    /// <summary>Sends the knock. The controller drops off the bus about a second later and comes back as 6007.</summary>
    public static void SendKnock(string eventPath)
    {
        // a freshly re-enumerated node gets its uaccess permission from udev a moment later
        int fd = -1;
        for (var end = DateTime.UtcNow.AddSeconds(3); ; Thread.Sleep(100))
        {
            fd = open(eventPath, O_RDWR | O_CLOEXEC);
            if (fd >= 0 || DateTime.UtcNow > end) break;
        }
        if (fd < 0)
        {
            int err = Marshal.GetLastWin32Error();
            throw err == 13
                ? new UnauthorizedAccessException($"Kein Schreibzugriff auf {eventPath}")
                : new IOException($"{eventPath} lässt sich nicht öffnen (errno {err})");
        }
        try
        {
            short id = Upload(fd, -1, 0, 0);
            Play(fd, id, true);
            for (int rep = 0; rep < 3; rep++)
            {
                foreach (var (s, w) in Knock)
                {
                    Upload(fd, id, s, w);
                    Thread.Sleep(16);
                }
                Thread.Sleep(rep == 0 ? 330 : 1360);
            }
            try { Play(fd, id, false); } catch (IOException) { /* already re-enumerating */ }
        }
        finally { close(fd); }
    }

    /// <summary>Waits until a predicate (e.g. "6007 config interface present") holds.</summary>
    public static bool WaitFor(Func<bool> condition, TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            if (condition()) return true;
            Thread.Sleep(200);
        }
        return condition();
    }

    private static short Upload(int fd, short id, byte strong, byte weak)
    {
        // struct ff_effect: u16 type, s16 id, u16 direction, ff_trigger{u16,u16}, ff_replay{u16 length,u16 delay},
        // (pad to 8) union { ff_rumble_effect { u16 strong, u16 weak } … } – 48 bytes on x86_64/aarch64
        var e = stackalloc byte[48];
        new Span<byte>(e, 48).Clear();
        *(ushort*)e = FfRumble;
        *(short*)(e + 2) = id;
        *(ushort*)(e + 16) = (ushort)(strong << 8);   // xpad sends value >> 8, the knock needs the raw small values
        *(ushort*)(e + 18) = (ushort)(weak << 8);
        if (ioctl(fd, EviocSff, e) < 0) throw new IOException($"Rütteln setzen fehlgeschlagen (errno {Marshal.GetLastWin32Error()})");
        return *(short*)(e + 2);
    }

    private static void Play(int fd, short id, bool on)
    {
        // struct input_event: timeval (16), u16 type, u16 code, s32 value
        var ev = stackalloc byte[24];
        new Span<byte>(ev, 24).Clear();
        *(ushort*)(ev + 16) = EvFf;
        *(ushort*)(ev + 18) = (ushort)id;
        *(int*)(ev + 20) = on ? 1 : 0;
        if (write(fd, ev, 24) != 24) throw new IOException($"Rütteln starten fehlgeschlagen (errno {Marshal.GetLastWin32Error()})");
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("libc", SetLastError = true)]
    private static extern int close(int fd);

    [DllImport("libc", SetLastError = true)]
    private static extern int ioctl(int fd, nuint request, void* arg);

    [DllImport("libc", SetLastError = true)]
    private static extern nint write(int fd, void* buf, nint count);
}
