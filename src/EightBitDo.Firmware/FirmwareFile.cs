using System.Buffers.Binary;

namespace EightBitDo.Firmware;

/// <summary>Which device a firmware file is meant for (server firmware_type).</summary>
public enum FirmwareTarget
{
    /// <summary>Pro 3 controller, firmware_type 86, PID 0x6009.</summary>
    Pro3 = 86,
    /// <summary>Pro 3 adapter / receiver, firmware_type 87, PID 0x600A.</summary>
    Pro3Adapter = 87,
    /// <summary>Ultimate Bluetooth controller, firmware_type 41, header PID 0x6007 (list/info only, no flashing).</summary>
    UltimateBt = 41,
    /// <summary>Ultimate Bluetooth dock, firmware_type 42, header PID 0x6008 (list/info only).</summary>
    UltimateBtDock = 42,
}

/// <summary>One image of a .dat file: 28-byte header (7 × u32 LE: ver, addr, size, pid, 0, 0, 0) + data.</summary>
public sealed record FirmwareImage(uint Version, uint Address, uint Pid, int FileOffset, byte[] Data)
{
    public const int HeaderSize = 0x1C;
    public int Size => Data.Length;
}

/// <summary>
/// 8BitDo firmware .dat file. The images are sent as they are (the device decrypts), so the only
/// integrity we can check locally is the structure: header sizes add up to the file length and the PIDs match.
/// (The server's "md5" is only MD5 of the length string, see re/FIRMWARE.md.)
/// </summary>
public sealed class FirmwareFile
{
    public const ushort PidPro3 = 0x6009, PidPro3Second = 0x600E, PidPro3Adapter = 0x600A;

    public FirmwareTarget Target { get; }
    public IReadOnlyList<FirmwareImage> Images { get; }
    public int Length { get; }

    /// <summary>Pro 3: image 1 (0x600E, goes to 0x40000000).</summary>
    public FirmwareImage? Secondary => Target == FirmwareTarget.Pro3 ? Images[0] : null;

    /// <summary>Pro 3: image 2 (0x6009, main firmware). Adapter: the only image.</summary>
    public FirmwareImage Main => Target == FirmwareTarget.Pro3 ? Images[1] : Images[0];

    /// <summary>Version as the server shows it, e.g. 0xCA → "2.02" (Pro 3 main header and receiver).</summary>
    public string? VersionText => Target is FirmwareTarget.Pro3 or FirmwareTarget.Pro3Adapter ? $"{Main.Version / 100}.{Main.Version % 100:00}" : null;

    private FirmwareFile(FirmwareTarget target, IReadOnlyList<FirmwareImage> images, int length)
    {
        Target = target;
        Images = images;
        Length = length;
    }

    public static FirmwareFile Parse(byte[] file, FirmwareTarget target)
    {
        // the receiver file carries 8 ASCII characters of unknown meaning at 0x10 (1.04: "0319284K")
        var first = ReadImage(file, 0, "Header 1", reservedFrom: target == FirmwareTarget.Pro3Adapter ? 24 : 16);
        switch (target)
        {
            case FirmwareTarget.Pro3:
            {
                if (first.Pid != PidPro3Second)
                    throw new InvalidDataException($"Header 1: PID 0x{first.Pid:X4}, erwartet 0x{PidPro3Second:X4} – keine Pro-3-Firmware");
                var second = ReadImage(file, FirmwareImage.HeaderSize + first.Size, "Header 2");
                if (second.Pid != PidPro3)
                    throw new InvalidDataException($"Header 2: PID 0x{second.Pid:X4}, erwartet 0x{PidPro3:X4} – keine Pro-3-Firmware");
                int expected = 2 * FirmwareImage.HeaderSize + first.Size + second.Size;
                if (expected != file.Length)
                    throw new InvalidDataException($"Dateigröße {file.Length} passt nicht zu den Headern ({expected})");
                if (second.Size % 2 != 0 || first.Size % 2 != 0)
                    throw new InvalidDataException("Image-Größe ungerade – Datei beschädigt?");
                return new FirmwareFile(target, [first, second], file.Length);
            }
            case FirmwareTarget.UltimateBt or FirmwareTarget.UltimateBtDock:
            {
                uint pid = target == FirmwareTarget.UltimateBt ? 0x6007u : 0x6008u;
                if (first.Pid != pid)
                    throw new InvalidDataException($"Header: PID 0x{first.Pid:X4}, erwartet 0x{pid:X4} – falsches Gerät");
                if (FirmwareImage.HeaderSize + first.Size != file.Length || first.Size % 32 != 0)
                    throw new InvalidDataException($"Dateigröße {file.Length} passt nicht zum Header");
                return new FirmwareFile(target, [first], file.Length);
            }
            case FirmwareTarget.Pro3Adapter:
            {
                if (first.Pid != PidPro3Adapter)
                    throw new InvalidDataException($"Header: PID 0x{first.Pid:X4}, erwartet 0x{PidPro3Adapter:X4} – keine Receiver-Firmware");
                int expected = FirmwareImage.HeaderSize + first.Size;
                if (expected != file.Length)
                    throw new InvalidDataException($"Dateigröße {file.Length} passt nicht zum Header ({expected})");
                return new FirmwareFile(target, [first], file.Length);
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(target));
        }
    }

    private static FirmwareImage ReadImage(byte[] file, int offset, string what, int reservedFrom = 16)
    {
        if (offset + FirmwareImage.HeaderSize > file.Length)
            throw new InvalidDataException($"{what} fehlt – Datei zu kurz");
        var h = file.AsSpan(offset, FirmwareImage.HeaderSize);
        uint ver = BinaryPrimitives.ReadUInt32LittleEndian(h);
        uint addr = BinaryPrimitives.ReadUInt32LittleEndian(h[4..]);
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(h[8..]);
        uint pid = BinaryPrimitives.ReadUInt32LittleEndian(h[12..]);
        for (int i = reservedFrom; i < FirmwareImage.HeaderSize; i++)
            if (h[i] != 0) throw new InvalidDataException($"{what}: reservierte Bytes nicht 0");
        int data = offset + FirmwareImage.HeaderSize;
        if (size == 0 || size > 0x400000 || data + (long)size > file.Length)
            throw new InvalidDataException($"{what}: Größe 0x{size:X} unplausibel");
        return new FirmwareImage(ver, addr, pid, data, file.AsSpan(data, (int)size).ToArray());
    }
}
