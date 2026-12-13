using System.Runtime.InteropServices;

namespace EightBitDo.Hid;

/// <summary>Reads input events from a /dev/input/eventN node (read only, nothing is grabbed).</summary>
public sealed unsafe class EvdevReader : IDisposable
{
    public readonly record struct Event(ushort Type, ushort Code, int Value);

    private const int O_RDONLY = 0, O_NONBLOCK = 0x800, O_CLOEXEC = 0x80000;
    private const short POLLIN = 0x1;
    private const int EventSize = 24;   // struct input_event on 64-bit: timeval(16) + type + code + value
    private int _fd;

    private EvdevReader(int fd) => _fd = fd;

    /// <summary>Opens the node; a freshly enumerated one gets its uaccess permission from udev a moment later.</summary>
    public static EvdevReader Open(string path, TimeSpan wait)
    {
        int fd;
        var end = DateTime.UtcNow + wait;
        while ((fd = open(path, O_RDONLY | O_NONBLOCK | O_CLOEXEC)) < 0 && DateTime.UtcNow < end) Thread.Sleep(100);
        if (fd >= 0) return new EvdevReader(fd);
        int err = Marshal.GetLastWin32Error();
        throw err == 13
            ? new UnauthorizedAccessException($"Kein Lesezugriff auf {path}")
            : new IOException($"{path} lässt sich nicht öffnen (errno {err})");
    }

    /// <summary>Waits up to <paramref name="timeoutMs"/> and returns the events that arrived (may be empty).</summary>
    public IReadOnlyList<Event> Read(int timeoutMs)
    {
        var pfd = new PollFd { fd = _fd, events = POLLIN };
        int r = poll(&pfd, 1, timeoutMs);
        if (r <= 0) return [];
        if ((pfd.revents & ~POLLIN) != 0) throw new IOException("Controller getrennt");
        var buf = stackalloc byte[EventSize * 64];
        nint n = read(_fd, buf, EventSize * 64);
        if (n < 0)
        {
            int err = Marshal.GetLastWin32Error();
            if (err is 11 or 4) return [];
            throw new IOException($"Lesefehler am Controller (errno {err})");
        }
        var list = new List<Event>((int)(n / EventSize));
        for (int o = 0; o + EventSize <= n; o += EventSize)
            list.Add(new Event(*(ushort*)(buf + o + 16), *(ushort*)(buf + o + 18), *(int*)(buf + o + 20)));
        return list;
    }

    public void Dispose()
    {
        if (_fd >= 0) close(_fd);
        _fd = -1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PollFd { public int fd; public short events; public short revents; }

    [DllImport("libc", SetLastError = true)]
    private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport("libc", SetLastError = true)]
    private static extern int close(int fd);
    [DllImport("libc", SetLastError = true)]
    private static extern nint read(int fd, byte* buf, nint count);
    [DllImport("libc", SetLastError = true)]
    private static extern int poll(PollFd* fds, ulong nfds, int timeout);
}
