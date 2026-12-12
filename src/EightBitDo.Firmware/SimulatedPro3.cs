using System.Buffers.Binary;

namespace EightBitDo.Firmware;

/// <summary>
/// A simulated Pro 3 bootloader for dry runs and tests: a flash with an app-mode download slot (relative addresses),
/// the boot-mode main area (0x01018000) and the 0x600E area (0x40000000). It enforces erase-before-write,
/// checks every packet CRC and address range, answers CRC queries from its memory and records every request.
/// </summary>
public sealed class SimulatedPro3 : IBootLink
{
    private readonly Dictionary<uint, byte> _flash = new();
    private readonly (uint Start, uint Length)[] _regions;

    public bool BootMode { get; }
    public List<BootRequest> Requests { get; } = [];
    public bool Reset { get; private set; }
    public bool Paused { get; private set; }

    public SimulatedPro3(bool bootMode = false)
    {
        BootMode = bootMode;
        _regions = bootMode
            ? [(Pro3Flasher.BootMainBase, (uint)Pro3Flasher.MaxMainSize), (Pro3Flasher.SecondaryBase, (uint)Pro3Flasher.MaxSecondarySize)]
            : [(0u, (uint)Pro3Flasher.MaxMainSize), (Pro3Flasher.SecondaryBase, (uint)Pro3Flasher.MaxSecondarySize)];
    }

    /// <summary>Pre-load memory (e.g. the currently installed firmware) to exercise the CRC skip.</summary>
    public void Preload(uint addr, ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < data.Length; i++) _flash[addr + (uint)i] = data[i];
    }

    public byte[] ReadBack(uint addr, int len)
    {
        var b = new byte[len];
        for (int i = 0; i < len; i++) b[i] = _flash.TryGetValue(addr + (uint)i, out var v) ? v : (byte)0xFF;
        return b;
    }

    public bool PauseReports()
    {
        if (BootMode) throw new InvalidOperationException("Report-Pause gibt es nur im App-Modus");
        Paused = true;
        return true;
    }

    public BootReply? Exchange(BootRequest r)
    {
        Requests.Add(r);
        var payload = r.ToPayload(); // also validates the size
        if (!BootMode && !Paused) throw new InvalidOperationException("Update-Kommando vor der Report-Pause");
        if (Reset) throw new InvalidOperationException("Kommando nach dem Reset");
        switch (r.Cmd)
        {
            case BootCmd.Erase:
                CheckRange(r.Addr, r.Param);
                for (uint i = 0; i < r.Param; i++) _flash.Remove(r.Addr + i);
                return Ok(r.Cmd);
            case BootCmd.Write:
            {
                var d = r.Data ?? throw new InvalidOperationException("write ohne Daten");
                if (BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(7)) != Crc16.Compute(d))
                    throw new InvalidOperationException("Paket-CRC falsch");
                CheckRange(r.Addr, (uint)d.Length);
                for (int i = 0; i < d.Length; i++)
                {
                    if (_flash.ContainsKey(r.Addr + (uint)i))
                        throw new InvalidOperationException($"Schreiben auf nicht gelöschte Adresse 0x{r.Addr + (uint)i:X8}");
                    _flash[r.Addr + (uint)i] = d[i];
                }
                return Ok(r.Cmd);
            }
            case BootCmd.Crc:
            {
                var d = r.Data!;
                uint addr = BinaryPrimitives.ReadUInt32LittleEndian(d);
                int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(4));
                var mem = ReadBack(addr, len);
                var crc = new byte[2];
                BinaryPrimitives.WriteUInt16LittleEndian(crc, Crc16.Compute(mem));
                return new BootReply(0, r.Cmd, crc);
            }
            case BootCmd.Init:
            case BootCmd.SaveCodeBlock:
                return Ok(r.Cmd);
            case BootCmd.Reset:
                Reset = true;
                return Ok(r.Cmd);
            default:
                throw new InvalidOperationException($"unerwartetes Kommando {r}");
        }
    }

    private void CheckRange(uint addr, uint len)
    {
        foreach (var (s, l) in _regions)
            if (addr >= s && (ulong)addr + len <= (ulong)s + l) return;
        throw new InvalidOperationException($"Adresse 0x{addr:X8}+0x{len:X} außerhalb der bekannten Bereiche");
    }

    private static BootReply Ok(ushort cmd) => new(0, cmd, []);
}
