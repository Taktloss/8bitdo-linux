using System.Buffers.Binary;

namespace EightBitDo.Firmware;

/// <summary>Bootloader commands (update channel 0x05), see re/FIRMWARE.md §4.</summary>
public static class BootCmd
{
    public const ushort Write = 0x0003, Erase = 0x0004, Reset = 0x0007, BootPid = 0x0008,
        Init = 0x00C1, SaveHead4K = 0x00C2, Crc = 0x00C3, SaveCodeBlock = 0x00C4;
    public const ushort InitPro3Sub = 0x8000;

    public static string Name(ushort cmd) => cmd switch
    {
        Write => "write", Erase => "erase", Reset => "reset", BootPid => "boot-pid", Init => "init",
        SaveHead4K => "save-head", Crc => "crc", SaveCodeBlock => "save-code-block", _ => $"0x{cmd:X4}",
    };
}

/// <summary>One bootloader request. <see cref="LenField"/> overrides the length field (reset sends 8 without data).</summary>
public sealed record BootRequest(ushort Cmd, ushort Sub = 0, uint Param = 0, uint Addr = 0, byte[]? Data = null,
                                 ushort? LenField = null, bool WithCrc = true)
{
    public const int MaxData = 0x2E;
    public const int Size = 64;
    public const byte Channel = 0x05;

    /// <summary>The 64 payload bytes after the report ID: 05 | cmd | sub | len | crc | param | addr | data.</summary>
    public byte[] ToPayload()
    {
        var data = Data ?? [];
        if (data.Length > MaxData) throw new ArgumentException($"höchstens {MaxData} Datenbytes pro Paket");
        var p = new byte[Size];
        p[0] = Channel;
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(1), Cmd);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(3), Sub);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(5), LenField ?? (ushort)data.Length);
        if (WithCrc && data.Length > 0) BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(7), Crc16.Compute(data));
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(9), Param);
        BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(13), Addr);
        data.CopyTo(p, 17);
        return p;
    }

    public override string ToString() =>
        $"{BootCmd.Name(Cmd)}{(Sub != 0 ? $"/0x{Sub:X4}" : "")} addr=0x{Addr:X8} param=0x{Param:X} len={LenField ?? (Data?.Length ?? 0)}";
}

/// <summary>Answer of the bootloader: status (0 = ok), echoed command and the answer data.</summary>
public sealed record BootReply(ushort Status, ushort Cmd, byte[] Data)
{
    /// <summary>
    /// Parses one input report without its report-ID byte (<c>r</c> in re/FIRMWARE.md §3.2).
    /// App mode: <c>(r[0] &amp; 5) == 5</c>. Boot mode answers <c>r[0] == 5</c> or with one extra byte, <c>r[1] == 5</c>.
    /// Returns null for anything that is not an update-channel answer.
    /// </summary>
    public static BootReply? Parse(ReadOnlySpan<byte> r, bool bootMode)
    {
        if (r.Length < 0x11) return null;
        int o;
        if (!bootMode) o = (r[0] & 5) == 5 ? 0 : -1;
        else o = r[0] == 5 ? 0 : r.Length > 0x12 && r[1] == 5 ? 1 : -1;
        if (o < 0) return null;
        ushort status = BinaryPrimitives.ReadUInt16LittleEndian(r[(o + 1)..]);
        ushort cmd = BinaryPrimitives.ReadUInt16LittleEndian(r[(o + 3)..]);
        int len = Math.Min(BinaryPrimitives.ReadUInt16LittleEndian(r[(o + 5)..]), Math.Max(0, r.Length - (o + 0x11)));
        return new BootReply(status, cmd, r.Slice(o + 0x11, len).ToArray());
    }
}
