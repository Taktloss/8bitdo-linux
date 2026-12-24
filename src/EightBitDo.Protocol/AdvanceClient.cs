using System.Buffers.Binary;
using EightBitDo.Hid;

namespace EightBitDo.Protocol;

/// <summary>
/// Request/response client for the 8BitDo "Advance" protocol (Pro 3 family, reconstructed from
/// 8BitDoAdvance.dll and verified against the Windows software). Not thread-safe.
/// </summary>
public sealed class AdvanceClient : IDisposable
{
    private readonly IReportTransport _io;
    private readonly byte[] _rx = new byte[Frame.ReportSize];

    public AdvanceClient(IReportTransport io)
    {
        _io = io;
        Drain();
    }

    public static AdvanceClient Open(string hidrawPath) => new(new HidrawDevice(hidrawPath));

    public void Dispose() => _io.Dispose();

    // ---------------------------------------------------------------- low level

    public void Send(byte[] frame) => _io.Write(frame);

    /// <summary>Waits for a response with the given cmd; other reports (e.g. gamepad input) are skipped.</summary>
    public Response? Receive(ushort cmd, int timeoutMs = 300) => Receive(cmd, _ => true, timeoutMs);

    private Response? Receive(ushort cmd, Func<Response, bool> accept, int timeoutMs)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        while (true)
        {
            int left = (int)(deadline - Environment.TickCount64);
            if (left <= 0) return null;
            int n = _io.Read(_rx, left);
            if (n == 0) return null;
            var r = Response.TryParse(_rx.AsSpan(0, n));
            if (r is { Kind: 4 } resp && resp.Cmd == cmd && accept(resp)) return resp;
        }
    }

    /// <summary>
    /// Waits for the answer to exactly this block. Devices echo total and offset (verified on the Pro 3 receiver and in the
    /// captures of Pro 3 and Ultimate), so a late answer to an earlier request, or one to another program, is skipped instead
    /// of ending up at the wrong place. A device that leaves both fields 0 does not echo; its answer is taken as it comes.
    /// </summary>
    public Response? ReceiveBlock(ushort cmd, uint total, uint offset, int timeoutMs = 300) =>
        Receive(cmd, r => (r.Total, r.Offset) == (total, offset) || (r.Total, r.Offset) == (0u, 0u), timeoutMs);

    /// <summary>The echo of the macro commands is only confirmed for the first macro block: after this many tries
    /// without a matching answer any answer that comes after emptying the queue counts (writes are read back anyway).</summary>
    private const int StrictTries = 2;

    private Response? TransferBlock(byte[] frame, ushort cmd, uint total, uint offset, int timeoutMs, int retries)
    {
        for (int i = 0; i < retries; i++)
        {
            bool strict = i < StrictTries && i < retries - 1;
            if (!strict) Drain();
            Send(frame);
            if ((strict ? ReceiveBlock(cmd, total, offset, timeoutMs) : Receive(cmd, timeoutMs)) is { } r) return r;
        }
        return null;
    }

    public Response? Transfer(byte[] frame, ushort cmd, int timeoutMs = 300, int retries = 5)
    {
        for (int i = 0; i < retries; i++)
        {
            Send(frame);
            var r = Receive(cmd, timeoutMs);
            if (r != null) return r;
        }
        return null;
    }

    public void Drain()
    {
        while (_io.Read(_rx, 20) > 0) { }
    }

    // ---------------------------------------------------------------- report state

    /// <summary>
    /// Pauses input reports for the duration of a write (Reportstate 0 … 1), like the Windows software.
    /// The resume is sent in Dispose – without it the pad stops sending input until it reconnects.
    /// </summary>
    public IDisposable PauseReports()
    {
        Send(Frame.Plain(Cmd.ReportState, Cmd.ReportsPause));
        Thread.Sleep(30);
        Drain();
        return new Resume(this);
    }

    private sealed class Resume(AdvanceClient c) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            Thread.Sleep(5);
            try
            {
                c.Send(Frame.Plain(Cmd.ReportState, Cmd.ReportsResume));
                Thread.Sleep(30);
                c.Drain();
            }
            catch (IOException) { /* pad gone – it resumes by itself on reconnect */ }
        }
    }

    // ---------------------------------------------------------------- read commands

    public record VersionInfo(double Firmware, ushort PadProductId, byte[] Raw);

    /// <summary>cmd 0x0100: data[0..1]/100 = firmware, data[4..5] = PID of the connected pad.</summary>
    public VersionInfo? ReadVersion()
    {
        var r = Transfer(Frame.Plain(Cmd.Version), Cmd.Version);
        if (r is not { } v || v.Data.Length < 6) return null;
        return new VersionInfo(BinaryPrimitives.ReadUInt16LittleEndian(v.Data) / 100.0,
            BinaryPrimitives.ReadUInt16LittleEndian(v.Data.AsSpan(4)), v.Data);
    }

    /// <summary>cmd 0x0002: reads <paramref name="total"/> bytes of the config record in 45-byte chunks.</summary>
    public byte[] ReadConfig(int total)
    {
        var buf = new byte[total];
        int pos = 0, fails = 0;
        while (pos < total)
        {
            int want = Math.Min(Frame.MaxPayload, total - pos);
            Send(Frame.Request(Cmd.ReadConfig, 0, default, (uint)total, (uint)pos, lengthField: (ushort)want));
            var r = ReceiveBlock(Cmd.ReadConfig, (uint)total, (uint)pos);
            if (r is not { } d || d.Data.Length == 0)
            {
                if (++fails >= 30) throw new IOException($"Config lesen: keine Antwort bei 0x{pos:x}");
                continue;
            }
            fails = 0;
            int n = Math.Min(d.Data.Length, want);
            d.Data.AsSpan(0, n).CopyTo(buf.AsSpan(pos));
            pos += n;
        }
        return buf;
    }

    // ---------------------------------------------------------------- write commands

    /// <summary>Bytes per write chunk; 44 with the length-byte framing (<see cref="LengthPrefixTransport"/>).</summary>
    public int ChunkSize { get; init; } = Frame.MaxPayload;

    /// <summary>cmd 0x0001: writes a range of the config record (call inside <see cref="PauseReports"/>, then <see cref="Commit"/>).</summary>
    public void WriteConfig(int offset, ReadOnlySpan<byte> data, int total)
    {
        int pos = 0;
        while (pos < data.Length)
        {
            var chunk = data.Slice(pos, Math.Min(ChunkSize, data.Length - pos));
            Response? ack = null;
            for (int attempt = 0; attempt < 30 && ack == null; attempt++)
            {
                Send(Frame.Request(Cmd.WriteConfig, 0, chunk, (uint)total, (uint)(offset + pos)));
                ack = ReceiveBlock(Cmd.WriteConfig, (uint)total, (uint)(offset + pos), 500);
            }
            if (ack is not { } a) throw new IOException($"kein Ack für Chunk @0x{offset + pos:x}");
            if (a.Length == 0) throw new IOException($"Gerät hat 0 Byte @0x{offset + pos:x} akzeptiert");
            if (a.Length > chunk.Length) throw new IOException($"unerwartete Bestätigung @0x{offset + pos:x}");
            pos += a.Length;
            Thread.Sleep(10);
        }
    }

    /// <summary>cmd 0x0006 sub 0x123: persists the written data (ack within ~3 s).</summary>
    public void Commit()
    {
        Send(Frame.Plain(Cmd.Commit, Cmd.CommitSub));
        if (Receive(Cmd.Commit, 3500) == null) throw new IOException("kein Ack auf Commit");
    }

    // ---------------------------------------------------------------- macros (own 4 KiB flash blocks)

    public const int MacroBlockSize = 4096;

    /// <summary>cmd 0x0104: erases the 4 KiB block of one macro. sub = (gamepad_mode &lt;&lt; 8) | profile.</summary>
    public void EraseMacro(ushort sub, int macroIndex)
    {
        var f = Frame.Request(Cmd.EraseMacro, sub, default, 0, (uint)(macroIndex * MacroBlockSize),
            lengthField: MacroBlockSize, crcField: 0);
        if (TransferBlock(f, Cmd.EraseMacro, 0, (uint)(macroIndex * MacroBlockSize), 3000, 2) == null) throw new IOException("EraseMacro: kein Ack");
    }

    /// <summary>cmd 0x0103: writes macro step data (zero-padded to 32 bytes) and commits.</summary>
    public void WriteMacro(ushort sub, int macroIndex, ReadOnlySpan<byte> steps)
    {
        var data = new byte[(steps.Length + 31) / 32 * 32];
        steps.CopyTo(data);
        int b = macroIndex * MacroBlockSize, pos = 0;
        while (pos < data.Length)
        {
            var chunk = data.AsSpan(pos, Math.Min(32, data.Length - pos));
            uint total = (uint)((b + data.Length) & 0xFFFF);
            var ack = TransferBlock(Frame.Request(Cmd.WriteMacro, sub, chunk, total, (uint)(b + pos)),
                Cmd.WriteMacro, total, (uint)(b + pos), 1000, 30) ?? throw new IOException($"WriteMacro: kein Ack bei 0x{b + pos:x}");
            pos += ack.Length > 0 ? ack.Length : chunk.Length;
        }
        Commit();
    }

    /// <summary>cmd 0x0102: reads back macro step data.</summary>
    public byte[] ReadMacro(ushort sub, int macroIndex, int length)
    {
        var buf = new byte[length];
        int b = macroIndex * MacroBlockSize, pos = 0, fails = 0;
        while (pos < length)
        {
            if (fails >= StrictTries) Drain();
            int want = Math.Min(32, length - pos);
            Send(Frame.Request(Cmd.ReadMacro, sub, default, (uint)(b + length), (uint)(b + pos), lengthField: (ushort)want));
            var r = fails < StrictTries ? ReceiveBlock(Cmd.ReadMacro, (uint)(b + length), (uint)(b + pos)) : Receive(Cmd.ReadMacro);
            if (r is not { } d || d.Data.Length == 0)
            {
                if (++fails >= 10) throw new IOException($"ReadMacro: keine Antwort bei 0x{pos:x}");
                continue;
            }
            if (fails < StrictTries) fails = 0;     // else: does not echo, stay with the tolerant way
            int n = Math.Min(d.Data.Length, want);
            d.Data.AsSpan(0, n).CopyTo(buf.AsSpan(pos));
            pos += n;
        }
        return buf;
    }

    // ------------------------------------------------------------------ live button state

    /// <summary>Switches the pad into live mode (<c>REPORTSTATE 0xAA01</c>), as the Windows button test does.
    /// Dispose the result to resume normal input reports.</summary>
    public IDisposable StartLive()
    {
        Drain();
        Send(Frame.Plain(Cmd.ReportState, Cmd.ReportsLive));
        return new Resume(this);
    }

    /// <summary>One <c>0x0003/0x123</c> poll; returns the 24 data bytes or null on timeout.</summary>
    public byte[]? PollLive(int timeoutMs = 100)
    {
        Send(Frame.Plain(Cmd.KeyPoll, Cmd.CommitSub));
        return Receive(Cmd.KeyPoll, timeoutMs)?.Data;
    }
}
