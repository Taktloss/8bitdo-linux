namespace EightBitDo.Devices.Pro3;

/// <summary>Output button bitmasks of the Pro 3 (R2 and HOME differ from the generic table).</summary>
[Flags]
public enum Pro3Button : uint
{
    None = 0,
    Start = 0x1, L3 = 0x2, R3 = 0x4, Select = 0x8, X = 0x10, Y = 0x20,
    Right = 0x40, Left = 0x80, Down = 0x100, Up = 0x200,
    L1 = 0x400, R1 = 0x800, B = 0x1000, A = 0x2000, L2 = 0x4000, R2 = 0x8000,
    Menu = 0x10000, Home = 0x20000, Screenshot = 0x400000,
}

/// <summary>Physical key slots of the mapping table (index into map_key[22]).</summary>
public enum Pro3KeySlot
{
    // physical buttons (Pro 3 has the Nintendo layout: A right, B bottom). In X-Input mode the
    // default output of A is Xbox-B (east), of B Xbox-A (south) – see Pro3Defaults.Keys.
    A, B, X, Y, L1, R1, L2, R2, L3, R3, Select, Start, Menu, Home, Up, Down, Left, Right,
    /// <summary>PR, right back paddle (the Windows software calls it R4).</summary>
    P1,
    /// <summary>PL, left back paddle (the Windows software calls it L4).</summary>
    P2,
    /// <summary>L4, small button on the top edge left of L1.</summary>
    P3,
    /// <summary>R4, small button on the top edge right of R1.</summary>
    P4,
}

/// <summary>Back-button masks used as macro trigger (KeyMap).</summary>
public enum Pro3MacroTrigger : uint
{
    P1 = 0x2000000,   // PR right back paddle
    P2 = 0x4000000,   // PL left back paddle
    P3 = 0x200000,    // L4 top edge
    P4 = 0x40000000,  // R4 top edge
}

/// <summary>special_feature bits.</summary>
[Flags]
public enum Pro3Special : uint
{
    None = 0,
    InvertLeftX = 0x1, InvertLeftY = 0x2, InvertRightX = 0x4, InvertRightY = 0x8,
    SwapSticks = 0x10,
    SwapTriggers = 0x80,
    SwapLeftStickDpad = 0x100,
    TriggerAndroid = 0x200,
    RightStickAsTriggers = 0x400,
    MotionEnhance = 0x800,
    Deadzone = 0x1000,
    FourWay = 0x2000,
    Sleep = 0x4000,
    Vibration = 0x8000,
    SocdUpward = 0x10000, SocdFront = 0x20000, SocdAfter = 0x40000,
}

/// <summary>gamepad_mode / platform.</summary>
public enum GamepadMode : byte
{
    Mode0 = 0,
    Mode1 = 1,
    XInput = 3,
}

/// <summary>Parts of a profile that can be exported/imported separately.</summary>
[Flags]
public enum Pro3Parts
{
    None = 0,
    Name = 1,
    Mapping = 2,
    Sticks = 4,
    Triggers = 8,
    Vibration = 16,
    Special = 32,
    Macros = 64,
    All = Name | Mapping | Sticks | Triggers | Vibration | Special | Macros,
}
