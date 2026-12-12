using System.Buffers.Binary;
using EightBitDo.Devices;
using EightBitDo.Firmware;
using EightBitDo.Hid;

namespace EightBitDo.Tests;

public class FirmwareUpdateTests
{
    static HidrawInfo Boot => new("/dev/hidraw99", 0x2DC8, 0x3208, "8BitDo Boot", []);

    [Fact]
    public async Task Wait_times_out_cleanly()
    {
        var r = await UltimateUpdate.WaitForBootloaderAsync(TimeSpan.FromMilliseconds(300), default, () => []);
        Assert.Null(r);
    }

    [Fact]
    public async Task Wait_finds_bootloader()
    {
        int calls = 0;
        var r = await UltimateUpdate.WaitForBootloaderAsync(TimeSpan.FromSeconds(5), default,
            () => ++calls >= 3 ? [Boot] : []);
        Assert.Equal("/dev/hidraw99", r!.DevicePath);
    }

    /// <summary>Acks everything except writes.</summary>
    sealed class NoWriteAck : IRawBootPort
    {
        readonly Queue<byte[]> _out = new();
        public void Write(ReadOnlySpan<byte> p)
        {
            ushort cmd = BinaryPrimitives.ReadUInt16LittleEndian(p[1..]);
            var r = new byte[64]; r[1] = 5; BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4), cmd);
            if (cmd == 8) BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(0x12), 0x6007);
            if (cmd == 3) r[2] = 1;   // error status
            if (cmd != 7) _out.Enqueue(r);
        }
        public int Read(Span<byte> b, int t) { if (_out.Count == 0) return 0; _out.Dequeue().CopyTo(b); return 64; }
    }

    [Fact]
    public void Flash_failure_keeps_hint()
    {
        var data = new byte[28 + 32 * 47];
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0), 0x6F);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), 0x01018000);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), 32 * 47);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12), 0x6007);
        var fw = FirmwareFile.Parse(data, FirmwareTarget.UltimateBt);
        var e = Assert.Throws<IOException>(() => UltimateUpdate.Run(new NoWriteAck(), fw, null));
        Assert.Contains("erneut", e.Message);
    }
}
