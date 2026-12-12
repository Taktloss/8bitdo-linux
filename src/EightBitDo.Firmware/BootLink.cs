using EightBitDo.Hid;

namespace EightBitDo.Firmware;

/// <summary>Talks to the bootloader: one request, one checked answer.</summary>
public interface IBootLink
{
    /// <summary>True when the device runs its bootloader (PID 0x3208): absolute addresses, 64-byte writes.</summary>
    bool BootMode { get; }

    /// <summary>Sends the request and returns the answer, or null when nothing valid came back.</summary>
    BootReply? Exchange(BootRequest request);

    /// <summary>App mode only: stop the normal input reports (config channel cmd 7) before flashing.</summary>
    bool PauseReports();
}

/// <summary>
/// hidraw implementation (config interface, output report 0x81). App mode writes 63 payload bytes, boot mode 64.
/// Up to 3 tries with 100 ms pause, 3 s per answer – like the original.
/// </summary>
public sealed class HidBootLink(IReportTransport transport, bool bootMode, Action<string>? trace = null,
                                Action<string>? rawTrace = null) : IBootLink
{
    public const byte OutReportId = 0x81;
    public const int Tries = 3;
    public const int TimeoutMs = 3000;

    public bool BootMode { get; } = bootMode;

    public BootReply? Exchange(BootRequest request)
    {
        var payload = request.ToPayload();
        // app mode: numbered output report 0x81 + 63 bytes. Boot mode (0x3208): the bootloader has NO report IDs
        // (descriptor 06 8C FF … 64 in / 64 out) – on Linux a leading 0 is stripped by the kernel, so the device
        // gets exactly the 64 payload bytes (confirmed on the device, see FIRMWARE.md §6a).
        int n = BootMode ? 64 : 63;
        var report = new byte[n + 1];
        report[0] = BootMode ? (byte)0x00 : OutReportId;
        payload.AsSpan(0, n).CopyTo(report.AsSpan(1));
        for (int attempt = 1; attempt <= Tries; attempt++)
        {
            rawTrace?.Invoke("→ " + Convert.ToHexString(report, 0, 28));
            transport.Write(report);
            var reply = ReadMatching(request.Cmd);
            trace?.Invoke($"{request} → {(reply == null ? "keine Antwort" : $"status {reply.Status}")} (Versuch {attempt})");
            // like the original: in boot mode status 1 also counts as success (meaning unknown, see FIRMWARE.md §3.4)
            if (reply != null && (reply.Status == 0 || (BootMode && reply.Status == 1))) return reply;
            if (request.Cmd == BootCmd.Reset) return reply; // device restarts, answer optional
            Thread.Sleep(100);
        }
        return null;
    }

    private BootReply? ReadMatching(ushort cmd)
    {
        var buf = new byte[65];
        var deadline = Environment.TickCount64 + TimeoutMs;
        while (true)
        {
            int left = (int)(deadline - Environment.TickCount64);
            if (left <= 0) return null;
            int got = transport.Read(buf, left);
            if (got <= 1) continue;
            rawTrace?.Invoke("← " + Convert.ToHexString(buf, 0, Math.Min(got, 28)));
            // app mode: hidraw returns the report ID (0x02) first, r[] is everything after it.
            // boot mode: no report IDs – the whole read is r[] (it starts with 00 05 …, the one-byte shift)
            var reply = BootMode ? BootReply.Parse(buf.AsSpan(0, got), true) : BootReply.Parse(buf.AsSpan(1, got - 1), false);
            if (reply != null && reply.Cmd == cmd) return reply;
        }
    }

    public bool PauseReports()
    {
        // config channel: 81 04 07 00 … (63 payload bytes); success: r[0]==4, r[1]==4, r[3]==7
        var report = new byte[64];
        report[0] = OutReportId;
        report[1] = 0x04;
        report[2] = 0x07;
        var buf = new byte[65];
        for (int attempt = 1; attempt <= Tries; attempt++)
        {
            transport.Write(report);
            var deadline = Environment.TickCount64 + TimeoutMs;
            while (Environment.TickCount64 < deadline)
            {
                int got = transport.Read(buf, (int)Math.Max(1, deadline - Environment.TickCount64));
                if (got > 0) rawTrace?.Invoke("← " + Convert.ToHexString(buf, 0, Math.Min(got, 28)));
                if (got > 4 && buf[1] == 4 && buf[2] == 4 && buf[4] == 7)
                {
                    trace?.Invoke("Eingabe-Reports angehalten");
                    return true;
                }
            }
            trace?.Invoke($"keine Antwort auf Report-Pause (Versuch {attempt})");
        }
        return false;
    }
}
