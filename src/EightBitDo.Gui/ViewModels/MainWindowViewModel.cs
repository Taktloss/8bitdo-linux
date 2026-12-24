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
    [NotifyPropertyChangedFor(nameof(ShowMain))]
    private bool _showFirmware;
    public FirmwareViewModel Firmware { get; } = new();

    /// <summary>The controller runs its factory default (no own profile active).</summary>
    [ObservableProperty] private bool _factoryActive;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReadDeviceCommand), nameof(SaveProfileCommand), nameof(DeleteProfileCommand))]
    private bool _busy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveProfileCommand), nameof(DeleteProfileCommand))]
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
        MacroRecording.ActiveChanged += active =>
        {
            Busy = active;
            Status = active ? "● Makro-Aufnahme läuft – Tasten am Controller drücken, dann „Stopp“" : Status;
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

    /// <summary>Called when the window closes: never leave the Ultimate stuck in config mode.</summary>
    public void OnExit()
    {
        if (IsLiveTest && _liveUltimate) { _exiting = true; StopLiveTest(); return; }   // already a gamepad
        if (!IsUltimate || SelectedDevice is not { } info) return;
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
            ShowPadTest = false;
            if (IsLiveTest) StopLiveTest();
            _ = Firmware.RefreshInstalledAsync();
        }
        else if (ShowMain) AutoStartLive();
    }

    private static bool IsLivePage(Page p) => p is Page.Mapping or Page.Sticks or Page.Triggers;

    /// <summary>Main view, sticks and triggers show the pressed keys / positions right away.</summary>
    private void AutoStartLive()
    {
        if (ShowPadTest || !IsLivePage(Page) || IsLiveTest || !Loaded || Busy || MacroRecording.Active != null || SelectedDevice == null || IsUltimate) return;
        // automatic start never uses the device's live mode: it silences L4/R4 (also in games) and blocks the device
        LiveGameView = true;
        ToggleLiveTest();
    }

    // ---- devices / hotplug

    [RelayCommand]
    private void RefreshDevices()
    {
        if (DemoPad) { ShowDemoPad(); return; }
        RefreshConfigurable();
        RefreshPadTest();
    }

    private void RefreshConfigurable()
    {
        var found = Pro3Device.Find().ToList();
        UltimateWaiting = !found.Any(Pro3Device.IsUltimateCable) && UltimateSwitch.FindXInput() != null;
        RefreshOtherPad(found.Count > 0 || UltimateWaiting);
        if (found.Select(d => d.DevicePath).SequenceEqual(Devices.Select(d => d.DevicePath))) return;
        Devices.Clear();
        foreach (var d in found) Devices.Add(d);
        // Ultimate came back from a macro recording on another hidraw node: keep the (unsaved) editor state
        if (SelectedDevice != null && Loaded && Pro3Device.IsUltimateCable(SelectedDevice)
            && !found.Any(d => d.DevicePath == SelectedDevice.DevicePath)
            && found.FirstOrDefault(Pro3Device.IsUltimateCable) is { } again)
        {
            _keepEditors = true;
            SelectedDevice = again;
            _keepEditors = false;
            return;
        }
        if (SelectedDevice != null && !found.Any(d => d.DevicePath == SelectedDevice.DevicePath))
        {
            SelectedDevice = null;
            Loaded = false;
            DeviceTitle = "Kein Controller verbunden";
            DeviceDetails = "Pro 3: Receiver einstecken, Pad an · Ultimate: per USB-Kabel anschließen";
            Status = "Controller getrennt";
        }
        SelectedDevice ??= Devices.FirstOrDefault();
        if (Devices.Count == 0)
        {
            DeviceTitle = UltimateWaiting ? "Ultimate Bluetooth (Gamepad-Modus)" : "Kein Controller verbunden";
            Status = UltimateWaiting
                ? "Ultimate am Kabel gefunden – „Ultimate einstellen“ schaltet ihn in den Einstellungsmodus"
                : "Kein 8BitDo-Gerät gefunden – Pro 3: Receiver + Pad an · Ultimate: per USB-Kabel · udev-Regel installiert?";
        }
    }

    partial void OnSelectedDeviceChanged(HidrawInfo? value)
    {
        OnPropertyChanged(nameof(HasDevice));
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(IsUltimate));
        OnPropertyChanged(nameof(CanMacros));
        OnPropertyChanged(nameof(ShowLiveSource));
        foreach (var p in Profiles) p.IsUltimate = IsUltimate;
        if (value == null || _keepEditors) return;
        DeviceTitle = Title(value);
        DeviceDetails = value.Name;
        _ = ReadDeviceAsync();
    }

    private bool CanUseDevice() => !Busy && SelectedDevice != null;

    [RelayCommand(CanExecute = nameof(CanUseDevice))]
    private async Task ReadDeviceAsync()
    {
        if (SelectedDevice is not { } info) return;
        if (Profiles.Any(p => p.IsDirty))
            Status = "Hinweis: ungespeicherte Änderungen wurden durch den Gerätestand ersetzt";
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
            DeviceDetails = r.version == null
                ? info.Name
                : $"Firmware {r.version.Firmware:0.00} · {info.Name.Replace("8BitDo 8BitDo", "8BitDo")}";
            for (int i = 0; i < Pro3Layout.ProfileCount; i++) Profiles[i].Load(r.profiles[i]);
            ApplyActiveSlot(r.cfg.CurrentSlot);
            FollowActive(Profiles.ToList().FindIndex(p => p.IsActive));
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
        if (!Loaded || SelectedDevice is not { } info || IsUltimate) return;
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

        await RunAsync($"Speichere {ed.Number} …", () =>
        {
            using var dev = Pro3Device.Open(info);
            var backup = Backups.Save(dev.ReadConfig().ToArray(), IsUltimate ? "ultimate" : "pro3");
            dev.WriteProfile(ed.Index, prof);
            return backup;
        }, backup =>
        {
            ed.Exists = true;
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
        await RunAsync($"Lösche {ed.Number} …", () =>
        {
            using var dev = Pro3Device.Open(info);
            return dev.DeleteProfile(ed.Index);
        }, before =>
        {
            var backup = Backups.Save(before, Pro3Device.IsUltimateCable(info) ? "ultimate" : "pro3");
            ed.Load(null);
            return $"🗑 {ed.Number} gelöscht · Backup: {Path.GetFileName(backup)}";
        });
    }

    [RelayCommand]
    private void RevertProfile()
    {
        if (SelectedProfile is { IsDirty: true }) _ = ReadDeviceAsync();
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
        ed.Load(Pro3ProfileJson.ApplyTo(ed.ToProfile(), json, parts), ed.Exists);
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
