namespace EightBitDo.Devices.Pro3;

/// <summary>Byte layout of the Pro 3 config record (2348 bytes, 3 profiles). See re/PROTOCOL.md.</summary>
public static class Pro3Layout
{
    public const int Size = 0x92C;
    public const int ProfileCount = 3;
    public const uint EnableFlag = 0x20200911;

    public const int Flag = 0x000;        // u32[3]
    public const int Crc = 0x00C;         // u32, Windows leaves 0xFFFFFFFF
    public const int ModeOffset = 0x010;  // u16
    public const int SlotOffset = 0x012;  // u16, 6 = no profile active
    public const int Name = 0x014, NameSize = 0x20;            // UTF-16BE, max 16 chars
    public const int Rumble = 0x074, RumbleSize = 0x0C;        // flag, float L, float R
    public const int Joy = 0x098, JoySize = 0x08;              // flag, L.start L.end R.start R.end
    public const int Trigger = 0x0B0, TriggerSize = 0x08;      // flag, LT.start LT.end RT.start RT.end
    public const int Special = 0x0C8, SpecialSize = 0x08;      // flag, u32 bits
    public const int Map = 0x0E0, MapSize = 0x5C;              // flag, u32[22]
    public const int Macro = 0x1F4, MacroSize = 0x188;         // macro_fun (unused by the Windows software on Pro 3)
    public const int RecMacro = 0x68C, RecMacroSize = 0xD8;    // flag, u8 total_cnt, pad[3], record[4] × 0x34
    public const int XRumble = 0x914, XRumbleSize = 0x08;      // flag, L.start L.end R.start R.end (1..100)

    public const int KeySlots = 22;
    public const int MacroSlots = 4;
    public const int MacroRecordSize = 0x34;
    public const int MacroKeyRecordSize = 96;                  // inside macro_fun
    /// <summary>cur_slot after power-on without a profile. Firmware 2.02 reports 9 once the profile button
    /// has cycled past the last profile, so every value outside 0..ProfileCount-1 means "factory default".</summary>
    public const int SlotNone = 6;

    public static bool IsProfileSlot(int slot) => slot >= 0 && slot < ProfileCount;

    /// <summary>"Profil N" or "Werkseinstellung" for a raw cur_slot value.</summary>
    public static string SlotText(int slot) => IsProfileSlot(slot) ? $"Profil {slot + 1}" : "Werkseinstellung";

    public static int At(int field, int size, int profile) => field + size * profile;
}
