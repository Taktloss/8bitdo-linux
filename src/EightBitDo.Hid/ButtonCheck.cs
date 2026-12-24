namespace EightBitDo.Hid;

/// <summary>Remembers which buttons and stick directions have worked since the test started.</summary>
public sealed class ButtonCheck
{
    /// <summary>Output names as in <see cref="GamepadOutputState.Buttons"/>.</summary>
    public static readonly IReadOnlyList<string> Buttons =
        ["Up", "Down", "Left", "Right", "A", "B", "X", "Y", "L1", "R1", "L2", "R2", "Select", "Start", "Home", "L3", "R3"];

    /// <summary>A direction counts once the stick is pushed (almost) all the way.</summary>
    public const double FullTilt = 0.9;

    private readonly HashSet<string> _seen = [];
    private int _left, _right;

    public int Total => Buttons.Count + 2;
    public int Done => _seen.Count + (LeftStickDone ? 1 : 0) + (RightStickDone ? 1 : 0);
    public bool LeftStickDone => _left == 0b1111;
    public bool RightStickDone => _right == 0b1111;
    public bool Seen(string button) => _seen.Contains(button);

    public void Feed(GamepadOutputState s)
    {
        foreach (var b in s.Buttons) if (Buttons.Contains(b)) _seen.Add(b);
        _left |= Directions(s.LeftX, s.LeftY);
        _right |= Directions(s.RightX, s.RightY);
    }

    public void Reset() { _seen.Clear(); _left = _right = 0; }

    private static int Directions(double x, double y) =>
        (x <= -FullTilt ? 1 : 0) | (x >= FullTilt ? 2 : 0) | (y <= -FullTilt ? 4 : 0) | (y >= FullTilt ? 8 : 0);
}
