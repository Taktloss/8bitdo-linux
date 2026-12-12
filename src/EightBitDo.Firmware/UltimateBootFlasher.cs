using System.Buffers.Binary;

namespace EightBitDo.Firmware;

/// <summary>Raw 64-byte report transport to the bootloader (2dc8:3208), no report ID.</summary>
public interface IRawBootPort
{
    void Write(ReadOnlySpan<byte> payload64);
    /// <summary>Returns the number of bytes read into <paramref name="buffer"/>, 0 on timeout.</summary>
    int Read(Span<byte> buffer, int timeoutMs);
}

/// <summary>
/// Firmware update of the Ultimate Bluetooth controller (boot PID 0x6007) in its bootloader 2dc8:3208,
/// following the "V2" routine of the 2025 8BitDo Firmware Updater (re/FIRMWARE.md U14):
/// erase app → erase version word → write image (46-byte packets, CRC-16/MODBUS) → erase + write version word → reset.
/// The bootloader only starts the app when the version word at 0x01017040 is programmed.
/// </summary>
public sealed class UltimateBootFlasher(IRawBootPort port, FirmwareFile fw, Action<int>? progress = null, Action<string>? log = null)
{
    public const ushort BootPid = 0x6007;
    public const uint AppBase = 0x01018000, VersionWord = 0x01017040;
    public const int Chunk = 0x2E;
    const ushort CmdSetVersion = 2, CmdWrite = 3, CmdErase = 4, CmdReset = 7, CmdBootPid = 8;

    public static byte[] Packet(ushort cmd, uint param, uint addr, ReadOnlySpan<byte> data, ushort? len = null, ushort? crc = null)
    {
        var p = new byte[64];
        p[0] = 0x05;
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(1), cmd);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(5), len ?? (ushort)data.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(7), crc ?? Crc16.Compute(data));   // 0xFFFF without data
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(9), param);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(13), addr);
        data.CopyTo(p.AsSpan(17));
        return p;
    }

    /// <summary>Reply: 00 05 | status u16 | echo u16 | … | data at 0x12.</summary>
    static bool IsAck(ReadOnlySpan<byte> r, ushort cmd) =>
        r.Length >= 0x14 && r[0] == 0 && r[1] == 5
        && BinaryPrimitives.ReadUInt16LittleEndian(r[2..]) == 0 && BinaryPrimitives.ReadUInt16LittleEndian(r[4..]) == cmd;

    readonly byte[] _rx = new byte[64];

    /// <summary>Sends and waits for status 0 + echo; resends after each timeout.</summary>
    bool Exchange(byte[] packet, ushort cmd, int timeoutMs, int sends, string what)
    {
        for (int i = 0; i < sends; i++)
        {
            while (port.Read(_rx, 0) > 0) { }           // drop stale answers
            port.Write(packet);
            var deadline = Environment.TickCount64 + timeoutMs;
            while (Environment.TickCount64 < deadline)
            {
                int n = port.Read(_rx, (int)Math.Max(1, deadline - Environment.TickCount64));
                if (n == 0) break;
                if (IsAck(_rx.AsSpan(0, n), cmd)) return true;
                log?.Invoke($"{what}: Antwort {Convert.ToHexString(_rx, 0, Math.Min(n, 20))}");
                if (n >= 6 && _rx[1] == 5 && BinaryPrimitives.ReadUInt16LittleEndian(_rx.AsSpan(4)) == cmd) break; // error status → resend
            }
            log?.Invoke($"{what}: Versuch {i + 1} ohne Bestätigung");
        }
        return false;
    }

    public ushort? QueryBootPid()
    {
        var p = Packet(CmdBootPid, 2, 0, [], len: 2, crc: 0);   // as captured from the official updater
        for (int i = 0; i < 5; i++)
        {
            while (port.Read(_rx, 0) > 0) { }
            port.Write(p);
            int n = port.Read(_rx, 300);
            if (n >= 0x14 && IsAck(_rx.AsSpan(0, n), CmdBootPid)) return BinaryPrimitives.ReadUInt16LittleEndian(_rx.AsSpan(0x12));
        }
        return null;
    }

    public void Run()
    {
        var img = fw.Main;
        if (fw.Target != FirmwareTarget.UltimateBt || img.Pid != BootPid || img.Address != AppBase || img.Size % 2 != 0)
            throw new InvalidDataException("keine Ultimate-BT-Firmware (PID 0x6007, Adresse 0x01018000)");
        var pid = QueryBootPid() ?? throw new IOException("Bootloader antwortet nicht auf die PID-Abfrage");
        if (pid != BootPid) throw new IOException($"Bootloader ist für PID 0x{pid:X4}, nicht 0x6007 – abgebrochen");
        log?.Invoke($"Bootloader für 0x{pid:X4}, Image {img.Size} Byte ver 0x{img.Version:X}");

        progress?.Invoke(0);
        if (!Exchange(Packet(CmdErase, (uint)img.Size, AppBase, []), CmdErase, 8000, 3, "Löschen"))
            throw new IOException("Löschen nicht bestätigt");
        Exchange(Packet(CmdErase, 0x20, VersionWord, []), CmdErase, 200, 1, "Versionswort löschen");

        for (int off = 0; off < img.Size; off += Chunk)
        {
            int n = Math.Min(Chunk, img.Size - off);
            var pkt = Packet(CmdWrite, (uint)img.Size, AppBase + (uint)off, img.Data.AsSpan(off, n));
            if (!Exchange(pkt, CmdWrite, 300, 10, $"Schreiben @0x{off:X}"))
                throw new IOException($"Schreiben bei Offset 0x{off:X} nicht bestätigt");
            progress?.Invoke(off * 98 / img.Size);
        }

        Exchange(Packet(CmdErase, 0x20, VersionWord, []), CmdErase, 200, 1, "Versionswort löschen");
        var ver = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(ver, img.Version);
        if (!Exchange(Packet(CmdSetVersion, 4, VersionWord, ver), CmdSetVersion, 300, 10, "Version setzen"))
            throw new IOException("Versionswort nicht bestätigt – Gerät bleibt im Bootloader, Update wiederholen");
        progress?.Invoke(99);
        port.Write(Packet(CmdReset, 0, 0, []));
        progress?.Invoke(100);
    }
}
