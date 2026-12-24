using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EightBitDo.Hid;

namespace EightBitDo.Gui.ViewModels;

/// <summary>One key of the drawn pad; position and size in the drawing's own coordinates.</summary>
public partial class PadTestKey(string output, string label, double x, double y, double w, double h, double radius) : ObservableObject
{
    public string Output { get; } = output;
    [ObservableProperty] private string _label = label;
    public double X { get; } = x;
    public double Y { get; } = y;
    public double W { get; } = w;
    public double H { get; } = h;
    public CornerRadius Radius { get; } = new(radius);
    public double Angle { get; init; }
    /// <summary>L/R keys stay labelled chips above the pad: a front photo hardly shows them.</summary>
    public bool Shoulder { get; init; }
    [ObservableProperty] private bool _onPhoto;
    [ObservableProperty] private bool _isPressed;
    [ObservableProperty] private bool _isSeen;
}

/// <summary>Button test for 8BitDo pads that pose as an Xbox 360 controller (SF30 Pro …). Reads input only.</summary>
public partial class PadTestViewModel : ObservableObject
{
    private const double KnobReach = 28;   // how far the drawn stick moves

    private readonly ButtonCheck _check = new();
    private CancellationTokenSource? _cts;
    private bool _active;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPad), nameof(Title), nameof(LetterHint), nameof(HasLetterHint), nameof(Photo), nameof(HasPhoto))]
    private XboxModePad? _pad;

    public bool HasPad => Pad != null;
    public string Title => Pad?.Name ?? "";
    public string Info => "Meldet sich am Kabel als Xbox-360-Controller";
    /// <summary>Optional own photo, only for the model it shows.</summary>
    public Bitmap? Photo => Pad?.Name.Equals("SF30 Pro", StringComparison.OrdinalIgnoreCase) == true ? Skins.Sf30ProPhoto : null;
    public bool HasPhoto => Photo != null;
    public bool HasLetterHint => Pad?.NintendoLetters == true;
    public string LetterHint => HasLetterHint
        ? "A und B sowie X und Y kommen im Spiel vertauscht an: Am Kabel zählt die Position wie beim Xbox-Controller, nicht der aufgedruckte Buchstabe. " +
          "Die Stern-Taste schaltet Turbo ein und wird hier nicht geprüft."
        : "";

    // coordinates: 800x440, the cut-out photo (800x380) sits at y = 60; the drawing uses the same positions
    public IReadOnlyList<PadTestKey> Keys { get; } =
    [
        new("L2", "L2", 96, 0, 160, 28, 9) { Shoulder = true }, new("R2", "R2", 544, 0, 160, 28, 9) { Shoulder = true },
        new("L1", "L", 76, 34, 184, 28, 9) { Shoulder = true }, new("R1", "R", 540, 34, 184, 28, 9) { Shoulder = true },
        new("Up", "↑", 146, 138, 36, 50, 6), new("Down", "↓", 146, 230, 36, 50, 6),
        new("Left", "←", 93, 191, 50, 36, 6), new("Right", "→", 185, 191, 50, 36, 6),
        new("Y", "Y", 603, 116, 68, 68, 34), new("A", "A", 603, 234, 68, 68, 34),
        new("X", "X", 527, 176, 68, 68, 34), new("B", "B", 678, 175, 68, 68, 34),
        new("Select", "Select", 289, 194, 76, 28, 14) { Angle = -42 }, new("Start", "Start", 375, 194, 76, 28, 14) { Angle = -42 },
        new("Home", "⌂", 613, 329, 44, 44, 22),
        new("L3", "", 236, 271, 104, 104, 52), new("R3", "", 460, 271, 104, 104, 52),
    ];

    [ObservableProperty] private double _leftKnobX, _leftKnobY, _rightKnobX, _rightKnobY;
    [ObservableProperty] private bool _leftStickDone, _rightStickDone;
    [ObservableProperty] private string _outputs = "–";
    [ObservableProperty] private string _progress = "";
    [ObservableProperty] private bool _allDone;
    [ObservableProperty] private string? _error;

    public PadTestViewModel() => Show(Idle);

    private static readonly GamepadOutputState Idle = new([], 0, 0, 0, 0, 0, 0);

    partial void OnPadChanged(XboxModePad? value)
    {
        foreach (var k in Keys) k.OnPhoto = HasPhoto && !k.Shoulder;
        foreach (var k in Keys)
            k.Label = (k.Output, HasLetterHint) switch
            {
                ("A", true) => "B", ("B", true) => "A", ("X", true) => "Y", ("Y", true) => "X",
                ("A" or "B" or "X" or "Y", false) => k.Output,
                _ => k.Label,
            };
        Reset();
        Restart();
    }

    /// <summary>The page is visible: only then the pad is read.</summary>
    public void SetActive(bool on)
    {
        if (_active == on) return;
        _active = on;
        Restart();
    }

    /// <summary>Unplugged and back on the same node looks like the same pad: start reading again.</summary>
    public void ResumeAfterError()
    {
        if (_active && Error != null) Restart();
    }

    [RelayCommand]
    private void Reset()
    {
        _check.Reset();
        Show(Idle);
    }

    private void Restart()
    {
        _cts?.Cancel();
        _cts = null;
        Error = null;
        Show(Idle);
        if (!_active || Pad is not { EventPath.Length: > 0 } pad) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        Task.Run(() => Poll(pad, token));
    }

    private void Poll(XboxModePad pad, CancellationToken token)
    {
        void Ui(Action a) => Dispatcher.UIThread.Post(() => { if (!token.IsCancellationRequested) a(); });
        try
        {
            using var dev = OpenWhenReady(pad.EventPath, token);
            string last = "";
            while (!token.IsCancellationRequested)
            {
                var s = dev.Read();
                var key = string.Join(",", s.Buttons) + FormattableString.Invariant($"|{s.LeftX:0.00},{s.LeftY:0.00},{s.RightX:0.00},{s.RightY:0.00}");
                if (key != last) { last = key; Ui(() => { _check.Feed(s); Show(s); }); }
                Thread.Sleep(8);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Ui(() => { Show(Idle); Error = e.Message; }); }
    }

    /// <summary>A freshly plugged pad gets its read permission from udev a moment later.</summary>
    private static GamepadEvdev OpenWhenReady(string path, CancellationToken token)
    {
        for (var end = DateTime.UtcNow.AddSeconds(3); ; Thread.Sleep(100))
        {
            token.ThrowIfCancellationRequested();
            try { return GamepadEvdev.Open(path); }
            catch (UnauthorizedAccessException) when (DateTime.UtcNow < end) { }
        }
    }

    private void Show(GamepadOutputState s)
    {
        foreach (var k in Keys)
        {
            k.IsPressed = s.Buttons.Contains(k.Output);
            k.IsSeen = _check.Seen(k.Output);
        }
        LeftKnobX = s.LeftX * KnobReach; LeftKnobY = s.LeftY * KnobReach;
        RightKnobX = s.RightX * KnobReach; RightKnobY = s.RightY * KnobReach;
        LeftStickDone = _check.LeftStickDone;
        RightStickDone = _check.RightStickDone;
        Outputs = s.Buttons.Count == 0 ? "–" : string.Join(" + ", s.Buttons.Select(b => b switch
            { "Up" => "↑", "Down" => "↓", "Left" => "←", "Right" => "→", _ => b }));
        AllDone = _check.Done == _check.Total;
        Progress = AllDone ? "Alles geprüft – alle Tasten und Sticks funktionieren" : $"{_check.Done} von {_check.Total} geprüft";
    }

    /// <summary>Made-up pad with a few pressed keys, to look at the page without the hardware.</summary>
    public void ShowDemo()
    {
        Pad = new XboxModePad("", "SF30 Pro");
        _check.Feed(new GamepadOutputState(["Up", "Down", "L1", "L2", "Start", "X"], -1, -1, 0, 0, 1, 0));
        _check.Feed(new GamepadOutputState([], 1, 1, 0, 0, 0, 0));
        Show(new GamepadOutputState(["B", "R1"], 0, 0, 0.7, -0.7, 0, 0));
    }
}
