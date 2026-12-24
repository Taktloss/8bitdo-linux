using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EightBitDo.Devices;
using EightBitDo.Devices.Pro3;
using EightBitDo.Hid;

namespace EightBitDo.Gui.ViewModels;

public enum Page { Mapping, Macros, Sticks, Triggers, Vibration, Extras }

public partial class MainWindowViewModel : ViewModelBase
{
    public ObservableCollection<HidrawInfo> Devices { get; } = [];
    public ObservableCollection<ProfileEditorViewModel> Profiles { get; } = [];

    [ObservableProperty] private HidrawInfo? _selectedDevice;
    [ObservableProperty] private ProfileEditorViewModel? _selectedProfile;
    [ObservableProperty] private string _status = "Suche Controller …";
    [ObservableProperty] private string _deviceTitle = "Kein Controller verbunden";
    [ObservableProperty] private string _deviceDetails = "Receiver einstecken und Pro 3 einschalten";
    [ObservableProperty] private Page _page = Page.Mapping;
    /// <summary>Firmware page (works without a connected Pro 3, so it lives outside the profile tabs).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMain), nameof(ShowHome), nameof(ShowPadTest))]
    private bool _showFirmware;
    public FirmwareViewModel Firmware { get; } = new();

    /// <summary>The controller runs its factory default (no own profile active).</summary>
    [ObservableProperty] private bool _factoryActive;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReadDeviceCommand), nameof(SaveProfileCommand), nameof(DeleteProfileCommand), nameof(OpenPadCommand), nameof(GoHomeCommand))]
    private bool _busy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveProfileCommand), nameof(DeleteProfileCommand))]
    [NotifyPropertyChangedFor(nameof(ShowEditor))]
    private bool _loaded;

    private readonly DispatcherTimer _hotplug;
    private bool _keepEditors;

    public MainWindowViewModel()
    {
        for (int i = 0; i < Pro3Layout.ProfileCount; i++) Profiles.Add(new ProfileEditorViewModel(i));
        SelectedProfile = Profiles[0];
        RefreshDevices();
        _hotplug = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _hotplug.Tick += (_, _) =>
        {
            if (Busy || HoldsDevice) return;
            RefreshDevices();
            _ = PollActiveSlotAsync();
        };
        _hotplug.Start();
        Firmware.BeforeFlash = async () =>
        {
            if (Busy || MacroRecording.Active != null) return false;
            if (IsLiveTest) await StopLiveTestAsync();
            Busy = true;
            return true;
        };
        Firmware.AfterFlash = () => Busy = false;
        Dispatcher.UIThread.Post(() => _ = Firmware.StartAsync(), DispatcherPriority.Background);
        MacroRecording.Device = () => SelectedDevice;
        MacroRecording.DeviceBusy = () => Busy;
        MacroRecording.ActiveChanged += active =>
        {
            Busy = active;
            Status = active ? "● Makro-Aufnahme läuft – Tasten am Controller drücken, dann „Stopp“" : Status.StartsWith('●') ? "Makro-Aufnahme beendet" : Status;
        };
    }

    public bool HasDevice => SelectedDevice != null;

    /// <summary>Ultimate Bluetooth on the cable in config mode (2dc8:6007): no gamepad input meanwhile, no live test/macros.</summary>
    public bool IsUltimate => SelectedDevice is { } d && Pro3Device.IsUltimateCable(d);
    public bool CanMacros => true;
    private static string Title(HidrawInfo d) => Pro3Device.IsUltimateCable(d) ? "Ultimate Bluetooth" : "Pro 3";

    /// <summary>An Ultimate is on the cable as a normal gamepad: offer to switch it into config mode.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenUltimateCommand))]
    private bool _ultimateWaiting;

    private bool CanOpenUltimate() => UltimateWaiting && !Busy;

    [RelayCommand(CanExecute = nameof(CanOpenUltimate))]
    private async Task OpenUltimateAsync()
    {
        if (!await MayReplaceEditorsAsync("Ultimate Bluetooth", UltimateIdentity) || Busy) return;
        await RunAsync("Schalte den Ultimate in den Einstellungsmodus (Controller rüttelt kurz) …",
            () => Pro3Device.EnterUltimateConfig(),
            r => r == null ? "Ultimate nicht erreicht – Kabel prüfen und noch einmal versuchen" : "Ultimate im Einstellungsmodus");
        RefreshDevices();
    }

    /// <summary>Ultimate: leave config mode so it works as a gamepad again (also done when the window closes).</summary>
    [RelayCommand]
    private async Task ReleaseUltimateAsync()
    {
        if (!IsUltimate || SelectedDevice is not { } info) return;
        await RunAsync("Gebe den Controller frei …", () =>
        {
            using var dev = Pro3Device.Open(info);
            dev.ReturnToGamepad();
            return true;
        }, _ => "Ultimate ist wieder ein normales Gamepad – zum Einstellen erneut „Ultimate einstellen“");
        RefreshDevices();
    }

    /// <summary>Asked before the window closes: false keeps it open. Never cuts off a write, and ends live mode and
    /// recordings first so the controller does not stay silent.</summary>
    /// <param name="ask">false when the session ends: no questions then.</param>
    public async Task<bool> PrepareCloseAsync(bool ask)
    {
        if (Firmware.Flashing)
        {
            if (Firmware.Cards.Any(c => c.IsWaiting)) Firmware.CancelWaitCommand.Execute(null);   // nothing written yet
            else if (ask)
            {
                ShowFirmware = true;
                if (Confirm != null)
                    await Confirm("Firmware-Update läuft", "Bitte warten, bis es fertig ist. Ein Abbruch kann den Controller unbrauchbar machen. Kabel stecken lassen.", "");
                return false;
            }
            while (Firmware.Flashing) await Task.Delay(100);
        }
        MacroRecording.StopActive();
        while (Busy) await Task.Delay(50);   // a running save, or the recording handing over its steps
        if (ask && Profiles.FirstOrDefault(p => p.IsDirty) is { } dirty && Confirm != null
            && !await Confirm("Ohne Speichern beenden?", $"{dirty.Number} hat ungespeicherte Änderungen. Sie gehen beim Beenden verloren.", "Beenden")) return false;
        while (Busy) await Task.Delay(50);
        if (IsLiveTest)
        {
            _exiting = true;                 // an Ultimate is a gamepad right now and should stay one
            await StopLiveTestAsync();
        }
        return true;
    }

    /// <summary>Called when the window closes: never leave the Ultimate stuck in config mode.</summary>
    public void OnExit()
    {
        MacroRecording.StopActive();
        if (IsLiveTest && _liveUltimate) { _exiting = true; StopLiveTest(); return; }   // already a gamepad
        // also when another controller was opened meanwhile
        if (Devices.FirstOrDefault(Pro3Device.IsUltimateCable) is not { } info) return;
        try
        {
            MacroRecording.DeviceGate.Wait(TimeSpan.FromSeconds(10));
            using var dev = Pro3Device.Open(info);
            dev.ReturnToGamepad();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }
    }

    // ---- navigation (bound to the RadioButtons of the top bar)
    public bool IsMapping { get => Page == Page.Mapping; set { if (value) Page = Page.Mapping; } }
    public bool IsMacros { get => Page == Page.Macros; set { if (value) Page = Page.Macros; } }
    public bool IsSticks { get => Page == Page.Sticks; set { if (value) Page = Page.Sticks; } }
    public bool IsTriggers { get => Page == Page.Triggers; set { if (value) Page = Page.Triggers; } }
    public bool IsVibration { get => Page == Page.Vibration; set { if (value) Page = Page.Vibration; } }
    public bool IsExtras { get => Page == Page.Extras; set { if (value) Page = Page.Extras; } }

    partial void OnPageChanged(Page value)
    {
        foreach (var p in new[] { nameof(IsMapping), nameof(IsMacros), nameof(IsSticks), nameof(IsTriggers), nameof(IsVibration), nameof(IsExtras) })
            OnPropertyChanged(p);
        if (!IsLivePage(value) && IsLiveTest) StopLiveTest();
        AutoStartLive();
    }

    partial void OnShowFirmwareChanged(bool value)
    {
        if (value)
        {
            if (IsLiveTest) StopLiveTest();
            _ = Firmware.RefreshInstalledAsync();
        }
        else AutoStartLive();
        PadTest.SetActive(ShowPadTest);
    }

    private static bool IsLivePage(Page p) => p is Page.Mapping or Page.Sticks or Page.Triggers;

    /// <summary>Main view, sticks and triggers show the pressed keys / positions right away.</summary>
    private void AutoStartLive()
    {
        if (!ShowMain || !ShowEditor || !IsLivePage(Page) || IsLiveTest || Busy || MacroRecording.Active != null || SelectedDevice == null || IsUltimate) return;
        // automatic start never uses the device's live mode: it silences L4/R4 (also in games) and blocks the device
        LiveGameView = true;
        ToggleLiveTest();
    }

    // ---- devices / hotplug

    [RelayCommand]
    private void RefreshDevices()
    {
        if (DemoPad) { if (Pads.Count == 0) ShowPads(DemoPads()); return; }
        var pads = ConnectedPad.FindAll();
        RefreshConfigurable(pads.Where(p => p is { IsConfigurable: true, Hid: not null }).Select(p => p.Hid!).ToList());
        ShowPads(pads);
        RefreshOtherPad();
    }

    private void RefreshConfigurable(List<HidrawInfo> found)
    {
        // the node name alone is not enough: another controller can get the same one
        if (found.Count == Devices.Count && found.Zip(Devices).All(p => Pro3Update.IsSamePad(p.First, p.Second))) return;
        var before = Devices.ToList();
        Devices.Clear();
        foreach (var d in found) Devices.Add(d);
        if (SelectedDevice == null || found.Any(d => Pro3Update.IsSamePad(d, SelectedDevice))) return;
        // Ultimate came back from a macro recording on another hidraw node: keep the (unsaved) editor state
        if (Loaded && Pro3Device.IsUltimateCable(SelectedDevice) && found.FirstOrDefault(Pro3Device.IsUltimateCable) is { } again)
        {
            _keepEditors = true;
            SelectedDevice = again;
            _keepEditors = false;
            return;
        }
        // a receiver re-enumerates (often as another product) whenever its controller is switched on or off
        var same = found.Where(d => Identity(d) == Identity(SelectedDevice) && !before.Any(b => Pro3Update.IsSamePad(b, d))).ToList();
        if (same.Count == 1) { SelectedDevice = same[0]; return; }
        SelectedDevice = null;
        DeviceDetails = "Getrennt";
        Status = HasUnsaved ? "Controller getrennt – ungespeicherte Änderungen bleiben hier, bis er wieder da ist" : "Controller getrennt";
    }

    private const string UltimateIdentity = "ultimate";
    /// <summary>Stays the same when a device comes back on another node or in another mode.</summary>
    private static string Identity(HidrawInfo d) => Pro3Device.IsUltimateCable(d) ? UltimateIdentity : Pro3Device.IsReceiver(d) ? "pro3-receiver" : "pro3-kabel";
    /// <summary>Whose profiles are in the editors, also while that controller is gone.</summary>
    private string? _editorsOf;
    private bool HasUnsaved => Profiles.Any(p => p.IsDirty);

    /// <summary>Asks before unsaved changes of a controller that is not connected right now get replaced.</summary>
    private async Task<bool> MayReplaceEditorsAsync(string title, string identity)
    {
        if (Profiles.FirstOrDefault(p => p.IsDirty) is not { } dirty || (SelectedDevice == null && _editorsOf == identity)) return true;
        var owner = _editorsOf == UltimateIdentity ? "Ultimate Bluetooth" : "Pro 3";
        if (Confirm == null || !await Confirm($"{title} öffnen?",
                $"{dirty.Number} auf „{owner}“ hat ungespeicherte Änderungen. Sie gehen verloren, wenn du einen anderen Controller öffnest.",
                "Verwerfen und öffnen")) return false;
        _editorsOf = null;
        foreach (var p in Profiles) p.Load(null);
        return true;
    }

    partial void OnSelectedDeviceChanged(HidrawInfo? value)
    {
        OnPropertyChanged(nameof(HasDevice));
        OnPropertyChanged(nameof(IsUltimate));
        OnPropertyChanged(nameof(CanMacros));
        OnPropertyChanged(nameof(ShowLiveSource));
        OnPropertyChanged(nameof(ShowEditor));
        if (_keepEditors) return;
        Loaded = false;
        LiveInfo = LiveIdle;
        // unsaved changes wait for their controller; apart from that nothing of the previous one stays behind
        bool keep = HasUnsaved && (value == null || Identity(value) == _editorsOf);
        if (value != null)
        {
            _editorsOf = Identity(value);
            foreach (var p in Profiles) p.SetUltimate(IsUltimate);
        }
        if (!keep) foreach (var p in Profiles) p.Load(null);
        if (value == null) return;
        DeviceTitle = Title(value);
        DeviceDetails = value.Name;
        _ = ReadAsync(p => !p.IsDirty);
    }

    private bool CanUseDevice() => !Busy && SelectedDevice != null;

    [RelayCommand(CanExecute = nameof(CanUseDevice))]
    private async Task ReadDeviceAsync()
    {
        if (!Loaded) { await ReadAsync(p => !p.IsDirty); return; }   // second try after an error: nothing to discard
        if (HasUnsaved && (Confirm == null || !await Confirm("Neu vom Controller lesen?",
                "Ungespeicherte Änderungen werden durch den Stand auf dem Controller ersetzt.", "Verwerfen und lesen"))) return;
        if (!Busy) await ReadAsync(_ => true);
    }

    /// <summary>Reads the controller and loads the wanted profiles into their editors.</summary>
    private async Task ReadAsync(Func<ProfileEditorViewModel, bool> wanted)
    {
        if (SelectedDevice is not { } info) return;
        var edits = Profiles.Select(p => p.Edits).ToList();
        await RunAsync("Lese Controller …", () =>
        {
            using var dev = Pro3Device.Open(info);
            var version = dev.ReadVersion();
            var cfg = dev.ReadConfig();
            var profiles = Enumerable.Range(0, Pro3Layout.ProfileCount).Select(i => dev.ReadProfile(i, cfg)).ToList();
            return (version, cfg, profiles);
        }, r =>
        {
            DeviceTitle = Title(info);
            _configDetails = DeviceDetails = r.version == null
                ? info.Name
                : $"Firmware {r.version.Firmware:0.00} · {info.Name.Replace("8BitDo 8BitDo", "8BitDo")}";
            for (int i = 0; i < Pro3Layout.ProfileCount; i++) 
                if (wanted(Profiles[i]) && Profiles[i].Edits == edits[i]) Profiles[i].Load(r.profiles[i]);   // not over newer changes
            ApplyActiveSlot(r.cfg.CurrentSlot);
            if (!Loaded) FollowActive(Profiles.ToList().FindIndex(p => p.IsActive));
            Loaded = true;
            if (Pro3Device.IsUltimateCable(info))
            {
                foreach (var p in Profiles) p.IsActive = false;
                FactoryActive = false;
                return "Ultimate gelesen – als Gamepad geht er erst nach „Controller freigeben“ oder dem Schließen wieder";
            }
            return Pro3Layout.IsProfileSlot(r.cfg.CurrentSlot)
                ? $"Aktiv: Profil {r.cfg.CurrentSlot + 1}"
                : "Aktiv: Werkseinstellung – mit der Profiltaste am Controller umschalten";
        });
        AutoStartLive();
    }

    // ---- active profile (switched with the profile button on the pad)

    private void ApplyActiveSlot(int slot)
    {
        for (int i = 0; i < Profiles.Count; i++) Profiles[i].IsActive = slot == i;
        FactoryActive = !Pro3Layout.IsProfileSlot(slot);
    }

    /// <summary>Cheap read of cur_slot so the sidebar follows the profile button on the controller.</summary>
    private async Task PollActiveSlotAsync()
    {
        if (!ShowMain || !ShowEditor || SelectedDevice is not { } info || IsUltimate) return;
        if (!MacroRecording.DeviceGate.Wait(0)) return; // device in use – try next tick
        int? slot = null;
        try
        {
            slot = await Task.Run(() =>
            {
                using var dev = Pro3Device.Open(info);
                return dev.ReadCurrentSlot();
            });
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException) { }
        finally { MacroRecording.DeviceGate.Release(); }
        if (slot is { } s) SlotChanged(s);
    }

    private void SlotChanged(int s)
    {
        if (!Loaded) return;
        bool wasFactory = FactoryActive;
        int was = Profiles.ToList().FindIndex(p => p.IsActive);
        ApplyActiveSlot(s);
        RefreshOutputs();
        int now = Profiles.ToList().FindIndex(p => p.IsActive);
        if (was == now && wasFactory == FactoryActive) return;
        Status = FactoryActive ? "Controller nutzt jetzt die Werkseinstellung" : $"Controller nutzt jetzt Profil {now + 1}";
        FollowActive(now);
    }

    /// <summary>Shows the profile the controller switched to – unless the open one has unsaved changes.</summary>
    private void FollowActive(int now)
    {
        if (now < 0 || SelectedProfile == Profiles[now]) return;
        if (SelectedProfile is { IsDirty: true } open)
        {
            Status = $"Controller nutzt jetzt Profil {now + 1} – {open.Number} bleibt offen (ungespeicherte Änderungen)";
            return;
        }
        SelectedProfile = Profiles[now];
    }

    // ---- save / delete

    private bool CanWrite() => !Busy && Loaded && SelectedDevice != null;

    [RelayCommand(CanExecute = nameof(CanWrite))]
    private async Task SaveProfileAsync()
    {
        if (SelectedDevice is not { } info || SelectedProfile is not { } ed) return;
        Pro3Profile prof;
        try { prof = ed.ToProfile(); }
        catch (FormatException e) { Status = "Nicht gespeichert: " + e.Message; return; }
        int edits = ed.Edits;

        await RunAsync($"Speichere {ed.Number} …", () =>
        {
            using var dev = Pro3Device.Open(info);
            CheckStillThere(info);
            var backup = Backups.Save(dev);
            dev.WriteProfile(ed.Index, prof);
            return backup;
        }, backup =>
        {
            ed.Exists = true;
            if (ed.Edits != edits)
                return $"✅ {ed.Number} gespeichert – was du währenddessen geändert hast, ist noch nicht gespeichert";
            ed.IsDirty = false;
            return IsUltimate
                ? $"✅ {ed.Number} gespeichert und geprüft · wirkt nach „Controller freigeben“ · Backup: {Path.GetFileName(backup)}"
                : $"✅ {ed.Number} gespeichert und geprüft · Backup: {Path.GetFileName(backup)}";
        });
    }

    [RelayCommand(CanExecute = nameof(CanWrite))]
    private async Task DeleteProfileAsync(ProfileEditorViewModel? ed)
    {
        ed ??= SelectedProfile;
        if (SelectedDevice is not { } info || ed == null) return;
        if (!ed.Exists) { ed.Load(null); Status = $"{ed.Number} ist leer"; return; }
        bool writing = false;
        await RunAsync($"Lösche {ed.Number} …", () =>
        {
            using var dev = Pro3Device.Open(info);
            CheckStillThere(info);
            var backup = Backups.Save(dev);
            writing = true;
            dev.DeleteProfile(ed.Index);
            return backup;
        }, backup =>
        {
            writing = false;
            ed.Load(null);
            return $"🗑 {ed.Number} gelöscht · Backup: {Path.GetFileName(backup)}";
        });
        if (!writing || SelectedDevice == null) return;
        // failed half way: show what is really on the controller, but keep the message
        var error = Status;
        await ReadAsync(p => p == ed || !p.IsDirty);
        Status = error;
    }

    /// <summary>The node may have been handed to another controller since the last look at the devices.</summary>
    private static void CheckStillThere(HidrawInfo info)
    {
        if (!HidrawEnumerator.Enumerate().Any(d => Pro3Update.IsSamePad(d, info)))
            throw new IOException("Der Controller ist nicht mehr an derselben Stelle angeschlossen – nichts geschrieben");
    }

    [RelayCommand]
    private void RevertProfile()
    {
        if (SelectedProfile is { IsDirty: true } ed && !Busy) _ = ReadAsync(p => p == ed);
    }

    // ---- JSON

    public string ExportSelected(Pro3Parts parts = Pro3Parts.All)
    {
        var ed = SelectedProfile ?? throw new InvalidOperationException();
        return Pro3ProfileJson.Serialize(ed.ToProfile(), parts);
    }

    /// <summary>Replaces only the chosen parts of the open profile with those from the file.</summary>
    public void ImportIntoSelected(string json, string fileName, Pro3Parts parts = Pro3Parts.All)
    {
        var ed = SelectedProfile ?? throw new InvalidOperationException();
        ed.Load(Pro3ProfileJson.ApplyTo(ed.ToProfile(), json, parts, IsUltimate), ed.Exists);
        ed.IsDirty = true;
        Status = $"„{fileName}“ in {ed.Number} übernommen – noch nicht auf dem Controller gespeichert";
    }

    private async Task RunAsync<T>(string what, Func<T> work, Func<T, string> done)
    {
        // the live button test holds the device in live mode: pause it for the write/read, resume afterwards
        if (IsLiveTest && _liveUltimate)
        {
            Status = "Erst den Tastentest beenden – solange ist der Ultimate ein normales Gamepad";
            return;
        }
        bool resumeLive = HoldsDevice;
        if (resumeLive) await StopLiveTestAsync();
        Busy = true;
        Status = what;
        try
        {
            var r = await Task.Run(() =>
            {
                MacroRecording.DeviceGate.Wait();
                try { return work(); }
                finally { MacroRecording.DeviceGate.Release(); }
            });
            Status = done(r);
        }
        catch (Exception e)
        {
            Status = "Fehler: " + e.Message;
        }
        finally
        {
            Busy = false;
            if (resumeLive) ToggleLiveTest();
        }
    }
}
