using System.Buffers.Binary;

namespace EightBitDo.Firmware;

public sealed record FlashProgress(int Percent, string Step);

/// <summary>What a finished (or dry) run did.</summary>
public sealed record FlashResult(int BlocksWritten, int BlocksSkipped, int Packets, TimeSpan Duration);

/// <summary>
/// Flashes a Pro 3 controller exactly like 8BitDoAdvance.dll (re/FIRMWARE.md §4.1):
/// app mode = differential per 4 KiB block of the main image (CRC query, skip unchanged), then the 0x600E image;
/// boot mode = absolute addresses from the file. Every address is checked against the known layout before sending.
/// </summary>
public sealed class Pro3Flasher(IBootLink link, FirmwareFile fw, Action<FlashProgress>? progress = null, Action<string>? log = null)
{
    public const int Block = 0x1000;
    public const uint SecondaryBase = 0x40000000;
    public const uint BootMainBase = 0x01018000;
    /// <summary>Upper bound for the main image (relative download slot); v2.02 uses 0x1F200.</summary>
    public const int MaxMainSize = 0x40000;
    public const int MaxSecondarySize = 0x80000;

    private int _packets;

    public FlashResult Run()
    {
        if (fw.Target != FirmwareTarget.Pro3 || fw.Secondary is not { } sec) throw new InvalidOperationException("keine Pro-3-Firmware");
        var main = fw.Main;
        if (main.Size > MaxMainSize || sec.Size > MaxSecondarySize)
            throw new InvalidDataException("Image größer als erwartet – abgebrochen, bevor etwas gesendet wurde");
        if (link.BootMode && main.Address != BootMainBase)
            throw new InvalidDataException($"Header 2 nennt Adresse 0x{main.Address:X8}, bekannt ist nur 0x{BootMainBase:X8} – abgebrochen");

        var started = DateTime.UtcNow;
        int written = 0, skipped = 0;
        long total = main.Size + sec.Size;

        if (!link.BootMode)
        {
            Report(0, "Eingabe-Reports anhalten");
            if (!link.PauseReports()) throw new IOException("Controller antwortet nicht auf die Report-Pause – nichts geschrieben");

            // main image, differential, relative addresses
            for (int off = 0; off < main.Size; off += Block)
            {
                Report((int)(off * 100L / total), $"Hauptfirmware {off / Block + 1}/{(main.Size + Block - 1) / Block}");
                int len = Math.Min(Block, main.Size - off);
                if (BlockUnchanged(main, off))
                {
                    skipped++;
                    log?.Invoke($"Block 0x{off:X5} unverändert – übersprungen");
                    continue;
                }
                Expect(new BootRequest(BootCmd.Erase, Param: Block, Addr: (uint)off), "Löschen");
                WriteRange(main, off, len, (uint)off, (uint)main.Size);
                written++;
            }

            Expect(new BootRequest(BootCmd.Init, BootCmd.InitPro3Sub), "Init");
            Thread.Sleep(1000);
        }
        else
        {
            Report(0, "Hauptfirmware löschen");
            Expect(new BootRequest(BootCmd.Erase, Param: (uint)main.Size, Addr: BootMainBase), "Löschen");
            for (int off = 0; off < main.Size; off += Block)
            {
                Report((int)(off * 100L / total), $"Hauptfirmware {off / Block + 1}/{(main.Size + Block - 1) / Block}");
                WriteRange(main, off, Math.Min(Block, main.Size - off), BootMainBase + (uint)off, (uint)main.Size);
                written++;
            }
        }

        // secondary image (0x600E): one erase, then 4 KiB blocks
        Report((int)(main.Size * 100L / total), "Zweit-Image löschen");
        Expect(new BootRequest(BootCmd.Erase, Param: (uint)sec.Size, Addr: SecondaryBase), "Löschen Zweit-Image");
        for (int off = 0; off < sec.Size; off += Block)
        {
            Report((int)((main.Size + off) * 100L / total), $"Zweit-Image {off / Block + 1}/{(sec.Size + Block - 1) / Block}");
            WriteRange(sec, off, Math.Min(Block, sec.Size - off), SecondaryBase + (uint)off, (uint)sec.Size);
            written++;
        }

        var head = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(head, (uint)main.Size);
        BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4), main.Version);
        Expect(new BootRequest(BootCmd.SaveCodeBlock, Param: 8, Data: head), "Abschluss (0xC4)");

        Report(100, "Neustart");
        Send(new BootRequest(BootCmd.Reset, Param: 8, LenField: 8, WithCrc: false));
        return new FlashResult(written, skipped, _packets, DateTime.UtcNow - started);
    }

    /// <summary>CRC query 0xC3 {addr, 0x1000, 0x1000}; compares with CRC16 over 0x1000 file bytes (last block padded with 0xCC like the original).</summary>
    private bool BlockUnchanged(FirmwareImage img, int off)
    {
        var q = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(q, (uint)off);
        BinaryPrimitives.WriteUInt32LittleEndian(q.AsSpan(4), Block);
        BinaryPrimitives.WriteUInt32LittleEndian(q.AsSpan(8), Block);
        var reply = Send(new BootRequest(BootCmd.Crc, Param: 12, Data: q));
        if (reply is not { Status: 0, Data.Length: >= 2 }) return false;
        return BinaryPrimitives.ReadUInt16LittleEndian(reply.Data) == FileBlockCrc(img, off);
    }

    public static ushort FileBlockCrc(FirmwareImage img, int off)
    {
        var buf = new byte[Block];
        Array.Fill(buf, (byte)0xCC);
        img.Data.AsSpan(off, Math.Min(Block, img.Size - off)).CopyTo(buf);
        return Crc16.Compute(buf);
    }

    /// <summary>Writes img[off..off+len] in 0x2E chunks to addr.. (chunking restarts every 4 KiB block like the original).</summary>
    private void WriteRange(FirmwareImage img, int off, int len, uint addr, uint param)
    {
        for (int i = 0; i < len; i += BootRequest.MaxData)
        {
            int n = Math.Min(BootRequest.MaxData, len - i);
            Expect(new BootRequest(BootCmd.Write, Param: param, Addr: addr + (uint)i, Data: img.Data.AsSpan(off + i, n).ToArray()),
                   $"Schreiben 0x{addr + (uint)i:X8}");
        }
    }

    private BootReply? Send(BootRequest r)
    {
        _packets++;
        return link.Exchange(r);
    }

    private void Expect(BootRequest r, string what)
    {
        if (Send(r) == null)
            throw new IOException($"{what} fehlgeschlagen ({r}) – Update abgebrochen. Der Controller bleibt evtl. im Update-Zustand; erneut versuchen.");
    }

    private void Report(int pct, string step) => progress?.Invoke(new FlashProgress(Math.Clamp(pct, 0, 100), step));
}
