using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EightBitDo.Devices.Pro3;
using EightBitDo.Hid;

namespace EightBitDo.Gui.ViewModels;

/// <summary>Live button test on the mapping page: lights up the held keys on the controller picture.</summary>
public partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLiveSource))]
    private bool _isLiveTest;

    /// <summary>Choice "real keys / what the game sees": the Ultimate only has the game view.</summary>
    public bool ShowLiveSource => IsLiveTest && !IsUltimate;
    private const string LiveIdle = "Taste oder Beschriftung anklicken, um sie neu zu belegen";
    [ObservableProperty] private string _liveInfo = LiveIdle;
    // stick positions -1..1 and triggers 0..1 for the small indicators
    [ObservableProperty] private double _liveLX, _liveLY, _liveRX, _liveRY, _liveL2, _liveR2;

    /// <summary>false: real keys (device live mode). true: what games receive (gamepad input device, after the mapping).</summary>
    [ObservableProperty] private bool _liveGameView;

    /// <summary>Game view: the outputs the system currently receives, e.g. "Up + A".</summary>
    [ObservableProperty] private string _liveOutputs = "–";

    public bool LiveRealKeys { get => !LiveGameView; set { if (value) LiveGameView = false; } }

    /// <summary>Explanation under the sticks/triggers live switch.</summary>
    public string LiveHint => LiveGameView
        ? "Ausgabe ans Spiel – gilt für das am Controller aktive Profil. Grau: Taste ist dort nicht belegt und sendet nichts"
        : "Rohwerte vom Controller – grau heißt: innerhalb der Totzone. Solange das läuft, senden L4/R4 nichts ans Spiel";
    public bool LiveGameViewOn { get => LiveGameView; set { if (value) LiveGameView = true; } }

    /// <summary>The live test currently holds the config interface in live mode (real-keys test).</summary>
    private bool HoldsDevice => IsLiveTest && (!LiveGameView || _liveUltimate);

    /// <summary>Ultimate: the test runs with the controller released as a gamepad (config mode sends no keys).</summary>
    private bool _liveUltimate;

    /// <summary>Window is closing: leave the Ultimate as a gamepad instead of knocking it back into config mode.</summary>
    private volatile bool _exiting;

    private CancellationTokenSource? _liveCts;

    async partial void OnLiveGameViewChanged(bool value)
    {
        OnPropertyChanged(nameof(LiveRealKeys));
        OnPropertyChanged(nameof(LiveGameViewOn));
        OnPropertyChanged(nameof(LiveHint));
        if (!IsLiveTest) return;
        // restart with the other source; the loop captured the old mode
        _liveSwitching = true;
        await StopLiveTestAsync();
        _liveSwitching = false;
        ToggleLiveTest();
    }

    private bool _liveSwitching;

    [RelayCommand]
    private void ToggleLiveTest()
    {
        if (IsLiveTest) { StopLiveTest(); return; }
        if (SelectedDevice is not { } info) { LiveInfo = "Kein Controller verbunden"; return; }
        if (Busy || MacroRecording.Active != null) { LiveInfo = "Gerade beschäftigt – gleich nochmal versuchen"; return; }
        _liveUltimate = IsUltimate;
        if (_liveUltimate && !LiveGameView) LiveGameView = true;   // only what the gamepad sends can be read

        IsLiveTest = true;
        MacroRecording.LiveTestActive = true;
        _liveDone = new TaskCompletionSource();
        _liveCts = new CancellationTokenSource();
        var token = _liveCts.Token;
        bool gameView = LiveGameView;
        SetBlind(SelectedProfile, !gameView);
        LiveInfo = _liveUltimate ? "Controller wird als Gamepad freigegeben …" : "Tasten am Controller drücken";
        LiveOutputs = "–";

        Task.Run(() =>
        {
            string? error = null;
            try
            {
                if (_liveUltimate) RunUltimate(info, token);
                else if (gameView) RunGameView(token);
                else RunRealKeys(info, token);
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                error = e.Message;
            }
            Dispatcher.UIThread.Post(() =>
            {
                ClearPressed();
                IsLiveTest = false;
                MacroRecording.LiveTestActive = false;
                _liveDone?.TrySetResult();
                LiveInfo = error != null && !_liveSwitching ? "Tastentest beendet: " + error : LiveIdle;
            });
        });
    }

    private void RunRealKeys(HidrawInfo info, CancellationToken token)
    {
        MacroRecording.DeviceGate.Wait();
        try { RunRealKeysLocked(info, token); }
        finally { MacroRecording.DeviceGate.Release(); }
    }

    private void RunRealKeysLocked(HidrawInfo info, CancellationToken token)
    {
        using var dev = Pro3Device.Open(info);
        using (dev.StartLive())
        {
            Pro3LiveState? last = null;
            var slotClock = System.Diagnostics.Stopwatch.StartNew();
            while (!token.IsCancellationRequested)
            {
                var st = dev.PollLive();
                if (st is { } s && s != last)
                {
                    last = s;
                    Dispatcher.UIThread.Post(() => Show(s));
                }
                // the regular slot polling is paused while we hold the device: read cur_slot here
                // (works in live mode, ~12 ms, verified 2026-12-12)
                if (slotClock.ElapsedMilliseconds >= 2000)
                {
                    slotClock.Restart();
                    int slot = dev.ReadCurrentSlot();
                    Dispatcher.UIThread.Post(() => SlotChanged(slot));
                }
                Thread.Sleep(15);
            }
        }
    }

    /// <summary>
    /// Ultimate: release it as a gamepad, show what it sends (game view) and knock it back into config mode
    /// when the test ends, so saving works again.
    /// </summary>
    private void RunUltimate(HidrawInfo info, CancellationToken token)
    {
        MacroRecording.DeviceGate.Wait();
        try
        {
            using (var dev = Pro3Device.Open(info)) dev.ReturnToGamepad();
            try
            {
                string? node = null;
                if (!UltimateSwitch.WaitFor(() => (node = UltimateSwitch.FindXInput()) != null, TimeSpan.FromSeconds(8)))
                    throw new IOException("der Ultimate meldet sich nicht als Gamepad");
                Dispatcher.UIThread.Post(() => LiveInfo = "Tasten am Controller drücken – solange ist er ein normales Gamepad, Speichern geht erst nach dem Beenden");
                RunGameView(token, node);
            }
            finally
            {
                if (!_exiting)
                {
                    Dispatcher.UIThread.Post(() => LiveInfo = "Schalte zurück in den Einstellungsmodus (Controller rüttelt kurz) …");
                    if (Pro3Device.EnterUltimateConfig() == null)
                        throw new IOException("der Ultimate ist nicht zurück im Einstellungsmodus – „Ultimate einstellen“ klicken");
                }
            }
        }
        finally { MacroRecording.DeviceGate.Release(); }
    }

    private void RunGameView(CancellationToken token, string? node = null)
    {
        var path = node ?? GamepadEvdev.Find(skipUltimate: true)
                   ?? throw new InvalidOperationException("kein Gamepad-Eingabegerät gefunden – ist das Pad an?");
        // a freshly enumerated node gets its uaccess permission from udev a moment later
        GamepadEvdev? opened = null;
        for (var end = DateTime.UtcNow.AddSeconds(3); opened == null; Thread.Sleep(100))
        {
            try { opened = GamepadEvdev.Open(path); }
            catch (UnauthorizedAccessException) when (DateTime.UtcNow < end) { }
        }
        using var pad = opened;
        string last = "";
        while (!token.IsCancellationRequested)
        {
            var st = pad.Read();
            var key = string.Join(",", st.Buttons) + $"|{st.LeftX:0.00},{st.LeftY:0.00},{st.RightX:0.00},{st.RightY:0.00},{st.LeftTrigger:0.00},{st.RightTrigger:0.00}";
            if (key != last)
            {
                last = key;
                Dispatcher.UIThread.Post(() => ShowOutputs(st));
            }
            Thread.Sleep(15);
        }
    }

    private TaskCompletionSource? _liveDone;

    private void StopLiveTest() => _liveCts?.Cancel();

    /// <summary>Stops the test and waits until the device has left live mode.</summary>
    private async Task StopLiveTestAsync()
    {
        var done = _liveDone;
        StopLiveTest();
        if (done != null) await done.Task;
    }

    private void Show(Pro3LiveState s)
    {
        if (!IsLiveTest || SelectedProfile is not { } ed) return;
        foreach (var row in ed.Mapping) row.IsPressed = s.IsPressed(row.Slot);
        static double Axis(byte v) => Math.Clamp((v - 128) / 127.0, -1, 1);
        LiveLX = Axis(s.LeftX); LiveLY = Axis(s.LeftY); LiveRX = Axis(s.RightX); LiveRY = Axis(s.RightY);
        LiveL2 = s.LeftTrigger / 255.0; LiveR2 = s.RightTrigger / 255.0;
    }

    private static void SetBlind(ProfileEditorViewModel? ed, bool on)
    {
        if (ed == null) return;
        foreach (var row in ed.Mapping) row.LiveBlind = on && row.NotInLiveReport;
    }

    private static readonly Dictionary<string, string> OutputText = new()
    {
        ["Up"] = "↑", ["Down"] = "↓", ["Left"] = "←", ["Right"] = "→",
    };

    private GamepadOutputState? _lastOutputs;

    /// <summary>Re-evaluates the game view after the shown or the active profile changed.</summary>
    private void RefreshOutputs()
    {
        if (IsLiveTest && LiveGameView && _lastOutputs is { } s) ShowOutputs(s);
    }

    private void ShowOutputs(GamepadOutputState s)
    {
        _lastOutputs = s;
        if (!IsLiveTest || !LiveGameView || SelectedProfile is not { } ed) return;
        // work back from the outputs to the physical keys, using the mapping of the profile that is active on the
        // controller (factory default if none). Several keys sending the same output all light up.
        var active = Profiles.FirstOrDefault(p => p.IsActive);
        var pressed = s.Buttons.ToHashSet();
        foreach (var row in ed.Mapping)
        {
            var sends = active?.Mapping.FirstOrDefault(r => r.Slot == row.Slot)?.Output ?? row.Default;
            var outs = sends.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                            .Where(o => o != "-").ToList();
            row.IsPressed = outs.Count > 0 && outs.All(pressed.Contains);
            row.LiveBlind = outs.Count == 0;   // sends nothing in the active profile → cannot be seen
        }
        LiveOutputs = s.Buttons.Count == 0 ? "–" : string.Join(" + ", s.Buttons.Select(b => OutputText.GetValueOrDefault(b, b)));
        LiveLX = s.LeftX; LiveLY = s.LeftY; LiveRX = s.RightX; LiveRY = s.RightY;
        LiveL2 = s.LeftTrigger; LiveR2 = s.RightTrigger;
    }

    private void ClearPressed()
    {
        foreach (var p in Profiles)
        foreach (var row in p.Mapping) { row.IsPressed = false; row.LiveBlind = false; }
        LiveLX = LiveLY = LiveRX = LiveRY = LiveL2 = LiveR2 = 0;
    }

    partial void OnSelectedProfileChanged(ProfileEditorViewModel? oldValue, ProfileEditorViewModel? newValue)
    {
        if (oldValue == null) return;
        foreach (var row in oldValue.Mapping) { row.IsPressed = false; row.LiveBlind = false; }
        if (IsLiveTest) SetBlind(newValue, !LiveGameView);
        RefreshOutputs();
    }
}
