using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EightBitDo.Devices.Pro3;
using EightBitDo.Hid;

namespace EightBitDo.Gui.ViewModels;

/// <summary>Connects macro editors to the device for live recording (set up by <see cref="MainWindowViewModel"/>).</summary>
public static class MacroRecording
{
    /// <summary>Current config interface, or null when no controller is connected.</summary>
    public static Func<HidrawInfo?> Device { get; set; } = () => null;

    /// <summary>Raised with true when a recording starts and false when it ends (blocks other device access).</summary>
    public static event Action<bool>? ActiveChanged;

    public static MacroEditorViewModel? Active { get; private set; }

    /// <summary>A save or read is running (it would replace the macro or wait for the same device).</summary>
    public static Func<bool> DeviceBusy { get; set; } = () => false;

    public static void StopActive() => Active?.StopRecording();

    /// <summary>One user of the config interface at a time (save/read, live test, recording, active-slot polling).</summary>
    public static SemaphoreSlim DeviceGate { get; } = new(1, 1);

    /// <summary>The live button test also uses live mode; only one user at a time.</summary>
    public static bool LiveTestActive { get; set; }

    internal static bool TryBegin(MacroEditorViewModel m)
    {
        if (Active != null) return false;
        Active = m;
        ActiveChanged?.Invoke(true);
        return true;
    }

    internal static void End(MacroEditorViewModel m)
    {
        if (Active != m) return;
        Active = null;
        ActiveChanged?.Invoke(false);
    }
}

/// <summary>One step card of the macro timeline.</summary>
public sealed partial class StepBlock(int index, IReadOnlyList<string> keys, string duration, double bar, bool isPause, string tip) : ObservableObject
{
    public int Index { get; } = index;
    public string Number { get; } = (index + 1).ToString();
    public IReadOnlyList<string> Keys { get; } = keys;
    public string Duration { get; } = duration;
    /// <summary>Width of the small duration bar (px).</summary>
    public double Bar { get; } = bar;
    public bool IsPause { get; } = isPause;
    public string Tip { get; } = tip;
    [ObservableProperty] private bool _isSelected;
    /// <summary>Selects this step in its editor (set by the owner, so the template needs no ancestor binding).</summary>
    public System.Windows.Input.ICommand? Click { get; init; }
    /// <summary>Newest step while recording.</summary>
    [ObservableProperty] private bool _isNew;
}

/// <summary>Toggle for one button of the selected step.</summary>
public sealed partial class StepKeyChip(Pro3Button button, System.Windows.Input.ICommand toggle) : ObservableObject
{
    public Pro3Button Button { get; } = button;
    public System.Windows.Input.ICommand Toggle { get; } = toggle;
    public string Text { get; } = MacroEditorViewModel.KeyText(button.ToString());
    [ObservableProperty] private bool _isOn;
}

public partial class MacroEditorViewModel
{
    /// <summary>Longest recording before it stops by itself.</summary>
    public static readonly TimeSpan MaxRecording = TimeSpan.FromMinutes(2);

    /// <summary>Buttons a macro step can hold (16-bit mask), in controller order.</summary>
    private static readonly Pro3Button[] StepButtons =
    [
        Pro3Button.A, Pro3Button.B, Pro3Button.X, Pro3Button.Y,
        Pro3Button.Up, Pro3Button.Down, Pro3Button.Left, Pro3Button.Right,
        Pro3Button.L1, Pro3Button.R1, Pro3Button.L2, Pro3Button.R2,
        Pro3Button.L3, Pro3Button.R3, Pro3Button.Select, Pro3Button.Start,
    ];

    public static string KeyText(string name) => name switch
    {
        "Up" => "↑", "Down" => "↓", "Left" => "←", "Right" => "→", _ => name,
    };

