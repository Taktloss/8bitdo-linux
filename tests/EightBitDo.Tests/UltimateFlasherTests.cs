using System.Buffers.Binary;
using EightBitDo.Firmware;

namespace EightBitDo.Tests;

/// <summary>Fake 3208 bootloader: acks every command, keeps a flash map.</summary>
sealed class FakeUltimateBoot : IRawBootPort
{
    public readonly Dictionary<uint, byte> Flash = [];
    public readonly List<(ushort Cmd, uint Param, uint Addr, int Len)> Log = [];
    public bool Reset;
    readonly Queue<byte[]> _out = new();

    public void Write(ReadOnlySpan<byte> p)
    {
        Assert.Equal(64, p.Length);
        Assert.Equal(5, p[0]);
        ushort cmd = BinaryPrimitives.ReadUInt16LittleEndian(p[1..]);
        ushort len = BinaryPrimitives.ReadUInt16LittleEndian(p[5..]);
        ushort crc = BinaryPrimitives.ReadUInt16LittleEndian(p[7..]);
        uint param = BinaryPrimitives.ReadUInt32LittleEndian(p[9..]);
        uint addr = BinaryPrimitives.ReadUInt32LittleEndian(p[13..]);
        Log.Add((cmd, param, addr, len));
        var r = new byte[64];
        r[1] = 5; BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4), cmd);
        switch (cmd)
        {
            case 8: BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(0x12), 0x6007); break;
            case 4: for (uint a = addr; a < addr + param; a++) Flash.Remove(a); break;
            case 2 or 3:
                Assert.True(len <= 0x2E);
                Assert.Equal(Crc16.Compute(p.Slice(17, len)), crc);
                for (int i = 0; i < len; i++) Flash[addr + (uint)i] = p[17 + i];
                break;
            case 7: Reset = true; return;
        }
        _out.Enqueue(r);
    }

    public int Read(Span<byte> buffer, int timeoutMs)
    {
        if (_out.Count == 0) return 0;
        var r = _out.Dequeue(); r.CopyTo(buffer); return r.Length;
    }
}

public class UltimateFlasherTests
{
    static FirmwareFile Image(int size = 32 * 47)
    {
        var data = new byte[28 + size];
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0), 0x6F);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), 0x01018000);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), (uint)size);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12), 0x6007);
        new Random(1).NextBytes(data.AsSpan(28));
        return FirmwareFile.Parse(data, FirmwareTarget.UltimateBt);
    }

    [Fact]
    public void Writes_image_then_version_word_then_resets()
    {
        var fw = Image();
        var dev = new FakeUltimateBoot();
        new UltimateBootFlasher(dev, fw).Run();
        for (int i = 0; i < fw.Main.Size; i++) Assert.Equal(fw.Main.Data[i], dev.Flash[0x01018000u + (uint)i]);
        Assert.Equal(0x6F, dev.Flash[0x01017040]);
        Assert.True(dev.Reset);
        var cmds = dev.Log.Select(l => l.Cmd).ToList();
        Assert.Equal([8, 4, 4], cmds.Take(3));
        Assert.Equal([4, 2, 7], cmds.TakeLast(3));
        Assert.All(dev.Log.Where(l => l.Cmd == 3), l => Assert.Equal((uint)fw.Main.Size, l.Param));
    }

    [Fact]
    public void Rejects_pro3_file_target()
    {
        var bytes = new byte[28 + 32];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), 0x6008);
        Assert.Throws<InvalidDataException>(() => FirmwareFile.Parse(bytes, FirmwareTarget.UltimateBt));
    }
}
