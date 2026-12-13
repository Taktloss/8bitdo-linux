using System.Buffers.Binary;

namespace EightBitDo.Devices.Pro3;

/// <summary>
/// Config record of the Ultimate Bluetooth (via its idle dock, re/PROTOCOL.md): same as the Pro 3 except
/// 20 instead of 22 key slots per profile (no L4/R4 on the top edge). Everything after the key maps sits
/// 0x18 bytes earlier. Converting to the Pro 3 layout lets the Pro 3 code (profiles, tests, GUI) do the work.
/// </summary>
public static class UltimateLayout
{
    public const int Size = 0x914;
    public const int KeySlots = 20;
    public const int MapSize = 4 + 4 * KeySlots;                                   // 0x54
    public const int Macro = Pro3Layout.Map + Pro3Layout.ProfileCount * MapSize;   // 0x1DC

    /// <summary>Ultimate image → Pro 3 image; the two missing keys are unmapped (0) in enabled profiles.</summary>
    public static byte[] Expand(ReadOnlySpan<byte> ult)
    {
        if (ult.Length != Size) throw new ArgumentException($"Ultimate-Konfiguration muss {Size} Byte haben");
        var pro = new byte[Pro3Layout.Size];
        ult[..Pro3Layout.Map].CopyTo(pro);
        for (int p = 0; p < Pro3Layout.ProfileCount; p++)
        {
            var src = ult.Slice(Pro3Layout.Map + p * MapSize, MapSize);
            int dst = Pro3Layout.Map + p * Pro3Layout.MapSize;
            src.CopyTo(pro.AsSpan(dst));
            byte fill = BinaryPrimitives.ReadUInt32LittleEndian(src) == Pro3Layout.EnableFlag ? (byte)0 : (byte)0xFF;
            pro.AsSpan(dst + MapSize, Pro3Layout.MapSize - MapSize).Fill(fill);
        }
        ult[Macro..].CopyTo(pro.AsSpan(Pro3Layout.Macro));
        return pro;
    }

    /// <summary>Pro 3 image → Ultimate image (drops key slots 21 and 22).</summary>
    public static byte[] Compress(ReadOnlySpan<byte> pro)
    {
        if (pro.Length != Pro3Layout.Size) throw new ArgumentException($"Pro-3-Konfiguration muss {Pro3Layout.Size} Byte haben");
        var ult = new byte[Size];
        pro[..Pro3Layout.Map].CopyTo(ult);
        for (int p = 0; p < Pro3Layout.ProfileCount; p++)
            pro.Slice(Pro3Layout.Map + p * Pro3Layout.MapSize, MapSize).CopyTo(ult.AsSpan(Pro3Layout.Map + p * MapSize));
        pro[Pro3Layout.Macro..].CopyTo(ult.AsSpan(Macro));
        return ult;
    }
}
