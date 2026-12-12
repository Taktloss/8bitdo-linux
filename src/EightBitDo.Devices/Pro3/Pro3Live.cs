using System.Buffers.Binary;
using System.Diagnostics;

namespace EightBitDo.Devices.Pro3;

/// <summary>
/// Live button state from <c>0x0003</c> in live mode. Data layout (24 bytes):
/// <c>u32 keys | LX LY RX RY | R2 L2 | IMU …</c>. Keys are the <b>physical</b> buttons (same bits as
/// <see cref="Pro3Button"/> plus the back-button masks of <see cref="Pro3MacroTrigger"/>), i.e. before the
/// mapping – exactly what macro steps store. L2/R2 only report analog values.
/// </summary>
public readonly record struct Pro3LiveState(uint Keys, byte LeftX, byte LeftY, byte RightX, byte RightY, byte LeftTrigger, byte RightTrigger)
{
    /// <summary>Analog trigger value from which L2/R2 count as pressed.</summary>
    public const byte TriggerThreshold = 64;

    public static Pro3LiveState? Parse(byte[]? d)
    {
        if (d == null || d.Length < 10) return null;
        return new Pro3LiveState(BinaryPrimitives.ReadUInt32LittleEndian(d), d[4], d[5], d[6], d[7], d[9], d[8]);
    }

    /// <summary>True if the physical key of this mapping slot is held (L2/R2 from the analog value).
    /// Note: the top-edge L4/R4 (P3/P4) are not reported in live mode.</summary>
    public bool IsPressed(Pro3KeySlot slot)
    {
        uint bit = slot switch
        {
            Pro3KeySlot.P1 => (uint)Pro3MacroTrigger.P1,
            Pro3KeySlot.P2 => (uint)Pro3MacroTrigger.P2,
            Pro3KeySlot.P3 => (uint)Pro3MacroTrigger.P3,
            Pro3KeySlot.P4 => (uint)Pro3MacroTrigger.P4,
            _ => (uint)Enum.Parse<Pro3Button>(slot.ToString()),
        };
        return ((Keys | StepButtons) & bit) != 0;
    }

    /// <summary>Buttons as a macro step can store them (16 bit, L2/R2 derived from the analog value).</summary>
    public ushort StepButtons
    {
        get
        {
            uint b = Keys & 0xFFFF;
            if (LeftTrigger >= TriggerThreshold) b |= (uint)Pro3Button.L2;
            if (RightTrigger >= TriggerThreshold) b |= (uint)Pro3Button.R2;
            return (ushort)b;
        }
    }
}

/// <summary>Turns a stream of live states into macro steps: one step per change of the pressed buttons,
/// lasting until the next change. Leading and trailing idle time is dropped.</summary>
public sealed class MacroRecorder
{
    public const int MaxSteps = 200;
    private readonly List<MacroStep> _steps = [];
    private readonly Stopwatch _clock = new();
    private ushort _current;
    private long _since;
    private bool _started;

    public IReadOnlyList<MacroStep> Steps => _steps;
    public ushort Current => _current;
    public bool Full => _steps.Count >= MaxSteps;
    public TimeSpan Elapsed => _clock.Elapsed;

    /// <summary>Feeds one sample; returns true if a step was completed.</summary>
    public bool Feed(ushort buttons) => Feed(buttons, _clock.IsRunning ? _clock.ElapsedMilliseconds : Start());

    private long Start() { _clock.Start(); return 0; }

    /// <summary>Testable core: <paramref name="nowMs"/> is a monotonic timestamp.</summary>
    public bool Feed(ushort buttons, long nowMs)
    {
        if (!_started)
        {
            if (buttons == 0) return false;          // wait for the first press
            _started = true;
            _current = buttons;
            _since = nowMs;
            return false;
        }
        if (buttons == _current || Full) return false;
        Emit(_current, nowMs - _since);
        _current = buttons;
        _since = nowMs;
        return true;
    }

    /// <summary>Ends the recording: the held buttons become the last step, a trailing pause is dropped.</summary>
    public IReadOnlyList<MacroStep> Finish() => Finish(_clock.ElapsedMilliseconds);

    public IReadOnlyList<MacroStep> Finish(long nowMs)
    {
        if (_started && _current != 0 && !Full) Emit(_current, nowMs - _since);
        _current = 0;
        while (_steps.Count > 0 && _steps[^1].Buttons == 0) _steps.RemoveAt(_steps.Count - 1);
        return _steps;
    }

    private void Emit(ushort buttons, long ms)
    {
        ms = Math.Max(ms, 10);
        while (ms > 0 && !Full)
        {
            var part = (ushort)Math.Min(ms, ushort.MaxValue);
            _steps.Add(new MacroStep(part, buttons));
            ms -= part;
        }
    }
}
