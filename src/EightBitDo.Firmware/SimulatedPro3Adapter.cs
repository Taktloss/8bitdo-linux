using System.Buffers.Binary;

namespace EightBitDo.Firmware;

/// <summary>
/// A simulated Pro 3 receiver bootloader for dry runs and tests. It models what re/FIRMWARE.md §4.2 says and nothing
/// more: agreement with it shows that our sequence is consistent, not that a real receiver accepts it.
/// The default app start is the address in the 1.04 file header, the erase block a guess; a real device reports its own.
/// </summary>
public sealed class SimulatedPro3Adapter(uint appStart = SimulatedPro3Adapter.AssumedAppStart,
    uint eraseBlock = SimulatedPro3Adapter.AssumedEraseBlock, ushort bootPid = FirmwareFile.PidPro3Adapter) : IBootLink
{
    public const uint AssumedAppStart = 0x3000, AssumedEraseBlock = 0x1000;
    /// <summary>Flash size (assumed); relative addresses beyond it are refused.</summary>
    public const uint FlashSize = 0x80000;

    private readonly byte?[] _app = new byte?[FlashSize]; // relative to the app start, null = erased
    private bool _initialized, _headSaved;

    public bool BootMode => true;
    public List<BootRequest> Requests { get; } = [];
    public bool Reset { get; private set; }
    /// <summary>Test hook: answer this command with the given status.</summary>
    public (ushort Cmd, ushort Status)? Fail { get; init; }

    public bool PauseReports() => throw new InvalidOperationException("Report-Pause gibt es nur im App-Modus");

    public byte[] ReadBack(int len) => _app.Take(len).Select(b => b ?? 0xFF).ToArray();

    public BootReply? Exchange(BootRequest r)
    {
        if (Reset) throw new InvalidOperationException("Kommando nach dem Reset");
        Requests.Add(r);
        var payload = r.ToPayload();
        if (Fail is { } f && f.Cmd == r.Cmd) return new BootReply(f.Status, r.Cmd, []);
        switch (r.Cmd)
        {
            case BootCmd.BootPid:
                return new BootReply(0, r.Cmd, [(byte)bootPid, (byte)(bootPid >> 8)]);
            case BootCmd.Init:
                if (r.Sub != 0) throw new InvalidOperationException("Receiver: Init nur mit sub 0");
                _initialized = true;
                var g = new byte[16];
                BinaryPrimitives.WriteUInt32LittleEndian(g, appStart);
                BinaryPrimitives.WriteUInt32LittleEndian(g.AsSpan(12), eraseBlock);
                return new BootReply(0, r.Cmd, g);
            case BootCmd.Erase:
                CheckRange(r.Addr, r.Param);
                if (r.Param != eraseBlock || r.Addr % eraseBlock != 0) throw new InvalidOperationException("Löschen nicht an Blockgrenze");
                Array.Clear(_app, (int)r.Addr, (int)r.Param);
                return Ok(r.Cmd);
            case BootCmd.Write:
                var d = r.Data ?? throw new InvalidOperationException("write ohne Daten");
                if (BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(7)) != Crc16.Compute(d))
                    throw new InvalidOperationException("Paket-CRC falsch");
                CheckRange(r.Addr, (uint)d.Length);
                if (_headSaved) throw new InvalidOperationException("Schreiben nach dem Sichern des Kopfblocks");
                for (int i = 0; i < d.Length; i++)
                {
                    if (_app[r.Addr + i] != null) throw new InvalidOperationException($"Adresse 0x{r.Addr + i:X} nicht gelöscht");
                    _app[r.Addr + i] = d[i];
                }
                return Ok(r.Cmd);
            case BootCmd.SaveHead4K:
                _headSaved = true;
                return Ok(r.Cmd);
            case BootCmd.Crc:
                if (!_headSaved) throw new InvalidOperationException("Prüfsumme vor dem Sichern des Kopfblocks");
                if (payload[7] != 0 || payload[8] != 0) throw new InvalidOperationException("0xC3 wird beim Receiver ohne Paket-CRC gesendet");
                uint sum = BinaryPrimitives.ReadUInt32LittleEndian(r.Data.AsSpan(12)), n = BinaryPrimitives.ReadUInt32LittleEndian(r.Data.AsSpan(16));
                CheckRange(0, n);
                return new BootReply((ushort)(Pro3AdapterFlasher.Sum32(ReadBack((int)n)) == sum ? 0 : 1), r.Cmd, [0, 0]);
            case BootCmd.Reset:
                Reset = true;
                return Ok(r.Cmd);
            default:
                throw new InvalidOperationException($"unerwartetes Kommando {r}");
        }
    }

    private void CheckRange(uint addr, uint len)
    {
        if (!_initialized) throw new InvalidOperationException("Zugriff vor der Init-Abfrage");
        if ((ulong)addr + len > FlashSize - appStart) throw new InvalidOperationException($"Adresse 0x{addr:X}+0x{len:X} außerhalb des App-Bereichs");
    }

    private static BootReply Ok(ushort cmd) => new(0, cmd, []);
}