    public ObservableCollection<StepBlock> Timeline { get; } = [];
    private IReadOnlyList<StepKeyChip>? _editKeys;
    public IReadOnlyList<StepKeyChip> EditKeys => _editKeys ??= StepButtons.Select(b => new StepKeyChip(b, ToggleStepKeyCommand)).ToList();

    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string? _stepsError;
    [ObservableProperty] private bool _isRecording;
    [ObservableProperty] private bool _waitingForFirstPress;
    [ObservableProperty] private string _recordTime = "0,0 s";
    [ObservableProperty] private string _liveKeys = "";
    [ObservableProperty] private IReadOnlyList<string> _liveKeyCaps = [];
    [ObservableProperty] private string _recordCount = "0 Schritte";
    [ObservableProperty] private string _recordInfo = "";

    // ---- step editor
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(SelectedTitle))]
    private StepBlock? _selectedStep;

    [ObservableProperty] private int _selectedDuration = 100;

    public bool HasSelection => SelectedStep != null && !IsRecording;
    public string SelectedTitle => SelectedStep == null ? "" : $"Schritt {SelectedStep.Number} von {_steps.Count}";

    public bool HasStepsError => StepsError != null;
    public bool HasTimeline => Timeline.Count > 0;

    private List<MacroStep> _steps = [];
    private int _selectedIndex = -1;
    private bool _syncing;
    private CancellationTokenSource? _cts;

    partial void OnStepsTextChanged(string value) => RebuildTimeline();
    partial void OnStepsErrorChanged(string? value) => OnPropertyChanged(nameof(HasStepsError));
    partial void OnIsRecordingChanged(bool value) => OnPropertyChanged(nameof(HasSelection));

    private void RebuildTimeline()
    {
        try
        {
            _steps = Pro3Text.ParseSteps(StepsText).ToList();
            StepsError = null;
            Show(_steps);
        }
        catch (FormatException e)
        {
            StepsError = e.Message;
            Summary = "";
            Timeline.Clear();
            Select(-1);
        }
        OnPropertyChanged(nameof(HasTimeline));
    }

    private static string FormatMs(int ms) => ms >= 1000 ? $"{ms / 1000.0:0.0#} s" : $"{ms} ms";

    private void Show(IReadOnlyList<MacroStep> steps, bool live = false)
    {
        Timeline.Clear();
        for (int i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            var pause = s.Buttons == 0 && s.LeftStick == MacroStep.Centre && s.RightStick == MacroStep.Centre;
            IReadOnlyList<string> keys = pause ? [] : s.Buttons == 0 ? ["Stick"]
                : Pro3Text.FormatButtons(s.Buttons).Split('+').Select(KeyText).ToList();
            var dur = FormatMs(s.Milliseconds);
            // duration bar: logarithmic, 6..72 px
            var bar = Math.Clamp(6 + 22 * Math.Log10(1 + s.Milliseconds / 10.0), 6, 72);
            var tip = (pause ? "Pause" : string.Join(" + ", keys)) + " · " + dur + (live ? "" : " – anklicken zum Bearbeiten");
            Timeline.Add(new StepBlock(i, keys, dur, bar, pause, tip) { IsNew = live && i == steps.Count - 1, Click = SelectStepCommand });
        }
        var total = steps.Sum(s => (int)s.Milliseconds);
        Summary = steps.Count == 0 ? "" : $"{steps.Count} Schritte · {total / 1000.0:0.0#} s";
        RecordCount = steps.Count == 1 ? "1 Schritt" : $"{steps.Count} Schritte";
        if (live) return;
        Select(_selectedIndex < steps.Count ? _selectedIndex : steps.Count - 1);
        OnPropertyChanged(nameof(HasTimeline));
    }

    private void Select(int index)
    {
        _selectedIndex = index;
        foreach (var b in Timeline) b.IsSelected = b.Index == index;
        SelectedStep = index >= 0 && index < Timeline.Count ? Timeline[index] : null;
        _syncing = true;
        if (SelectedStep != null)
        {
            var st = _steps[index];
            foreach (var c in EditKeys) c.IsOn = (st.Buttons & (ushort)c.Button) != 0;
            SelectedDuration = st.Milliseconds;
        }
        _syncing = false;
        OnPropertyChanged(nameof(SelectedTitle));
    }

    /// <summary>Writes the edited step list back (StepsText stays the single source of truth).</summary>
    private void Commit(int select)
    {
        _selectedIndex = select;
        StepsText = Pro3Text.FormatSteps(_steps);
    }

    [RelayCommand]
    private void SelectStep(StepBlock? block)
    {
        if (IsRecording || block == null) return;
        Select(block.Index == _selectedIndex ? -1 : block.Index);
    }

    [RelayCommand]
    private void CloseStepEditor() => Select(-1);

    [RelayCommand]
    private void ToggleStepKey(StepKeyChip chip)
    {
        if (_selectedIndex < 0) return;
        var st = _steps[_selectedIndex];
        _steps[_selectedIndex] = st with { Buttons = (ushort)(st.Buttons ^ (ushort)chip.Button) };
        Commit(_selectedIndex);
    }

    partial void OnSelectedDurationChanged(int value)
    {
        if (_syncing || _selectedIndex < 0) return;
        var ms = (ushort)Math.Clamp(value, 10, 65535);
        if (_steps[_selectedIndex].Milliseconds == ms) return;
        _steps[_selectedIndex] = _steps[_selectedIndex] with { Milliseconds = ms };
        Commit(_selectedIndex);
    }

    [RelayCommand]
    private void DeleteStep()
    {
        if (_selectedIndex < 0) return;
        _steps.RemoveAt(_selectedIndex);
        Commit(Math.Min(_selectedIndex, _steps.Count - 1));
    }

    [RelayCommand]
    private void DuplicateStep()
    {
        if (_selectedIndex < 0 || _steps.Count >= MacroRecorder.MaxSteps) return;
        _steps.Insert(_selectedIndex + 1, _steps[_selectedIndex]);
        Commit(_selectedIndex + 1);
    }

    [RelayCommand]
    private void InsertPause()
    {
        if (StepsError != null || _steps.Count >= MacroRecorder.MaxSteps) return;
        int at = _selectedIndex < 0 ? _steps.Count : _selectedIndex + 1;
        _steps.Insert(at, MacroStep.Pause(100));
        Commit(at);
    }

    [RelayCommand]
    private void AddStep()
    {
        if (StepsError != null || _steps.Count >= MacroRecorder.MaxSteps) return;
        int at = _selectedIndex < 0 ? _steps.Count : _selectedIndex + 1;
        _steps.Insert(at, MacroStep.Press(Pro3Button.A, 100));
        Commit(at);
    }

    [RelayCommand]
    private void MoveStep(string? dir)
    {
        if (_selectedIndex < 0) return;
        int to = _selectedIndex + (dir == "left" ? -1 : 1);
        if (to < 0 || to >= _steps.Count) return;
        (_steps[_selectedIndex], _steps[to]) = (_steps[to], _steps[_selectedIndex]);
        Commit(to);
    }

    /// <summary>Ends a running recording; the device is released shortly after.</summary>
    public void StopRecording() { if (IsRecording) _cts?.Cancel(); }

    [RelayCommand]
    private void ToggleRecord()
    {
        if (IsRecording) { StopRecording(); return; }
        if (MacroRecording.DeviceBusy()) { RecordInfo = "Gerade beschäftigt – gleich noch einmal versuchen"; return; }
        var info = MacroRecording.Device();
        if (info == null) { RecordInfo = "Kein Controller verbunden"; return; }
        if (MacroRecording.LiveTestActive) { RecordInfo = "Erst den Tastentest auf der Belegungsseite beenden"; return; }
        if (!MacroRecording.TryBegin(this)) { RecordInfo = "Es läuft bereits eine Aufnahme"; return; }

        Select(-1);
        IsRecording = true;
        WaitingForFirstPress = true;
        LiveKeyCaps = [];
        RecordCount = "0 Schritte";
        RecordTime = "0,0 s";
        LiveKeys = "";
        RecordInfo = "";
        _cts = new CancellationTokenSource(MaxRecording);
        var token = _cts.Token;
        var previous = StepsText;
        bool ultimate = Pro3Device.IsUltimateCable(info);
        if (ultimate) RecordInfo = "Controller wird als Gamepad freigegeben …";

        Task.Run(() =>
        {
            var rec = new MacroRecorder();
            string? error = null;
            var lastUi = 0L;
            void Feed(ushort buttons)
            {
                var changed = rec.Feed(buttons);
                var now = Environment.TickCount64;
                if (!changed && now - lastUi <= 100) return;
                lastUi = now;
                var steps = rec.Steps.ToList();
                var cur = rec.Current;
                var t = rec.Elapsed;
                Dispatcher.UIThread.Post(() =>
                {
                    WaitingForFirstPress = steps.Count == 0 && cur == 0;
                    LiveKeys = cur == 0 ? "" : Pro3Text.FormatButtons(cur);
                    LiveKeyCaps = cur == 0 ? [] : LiveKeys.Split('+').Select(KeyText).ToList();
                    RecordTime = $"{t.TotalSeconds:0.0} s";
                    if (changed) Show(steps, live: true);
                });
            }
            try
            {
                MacroRecording.DeviceGate.Wait();
                try
                {
                    if (ultimate) RecordUltimate(info, token, rec, Feed);
                    else
                    {
                        using var dev = Pro3Device.Open(info);
                        using (dev.StartLive())
                            while (!token.IsCancellationRequested && !rec.Full)
                            {
                                if (dev.PollLive() is { } s) Feed(s.StepButtons);
                                Thread.Sleep(8);
                            }
                    }
                }
                finally { MacroRecording.DeviceGate.Release(); }
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                error = e.Message;
            }
            var result = rec.Finish().ToList();
            Dispatcher.UIThread.Post(() =>
            {
                IsRecording = false;
                WaitingForFirstPress = false;
                LiveKeys = "";
                LiveKeyCaps = [];
                MacroRecording.End(this);
                if (ultimate && error == null) RecordInfo = "";
                if (result.Count > 0)
                {
                    _selectedIndex = -1;
                    StepsText = Pro3Text.FormatSteps(result);
                    RecordInfo = rec.Full ? $"Aufnahme voll ({MacroRecorder.MaxSteps} Schritte)" : "Aufnahme übernommen";
                }
                else
                {
                    StepsText = previous;
                    RecordInfo = error != null ? "Aufnahme abgebrochen: " + error : "Keine Taste gedrückt – nichts aufgenommen";
                }
                if (error != null && result.Count > 0) RecordInfo += " (Verbindung unterbrochen)";
                RebuildTimeline(); // the live view replaced the timeline; show the final (editable) one
            });
        }, CancellationToken.None);
    }

    /// <summary>
    /// Ultimate: in config mode it sends no input, so it is released as a gamepad, recorded from its evdev
    /// node and switched back into config mode afterwards (saving needs it there).
    /// </summary>
    private void RecordUltimate(HidrawInfo info, CancellationToken token, MacroRecorder rec, Action<ushort> feed)
    {
        using (var dev = Pro3Device.Open(info)) dev.ReturnToGamepad();
        try
        {
            string? node = null;
            if (!UltimateSwitch.WaitFor(() => (node = UltimateSwitch.FindXInput()) != null, TimeSpan.FromSeconds(8)))
                throw new IOException("der Ultimate meldet sich nicht als Gamepad");
            using var reader = EvdevReader.Open(node!, TimeSpan.FromSeconds(3));
            Dispatcher.UIThread.Post(() => RecordInfo = "");
            var pad = new UltimateGamepad();
            while (!token.IsCancellationRequested && !rec.Full)
            {
                foreach (var e in reader.Read(20))
                    if (pad.Apply(e.Type, e.Code, e.Value)) feed(pad.Buttons);
                feed(pad.Buttons);
            }
        }
        finally
        {
            Dispatcher.UIThread.Post(() => RecordInfo = "Schalte zurück in den Einstellungsmodus (Controller rüttelt kurz) …");
            if (Pro3Device.EnterUltimateConfig() == null)
                throw new IOException("der Ultimate ist nicht zurück im Einstellungsmodus – „Ultimate einstellen“ klicken, " +
                                      "die Aufnahme bleibt bis dahin hier stehen");
        }
    }
}
