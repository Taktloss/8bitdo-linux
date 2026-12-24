using System.Runtime.InteropServices;

namespace EightBitDo.Hid;

/// <summary>What the system (and every game) receives from the pad right now: the output after the mapping.</summary>
public readonly record struct GamepadOutputState(
    IReadOnlyList<string> Buttons,
    double LeftX, double LeftY, double RightX, double RightY,
    double LeftTrigger, double RightTrigger);

/// <summary>
/// Reads the pad's normal gamepad input device (/dev/input/eventN, xpad driver) by polling its state with
/// EVIOCGKEY / EVIOCGABS. Read-only and non-exclusive, so games and Steam keep working.
/// Button names follow the controller's own output naming (A, B, X, Y, L1 … Up), which in XInput mode
/// is the Xbox naming.
/// </summary>
public sealed unsafe class GamepadEvdev : IDisposable
{
    private const int O_RDONLY = 0, O_NONBLOCK = 0x800, O_CLOEXEC = 0x80000;
    private const int AbsX = 0, AbsY = 1, AbsZ = 2, AbsRx = 3, AbsRy = 4, AbsRz = 5, AbsHatX = 16, AbsHatY = 17;

    private static readonly (int Code, string Name)[] Keys =
    [
        (0x130, "A"), (0x131, "B"), (0x133, "X"), (0x134, "Y"), (0x136, "L1"), (0x137, "R1"),
        (0x13a, "Select"), (0x13b, "Start"), (0x13c, "Home"), (0x13d, "L3"), (0x13e, "R3"),
    ];

    private readonly int _fd;
    private readonly (int Min, int Max)[] _range = new (int, int)[18];

    public string Path { get; }

    private GamepadEvdev(string path, int fd)
    {
        Path = path;
        _fd = fd;
        foreach (var a in new[] { AbsX, AbsY, AbsZ, AbsRx, AbsRy, AbsRz, AbsHatX, AbsHatY })
            _range[a] = ReadAbs(a) is { } i ? (i.Minimum, i.Maximum) : (0, 0);
    }

    /// <summary>Finds the event node of an 8BitDo gamepad (vendor 2dc8 with gamepad buttons).</summary>
    /// <param name="skipUltimate">Look for a Pro 3: an Ultimate plugged in next to it must not answer for it.</param>
    public static string? Find(string sysClass = "/sys/class/input", bool skipUltimate = false)
    {
        if (!Directory.Exists(sysClass)) return null;
        foreach (var dir in Directory.GetDirectories(sysClass, "event*").OrderBy(d => d.Length).ThenBy(d => d))
        {
            try
            {
                var dev = System.IO.Path.Combine(dir, "device");
                if (File.ReadAllText(System.IO.Path.Combine(dev, "id", "vendor")).Trim() != "2dc8") continue;
                if (skipUltimate && Convert.ToUInt16(File.ReadAllText(System.IO.Path.Combine(dev, "id", "product")).Trim(), 16)
                        is UltimateSwitch.XInputPid or UltimateSwitch.ConfigPid) continue;
                // key capability bitmap: words separated by spaces, highest word first; BTN_SOUTH is bit 0x130
                var words = File.ReadAllText(System.IO.Path.Combine(dev, "capabilities", "key")).Trim().Split(' ');
                int bit = 0x130, wordIdx = words.Length - 1 - bit / 64;
                if (wordIdx < 0 || (Convert.ToUInt64(words[wordIdx], 16) >> (bit % 64) & 1) == 0) continue;
                return "/dev/input/" + System.IO.Path.GetFileName(dir);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (FormatException) { }
        }
        return null;
    }

    public static GamepadEvdev Open(string path)
    {
        int fd = open(path, O_RDONLY | O_NONBLOCK | O_CLOEXEC);
        if (fd < 0)
        {
            int err = Marshal.GetLastWin32Error();
            if (err == 13) throw new UnauthorizedAccessException($"Kein Lesezugriff auf {path} (Gruppe „input“?)");
            throw new IOException($"{path} lässt sich nicht öffnen (errno {err})");
        }
        return new GamepadEvdev(path, fd);
    }

    public GamepadOutputState Read()
    {
        var bits = stackalloc byte[96];
        if (ioctl(_fd, 0x80604518u /* EVIOCGKEY(96) */, bits) < 0)
            throw new IOException("Gamepad getrennt");
        var pressed = new List<string>();
        foreach (var (code, name) in Keys)
            if ((bits[code / 8] >> (code % 8) & 1) != 0) pressed.Add(name);

        int hx = Value(AbsHatX), hy = Value(AbsHatY);
        if (hy < 0) pressed.Add("Up");
        if (hy > 0) pressed.Add("Down");
        if (hx < 0) pressed.Add("Left");
        if (hx > 0) pressed.Add("Right");

        double l2 = Unit(AbsZ), r2 = Unit(AbsRz);
        if (l2 > 0.25) pressed.Add("L2");
        if (r2 > 0.25) pressed.Add("R2");
        return new GamepadOutputState(pressed, Centered(AbsX), Centered(AbsY), Centered(AbsRx), Centered(AbsRy), l2, r2);
    }

    private int Value(int abs) => ReadAbs(abs)?.Value ?? 0;

    /// <summary>0..1</summary>
    private double Unit(int abs)
    {
        var (min, max) = _range[abs];
        return max <= min ? 0 : Math.Clamp((Value(abs) - min) / (double)(max - min), 0, 1);
    }

    /// <summary>-1..1</summary>
    private double Centered(int abs) => Unit(abs) * 2 - 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct AbsInfo { public int Value, Minimum, Maximum, Fuzz, Flat, Resolution; }

    private AbsInfo? ReadAbs(int abs)
    {
        AbsInfo info;
        return ioctl(_fd, 0x80184540u + (uint)abs /* EVIOCGABS(abs) */, &info) < 0 ? null : info;
    }

    public void Dispose() => close(_fd);

    [DllImport("libc", SetLastError = true)]
    private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("libc", SetLastError = true)]
    private static extern int close(int fd);

    [DllImport("libc", SetLastError = true)]
    private static extern int ioctl(int fd, nuint request, void* arg);
}
