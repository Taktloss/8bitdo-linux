using System.Buffers.Binary;

namespace EightBitDo.Firmware;

/// <summary>What the receiver's bootloader reports in answer to 0xC1: where the app starts in the image
/// (everything before it is the bootloader and is never sent) and the erase block size.</summary>
public sealed record AdapterGeometry(uint AppStart, uint EraseBlock, uint Unknown1, uint Unknown2)
{
    /// <summary>Null when the values are plausible for this image, otherwise the reason to stop before erasing.</summary>
    public string? Problem(int imageSize)
    {
        if (AppStart == 0 || AppStart % 0x1000 != 0 || AppStart > (uint)imageSize / 2)
            return $"App-Beginn 0x{AppStart:X} unplausibel (Image 0x{imageSize:X})";
        if (EraseBlock is < 0x1000 or > 0x10000 || !System.Numerics.BitOperations.IsPow2(EraseBlock))
            return $"Löschblockgröße 0x{EraseBlock:X} unplausibel";
        return null;
    }
}

/// <summary>
/// Update sequence of the Pro 3 receiver (0x600A) in its bootloader, after re/FIRMWARE.md §4.2. All addresses are
/// relative to the app start reported by the device, so the bootloader itself is never addressed.
/// Derived statically and NOT verified on a device: only run against <see cref="SimulatedPro3Adapter"/> so far.
/// Unlike the original it never retries endlessly and checks the reported geometry before the first erase.
/// </summary>
public sealed class Pro3AdapterFlasher(IBootLink link, FirmwareFile fw, Action<FlashProgress>? progress = null, Action<string>? log = null)
{
    private int _packets;

    public FlashResult Run()
    {
        if (fw.Target != FirmwareTarget.Pro3Adapter) throw new InvalidOperationException("keine Receiver-Firmware");
        if (!link.BootMode) throw new InvalidOperationException("Der Receiver wird nur im Bootloader aktualisiert");
        var started = DateTime.UtcNow;
        var img = fw.Main.Data;

        var who = Send(new BootRequest(BootCmd.BootPid, Param: 2, LenField: 2, WithCrc: false));
        int pid = who is { Data.Length: >= 2 } ? BinaryPrimitives.ReadUInt16LittleEndian(who.Data) : 0;
        if (pid != FirmwareFile.PidPro3Adapter)
            throw new IOException($"Bootloader meldet PID 0x{pid:X4}, erwartet 0x{FirmwareFile.PidPro3Adapter:X4} – nichts geschrieben");
        log?.Invoke($"Bootloader gehört zum Pro-3-Receiver (0x{pid:X4})");

        var geo = ReadGeometry();
        if (geo.Problem(img.Length) is { } why) throw new InvalidDataException($"{why} – nichts geschrieben");
        // the file header names the app start too (1.04: 0x3000); a mismatch means one of our assumptions is wrong
        if (geo.AppStart != fw.Main.Address)
            throw new InvalidDataException($"App-Beginn laut Gerät 0x{geo.AppStart:X}, laut Datei 0x{fw.Main.Address:X} – nichts geschrieben");
        var app = img.AsSpan((int)geo.AppStart).ToArray();
        log?.Invoke($"App ab 0x{geo.AppStart:X}, Löschblock 0x{geo.EraseBlock:X}, zu schreiben {app.Length} Byte");

        int blocks = (int)((app.Length + geo.EraseBlock - 1) / geo.EraseBlock);
        for (int i = 0; i < blocks; i++)
        {
            Report(i * 10 / blocks, $"Löschen {i + 1}/{blocks}");
            Expect(new BootRequest(BootCmd.Erase, Param: geo.EraseBlock, Addr: (uint)i * geo.EraseBlock), "Löschen", strict: true);
        }
        log?.Invoke($"{blocks} Blöcke gelöscht");

        for (int off = 0; off < app.Length; off += BootRequest.MaxData)
        {
            Report(10 + (int)(off * 85L / app.Length), "Schreiben");
            int n = Math.Min(BootRequest.MaxData, app.Length - off);
            // param: the original sends a leftover value here (§7 no. 6), 0 in practice
            Expect(new BootRequest(BootCmd.Write, Addr: (uint)off, Data: app.AsSpan(off, n).ToArray()), $"Schreiben 0x{off:X5}", strict: false);
        }
        log?.Invoke($"{app.Length} Byte geschrieben");

        Report(96, "Kopfblock sichern");
        Expect(new BootRequest(BootCmd.SaveHead4K), "Kopfblock sichern (0xC2)", strict: true);
        log?.Invoke("Kopfblock gesichert");

        Report(98, "Prüfsumme");
        uint sum = Sum32(app);
        var q = new byte[0x14];
        BinaryPrimitives.WriteUInt32LittleEndian(q.AsSpan(4), 0x1000);
        BinaryPrimitives.WriteUInt32LittleEndian(q.AsSpan(12), sum);
        BinaryPrimitives.WriteUInt32LittleEndian(q.AsSpan(16), (uint)app.Length);
        Expect(new BootRequest(BootCmd.Crc, Param: 0x14, Data: q, WithCrc: false), "Prüfsumme (0xC3)", strict: true);
        log?.Invoke($"Prüfsumme 0x{sum:X8} vom Gerät bestätigt");

        Report(100, "Neustart");
        Send(new BootRequest(BootCmd.Reset, Param: 8, LenField: 8, WithCrc: false));
        return new FlashResult(blocks, 0, _packets, DateTime.UtcNow - started);
    }

    private AdapterGeometry ReadGeometry()
    {
        if (Send(new BootRequest(BootCmd.Init)) is not { Status: 0, Data.Length: >= 16 } r)
            throw new IOException("Bootloader nennt seine Aufteilung nicht (0xC1) – nichts geschrieben");
        uint At(int i) => BinaryPrimitives.ReadUInt32LittleEndian(r.Data.AsSpan(i));
        return new AdapterGeometry(At(0), At(12), At(4), At(8));
    }

    /// <summary>Sum of the little-endian u32 words (mod 2^32); trailing bytes are ignored like in the original.</summary>
    public static uint Sum32(ReadOnlySpan<byte> data)
    {
        uint s = 0;
        for (int i = 0; i + 4 <= data.Length; i += 4) s = unchecked(s + BinaryPrimitives.ReadUInt32LittleEndian(data[i..]));
        return s;
    }

    private BootReply? Send(BootRequest r)
    {
        _packets++;
        return link.Exchange(r);
    }

    /// <summary>strict: only status 0 counts; for writes the original also accepts 1 in boot mode (§3.4).</summary>
    private void Expect(BootRequest r, string what, bool strict)
    {
        var a = Send(r);
        if (a == null || a.Status > 1 || (strict && a.Status != 0))
            throw new IOException($"{what} fehlgeschlagen ({r}, {(a == null ? "keine Antwort" : $"Status {a.Status}")}) – abgebrochen");
    }

    private void Report(int pct, string step) => progress?.Invoke(new FlashProgress(pct, step));
}
