namespace EightBitDo.Devices.Pro3;

/// <summary>
/// Button state of the Ultimate in normal gamepad mode (xpad evdev node), as a macro step can store it.
/// In config mode the Ultimate sends no input at all, so macro recording reads the gamepad instead.
/// What is recorded is what the controller sends, i.e. after the mapping of the active profile.
/// </summary>
public sealed class UltimateGamepad
{
    private const ushort EvSyn = 0, EvKey = 1, EvAbs = 3;
    private uint _keys;
    private int _hatX, _hatY, _lt, _rt;

    /// <summary>Buttons held at the last sync, 16 bit (Home/Menu/Screenshot cannot be in a macro).</summary>
    public ushort Buttons { get; private set; }

    private static Pro3Button Key(ushort code) => code switch
    {
        304 => Pro3Button.A, 305 => Pro3Button.B, 307 => Pro3Button.X, 308 => Pro3Button.Y,
        310 => Pro3Button.L1, 311 => Pro3Button.R1, 312 => Pro3Button.L2, 313 => Pro3Button.R2,
        314 => Pro3Button.Select, 315 => Pro3Button.Start, 317 => Pro3Button.L3, 318 => Pro3Button.R3,
        544 => Pro3Button.Up, 545 => Pro3Button.Down, 546 => Pro3Button.Left, 547 => Pro3Button.Right,
        _ => Pro3Button.None,
    };

    /// <summary>Feeds one input event; returns true at a sync event (then <see cref="Buttons"/> is current).</summary>
    public bool Apply(ushort type, ushort code, int value)
    {
        switch (type)
        {
            case EvKey:
                var bit = (uint)Key(code);
                if (value != 0) _keys |= bit; else _keys &= ~bit;
                return false;
            case EvAbs:
                switch (code)
                {
                    case 2: _lt = value; break;
                    case 5: _rt = value; break;
                    case 16: _hatX = value; break;
                    case 17: _hatY = value; break;
                }
                return false;
            case EvSyn when code == 0:
                uint b = _keys;
                if (_lt >= Pro3LiveState.TriggerThreshold) b |= (uint)Pro3Button.L2;
                if (_rt >= Pro3LiveState.TriggerThreshold) b |= (uint)Pro3Button.R2;
                if (_hatX < 0) b |= (uint)Pro3Button.Left; else if (_hatX > 0) b |= (uint)Pro3Button.Right;
                if (_hatY < 0) b |= (uint)Pro3Button.Up; else if (_hatY > 0) b |= (uint)Pro3Button.Down;
                Buttons = (ushort)b;
                return true;
        }
        return false;
    }
}
