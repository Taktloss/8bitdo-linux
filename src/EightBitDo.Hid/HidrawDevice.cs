using System.Runtime.InteropServices;

namespace EightBitDo.Hid;

/// <summary>Minimal transport for one hidraw node: 64-byte output reports out, input reports in.</summary>
public interface IReportTransport : IDisposable
{
    void Write(ReadOnlySpan<byte> report);

    /// <summary>Reads one input report. Returns the byte count, or 0 on timeout.</summary>
    int Read(Span<byte> buffer, int timeoutMs);
}

/// <summary>Direct access to /dev/hidrawN via libc (open/read/write/poll).</summary>
public sealed class HidrawDevice : IReportTransport
{
    private const int O_RDWR = 0x2;
    private const int O_NONBLOCK = 0x800;
    private const int O_CLOEXEC = 0x80000;
    private const short POLLIN = 0x1;
    private const int EINTR = 4;
    private const int EAGAIN = 11;

    private int _fd;

    public string Path { get; }

    public HidrawDevice(string path)
    {
        Path = path;
        _fd = Native.open(path, O_RDWR | O_NONBLOCK | O_CLOEXEC);
        if (_fd < 0)
            throw new IOException($"{path} lässt sich nicht öffnen (errno {Marshal.GetLastPInvokeError()}). " +
                                  "Fehlt die udev-Regel packaging/udev/70-8bitdo.rules?");
        // every open node gets all answers, so two users (window and CLI) would disturb each other: one at a time
        var deadline = Environment.TickCount64 + LockTimeoutMs;
        while (Native.flock(_fd, LOCK_EX | LOCK_NB) != 0)
        {
            int err = Marshal.GetLastPInvokeError();
            if (err is not (EAGAIN or EINTR)) break;      // no locking here: work without it
            if (Environment.TickCount64 < deadline) { Thread.Sleep(20); continue; }
            Dispose();
            throw new IOException("Der Controller wird gerade von einem anderen Programm benutzt (Oberfläche oder 8bitdo-cli)");
        }
    }

    private const int LOCK_EX = 2, LOCK_NB = 4;
    /// <summary>How long to wait for another user of the node; the window's own polling takes a few milliseconds.</summary>
    private const int LockTimeoutMs = 5000;

    public unsafe void Write(ReadOnlySpan<byte> report)
    {
        EnsureOpen();
        fixed (byte* p = report)
        {
            nint n = Native.write(_fd, p, (nint)report.Length);
            if (n != report.Length)
                throw new IOException($"write auf {Path} fehlgeschlagen (errno {Marshal.GetLastPInvokeError()})");
        }
    }

    public unsafe int Read(Span<byte> buffer, int timeoutMs)
    {
        EnsureOpen();
        var pfd = new Native.PollFd { fd = _fd, events = POLLIN };
        var deadline = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            int remaining = (int)Math.Max(0, deadline - Environment.TickCount64);
            int r = Native.poll(&pfd, 1, remaining);
            if (r < 0)
            {
                if (Marshal.GetLastPInvokeError() == EINTR) continue;
                throw new IOException($"poll auf {Path} fehlgeschlagen");
            }
            if (r == 0) return 0;
            fixed (byte* p = buffer)
            {
                nint n = Native.read(_fd, p, (nint)buffer.Length);
                if (n >= 0) return (int)n;
                int err = Marshal.GetLastPInvokeError();
                if (err is EAGAIN or EINTR) continue;
                throw new IOException($"read auf {Path} fehlgeschlagen (errno {err}) – Gerät getrennt?");
            }
        }
    }

    /// <summary>Discards all pending input reports.</summary>
    public void Drain(int quietMs = 20)
    {
        Span<byte> buf = stackalloc byte[64];
        while (Read(buf, quietMs) > 0) { }
    }

    private void EnsureOpen()
    {
        if (_fd < 0) throw new ObjectDisposedException(nameof(HidrawDevice));
    }

    public void Dispose()
    {
        if (_fd >= 0) Native.close(_fd);
        _fd = -1;
    }

    private static unsafe class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct PollFd
        {
            public int fd;
            public short events;
            public short revents;
        }

        [DllImport("libc", SetLastError = true)]
        public static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

        [DllImport("libc", SetLastError = true)]
        public static extern int flock(int fd, int operation);

        [DllImport("libc", SetLastError = true)]
        public static extern int close(int fd);

        [DllImport("libc", SetLastError = true)]
        public static extern nint read(int fd, byte* buf, nint count);

        [DllImport("libc", SetLastError = true)]
        public static extern nint write(int fd, byte* buf, nint count);

        [DllImport("libc", SetLastError = true)]
        public static extern int poll(PollFd* fds, ulong nfds, int timeout);
    }
}
