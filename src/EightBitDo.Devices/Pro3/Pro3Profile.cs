namespace EightBitDo.Devices.Pro3;

/// <summary>Start/end pair of a stick or trigger (raw device bytes).</summary>
public readonly record struct AxisRange(byte Start, byte End)
{
    /// <summary>Sticks: 0..128 = 0..100 %.</summary>
    public static AxisRange StickPercent(int start, int end) => new((byte)(start * 128 / 100), (byte)(end * 128 / 100));

    /// <summary>Triggers: 0..255 = 0..100 % (exact match with the Windows UI).</summary>
    public static AxisRange TriggerPercent(int start, int end) => new((byte)(start * 255 / 100), (byte)(end * 255 / 100));

    // display values rounded like the Windows UI (byte 124 -> 49 %, 62 -> 48 %)
    public int StickStartPercent => (int)Math.Round(Start * 100.0 / 128);
    public int StickEndPercent => (int)Math.Round(End * 100.0 / 128);
    public int TriggerStartPercent => (int)Math.Round(Start * 100.0 / 255);
    public int TriggerEndPercent => (int)Math.Round(End * 100.0 / 255);
}

/// <summary>One macro step: duration, buttons, trigger value, sticks (X in low byte, Y in high byte, 0x7F = centre).</summary>
public readonly record struct MacroStep(ushort Milliseconds, ushort Buttons, ushort TriggerValue = 0,
                                        ushort LeftStick = MacroStep.Centre, ushort RightStick = MacroStep.Centre)
{
    public const ushort Centre = 0x7F7F;
    public const int Size = 10;

    public static MacroStep Press(Pro3Button b, ushort ms) => new(ms, (ushort)b);
    public static MacroStep Pause(ushort ms) => new(ms, 0);
}

public sealed record Pro3Macro(string Name, Pro3MacroTrigger Trigger, IReadOnlyList<MacroStep> Steps,
                               uint Cycles = 1, uint IntervalMs = 0)
{
    public const uint Forever = 0xFFFFFFFF;
}

/// <summary>Everything that makes up one Pro 3 profile.</summary>
public sealed record Pro3Profile
{
    public string Name { get; init; } = "Profil";
    public GamepadMode Mode { get; init; } = GamepadMode.XInput;
    /// <summary>key[i] = output mask for physical slot i (22 entries).</summary>
    public uint[] Keys { get; init; } = Pro3Defaults.Keys(GamepadMode.XInput);
    public AxisRange LeftStick { get; init; } = new(17, 128);
    public AxisRange RightStick { get; init; } = new(17, 128);
    public AxisRange? LeftTrigger { get; init; }   // null = default for the mode
    public AxisRange? RightTrigger { get; init; }
    /// <summary>Vibration strength per motor, UI level 0..5 → 0.0..1.0.</summary>
    public float RumbleLeft { get; init; } = 1.0f;
    public float RumbleRight { get; init; } = 1.0f;
    public AxisRange XRumbleLeft { get; init; } = new(1, 100);
    public AxisRange XRumbleRight { get; init; } = new(1, 100);
    public Pro3Special Special { get; init; }
    public IReadOnlyList<Pro3Macro> Macros { get; init; } = [];

    private static readonly float[] RumbleLevels = [0f, 0.2f, 0.4f, 0.6f, 0.8f, 1.0f];

    /// <summary>UI level 0..5 → zoom_out float (same literals as the Windows software).</summary>
    public static float RumbleLevel(int level) => RumbleLevels[Math.Clamp(level, 0, 5)];

    public static int RumbleToLevel(float f) => Math.Clamp((int)MathF.Round(f * 5), 0, 5);
}

public static class Pro3Defaults
{
    /// <summary>Default mapping per mode (identity mapping as the Windows software creates it).</summary>
    public static uint[] Keys(GamepadMode mode)
    {
        Pro3Button[] order = mode switch
        {
            GamepadMode.Mode0 => [Pro3Button.A, Pro3Button.B, Pro3Button.X, Pro3Button.Y],
            GamepadMode.Mode1 => [Pro3Button.A, Pro3Button.B, Pro3Button.X, Pro3Button.Y],
            _ => [Pro3Button.B, Pro3Button.A, Pro3Button.Y, Pro3Button.X],
        };
        var rest = new[]
        {
            Pro3Button.L1, Pro3Button.R1, Pro3Button.L2, Pro3Button.R2, Pro3Button.L3, Pro3Button.R3,
            Pro3Button.Select, Pro3Button.Start, mode == GamepadMode.Mode0 ? Pro3Button.Screenshot : Pro3Button.Menu,
            Pro3Button.Home, Pro3Button.Up, Pro3Button.Down, Pro3Button.Left, Pro3Button.Right,
        };
        var keys = new uint[Pro3Layout.KeySlots];
        int i = 0;
        foreach (var b in order.Concat(rest)) keys[i++] = (uint)b;
        return keys;
    }

    public static AxisRange Trigger(GamepadMode mode) => mode == GamepadMode.Mode0 ? new(77, 255) : new(0, 255);
}

/// <summary>
/// Defaults of the Ultimate Bluetooth (profile 1 as the Ultimate Software V1 creates it, read back over the cable
/// 2026-12-13): like the Pro 3 in X-Input mode, but X/Y keep their codes, the star key is Screenshot, the second
/// back paddle Menu, and the triggers start at 30 %.
/// </summary>
public static class UltimateDefaults
{
    public const GamepadMode Mode = GamepadMode.XInput;

    public static uint[] Keys()
    {
        var k = Pro3Defaults.Keys(GamepadMode.XInput);
        k[(int)Pro3KeySlot.X] = (uint)Pro3Button.X;
        k[(int)Pro3KeySlot.Y] = (uint)Pro3Button.Y;
        k[(int)Pro3KeySlot.Menu] = (uint)Pro3Button.Screenshot;
        k[(int)Pro3KeySlot.P1] = 0;
        k[(int)Pro3KeySlot.P2] = (uint)Pro3Button.Menu;
        k[(int)Pro3KeySlot.P3] = 0;
        k[(int)Pro3KeySlot.P4] = 0;
        return k;
    }

    public static AxisRange Trigger => new(77, 255);
}
