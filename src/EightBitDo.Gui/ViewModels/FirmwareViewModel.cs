using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EightBitDo.Devices;
using EightBitDo.Firmware;

namespace EightBitDo.Gui.ViewModels;

/// <summary>One device on the firmware page.</summary>
public partial class FirmwareCard(FirmwareTarget target, string title, bool canFlash, string howTo) : ObservableObject
{
    public FirmwareTarget Target { get; } = target;
    public string Title { get; } = title;
    /// <summary>Only Pro 3 pad and Ultimate controller are flashed from the GUI; receiver/dock are shown only.</summary>
    public bool CanFlash { get; } = canFlash;
    public string HowTo { get; } = howTo;

    [ObservableProperty] private string _installed = "nicht verbunden";
    [ObservableProperty] private string _latest = "–";
    [ObservableProperty] private string _notes = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private int _progress;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isWaiting;
    [ObservableProperty] private bool _updateAvailable;
    [ObservableProperty] private bool _connected;
    /// <summary>The "experimental" setting: without it the card only shows versions.</summary>
    [ObservableProperty] private bool _flashingEnabled;
    public FirmwareInfo? LatestInfo { get; set; }
    /// <summary>Version flashed in this session (the Ultimate cannot report its version in normal mode).</summary>
    public string? JustInstalled { get; set; }
    /// <summary>Result of the last update in this session; the user may report it (nothing is sent automatically).</summary>
    [ObservableProperty] private FlashReport? _report;
    public bool HasReport => Report != null;
    partial void OnReportChanged(FlashReport? value)
    {
        if (value != null) Status = value.Summary;
        OnPropertyChanged(nameof(HasReport));
    }
    public int? InstalledNumber { get; set; }

    public bool ShowUpdateButton => FlashingEnabled && CanFlash && LatestInfo != null && !IsBusy && !UpToDateUltimate;

    /// <summary>Ultimate with a known, current version: no reinstall offered – flashing it is risky (it was bricked
    /// once), so it is only offered for a newer version or when the version is unknown (e.g. to repair it).</summary>
    private bool UpToDateUltimate => Target == FirmwareTarget.UltimateBt && InstalledNumber != null && !UpdateAvailable;
    public bool ShowExperimentalHint => CanFlash && UpdateAvailable && !FlashingEnabled;
    public string UpdateText => UpdateAvailable ? $"Auf {LatestInfo?.Version} aktualisieren" : $"{LatestInfo?.Version} installieren";
    public bool HasNotes => Notes.Length > 0;
    public bool HasStatus => Status.Length > 0;

    partial void OnFlashingEnabledChanged(bool value) => Refresh();
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(ShowUpdateButton));
    partial void OnNotesChanged(string value) => OnPropertyChanged(nameof(HasNotes));
    partial void OnStatusChanged(string value) => OnPropertyChanged(nameof(HasStatus));
    partial void OnUpdateAvailableChanged(bool value) => OnPropertyChanged(nameof(UpdateText));

    internal void Refresh()
    {
        UpdateAvailable = LatestInfo != null && InstalledNumber is { } n && FirmwareVersion.ToNumber(LatestInfo.Version) > n;
        OnPropertyChanged(nameof(ShowUpdateButton));
        OnPropertyChanged(nameof(ShowExperimentalHint));
        OnPropertyChanged(nameof(UpdateText));
    }
}

/// <summary>Firmware page: looks for new versions (at most daily, or on demand) and flashes Pro 3 / Ultimate BT.</summary>
public partial class FirmwareViewModel : ObservableObject
{
    public ObservableCollection<FirmwareCard> Cards { get; } =
    [
        new(FirmwareTarget.Pro3, "Pro 3", true,
            "Den Pro 3 per USB-Kabel anschließen und den Pro-3-Receiver zusätzlich eingesteckt lassen. Vorher wird die Konfiguration gesichert."),
        new(FirmwareTarget.Pro3Adapter, "Pro-3-Receiver", false, ""),
        new(FirmwareTarget.UltimateBt, "Ultimate Bluetooth", true,
            "Controller ausschalten, L1 + R1 + Start gedrückt halten und das USB-Kabel direkt am PC einstecken. " +
            "Das Tool wartet bis zu 2 Minuten auf den Bootloader. Kabel währenddessen stecken lassen."),
        new(FirmwareTarget.UltimateBtDock, "Ultimate-Dock", false, ""),
    ];

    private readonly UpdateCheck _check;
    private CancellationTokenSource? _wait;

    /// <summary>Asks the user (title, text, button) – set by the window.</summary>
    public Func<string, string, string, Task<bool>>? Confirm { get; set; }
    /// <summary>Stops live test / polling before a flash; the bool says whether the device is free.</summary>
    public Func<Task<bool>>? BeforeFlash { get; set; }
    public Action? AfterFlash { get; set; }

    [ObservableProperty] private bool _hasUpdate;
    [ObservableProperty] private bool _checking;
    [ObservableProperty] private string _lastCheck = "noch nie gesucht";
    [ObservableProperty] private bool _flashing;
    /// <summary>Setting: offer to write controller firmware (off by default, stored in settings.json).</summary>
    [ObservableProperty] private bool _experimentalFlashing;
    [ObservableProperty] private string _settingsError = "";

    partial void OnExperimentalFlashingChanged(bool value)
    {
        foreach (var c in Cards) c.FlashingEnabled = value;
        try
        {
            var s = AppSettings.Load();
            if (s.ExperimentalFlashing != value) (s with { ExperimentalFlashing = value }).Save();
            SettingsError = "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SettingsError = "Einstellung gilt nur bis zum Beenden – Speichern fehlgeschlagen: " + e.Message;
        }
    }

    private readonly AppUpdateCheck _appCheck;
    [ObservableProperty] private bool _appUpdateAvailable;
    [ObservableProperty] private string _appStatus = "";
    [ObservableProperty] private string _appNotes = "";
    public string AppVersion => $"Installiert: {AppUpdateCheck.Current}";
    public string AppHowTo => AppUpdateCheck.HowTo;
    /// <summary>Release page of the newest version (checked to be in our repository).</summary>
    public string AppUrl { get; private set; } = AppUpdateCheck.RepoUrl + "/releases";

    public FirmwareViewModel(UpdateCheck? check = null, AppUpdateCheck? appCheck = null)
    {
        _appCheck = appCheck ?? AppUpdateCheck.Default();
        ApplyApp(_appCheck.Cached);
        ExperimentalFlashing = AppSettings.Load().ExperimentalFlashing;
        _check = check ?? new UpdateCheck(new FirmwareServer(), UpdateCheck.DefaultCachePath);
        Apply(_check.Cached(), _check.LastChecked);
    }

    /// <summary>On start: search if due (max once a day), otherwise show the cached result.</summary>
    public async Task StartAsync()
    {
        if (_appCheck.IsDue(DateTimeOffset.Now)) _ = CheckAppAsync();
        try
        {
            await RefreshInstalledAsync();
            if (_check.IsDue(DateTimeOffset.Now)) await CheckNowAsync();
        }
        catch (Exception e) { Console.Error.WriteLine("Firmware-Suche: " + e); }
    }

    [RelayCommand]
    private async Task CheckNowAsync()
    {
        if (Checking) return;
        Checking = true;
        try
        {
            var app = CheckAppAsync();
            var r = await _check.CheckAsync(Cards.Select(c => c.Target), DateTimeOffset.Now, CancellationToken.None);
            Apply(r, r.All(x => x.Error != null) ? _check.LastChecked : DateTimeOffset.Now);
            await app;
        }
        finally { Checking = false; }
    }

    [RelayCommand]
    public async Task RefreshInstalledAsync()
    {
        if (Flashing) return;
        // the config interfaces are shared with save/read, live test and recording: one user at a time
        var found = await Task.Run(ReadInstalled);
        foreach (var c in Cards)
        {
            var d = found.FirstOrDefault(x => x.Target == c.Target);
            c.Connected = d != null;
            var ver = d?.Version ?? (d != null ? c.JustInstalled : null);
            c.Installed = d == null ? "nicht verbunden" : ver != null ? $"{ver} ({(d.Version != null ? d.Note : "eben installiert")})" : d.Note;
            c.InstalledNumber = ver is { } vv ? FirmwareVersion.ToNumber(vv) : null;
            c.Refresh();
            // an Ultimate that came back as a gamepad can be confirmed as soon as its version is readable
            if (c.Report is { Outcome: FlashOutcome.Restarted } r && d?.Version != null)
            {
                var (outcome, seen) = FlashReport.Evaluate(c.Target, r.Wanted, found);
                c.Report = r with { Outcome = outcome, Seen = seen };
            }
        }
        UpdateBadge();
    }

    private static IReadOnlyList<InstalledDevice> ReadInstalled()
    {
        if (!MacroRecording.DeviceGate.Wait(TimeSpan.FromSeconds(15))) return [];
        try { return InstalledFirmware.Read(); }
        finally { MacroRecording.DeviceGate.Release(); }
    }

    /// <summary>Waits up to 30 s for the restarted controller and compares its version (read-only).</summary>
    private static async Task<(FlashOutcome Outcome, string? Seen)> VerifyAsync(FirmwareTarget target, string wanted)
    {
        (FlashOutcome Outcome, string? Seen) last = (FlashOutcome.NotSeen, null);
        var end = DateTime.UtcNow.AddSeconds(30);
        await Task.Delay(3000);
        while (true)
        {
            var now = FlashReport.Evaluate(target, wanted, await Task.Run(ReadInstalled));
            if (now.Outcome != FlashOutcome.NotSeen) last = now;
            // "other version" may still be the old firmware just before the restart, so keep asking
            if (now.Outcome is FlashOutcome.Confirmed or FlashOutcome.Restarted || DateTime.UtcNow >= end) return last;
            await Task.Delay(1000);
        }
    }

    private void Apply(IReadOnlyList<LatestFirmware> results, DateTimeOffset? at)
    {
        foreach (var r in results)
            if (Cards.FirstOrDefault(c => c.Target == r.Target) is { } c)
            {
                c.LatestInfo = r.Latest;
                c.Latest = r.Latest is { } f ? $"{f.Version} vom {f.Date.Split(' ')[0]}" : r.Error != null ? "Suche fehlgeschlagen" : "–";
                c.Notes = r.Latest?.Notes?.Trim() ?? (r.Error != null ? $"Server nicht erreichbar: {r.Error}" : "");
                c.Refresh();
            }
        if (at is { } t) LastCheck = $"zuletzt gesucht: {t.LocalDateTime:dd.MM.yyyy HH:mm}";
        UpdateBadge();
    }

    private async Task CheckAppAsync()
    {
        try { ApplyApp(await _appCheck.CheckAsync(DateTimeOffset.Now)); }
        catch (Exception e)
        {
            // keep a known update visible when GitHub cannot be reached
            if (!AppUpdateAvailable) AppStatus = "Suche fehlgeschlagen – GitHub nicht erreichbar";
            Console.Error.WriteLine("Programm-Suche: " + e.Message);
        }
    }

    private void ApplyApp(AppRelease? r)
    {
        AppUpdateAvailable = AppUpdateCheck.IsNewer(r, AppUpdateCheck.Current);
        AppStatus = r == null ? "noch nicht gesucht"
            : AppUpdateAvailable ? $"Version {r.Version} vom {r.Published.LocalDateTime:dd.MM.yyyy} ist verfügbar" : "aktuell";
        AppNotes = AppUpdateAvailable ? r!.Notes?.Trim() ?? "" : "";
        if (r != null) AppUrl = r.Url;
        UpdateBadge();
    }

    private void UpdateBadge() => HasUpdate = AppUpdateAvailable || Cards.Any(c => c.UpdateAvailable);

    [RelayCommand]
    private void CancelWait() => _wait?.Cancel();

    [RelayCommand]
    private async Task UpdateAsync(FirmwareCard? card)
    {
        if (card?.LatestInfo is not { } info || Flashing || !ExperimentalFlashing) return;
        if (Confirm != null && !await Confirm($"{card.Title}: Firmware {info.Version} einspielen?",
                "Experimentell – auf eigene Gefahr. Geht dabei etwas schief, kann der Controller unbrauchbar werden.\n\n" +
                card.HowTo + "\n\nDie Datei wird vom 8BitDo-Server geladen und geprüft. Während des Updates das Kabel nicht ziehen.",
                "Aktualisieren")) return;
        if (BeforeFlash != null && !await BeforeFlash()) { card.Status = "Der Controller ist gerade in Benutzung – später erneut versuchen."; return; }
        Flashing = true;
        card.IsBusy = true;
        card.Progress = 0;
        card.Report = null;
        var before = card.InstalledNumber is { } num ? FirmwareVersion.FromNumber(num) : null;
        bool writing = false;
        try
        {
            card.Status = "Lade Firmware …";
            string path;
            using (var srv = new FirmwareServer()) path = await srv.DownloadAsync(card.Target, info);
            var fw = FirmwareFile.Parse(await File.ReadAllBytesAsync(path), card.Target);
            var progress = new Progress<FlashProgress>(p => { card.Progress = p.Percent; card.Status = $"{p.Percent} % – {p.Step}"; });
            if (card.Target == FirmwareTarget.Pro3)
            {
                card.Status = "Suche Pro 3 am Kabel …";
                var t = await Task.Run(() => Pro3Update.Prepare(fw));
                before = FirmwareVersion.FromNumber((int)Math.Round(t.Before * 100));
                writing = true;
                var res = await Task.Run(() => Pro3Update.Run(t, fw, progress));
                card.Status = $"✅ Fertig: {res.BlocksWritten} Blöcke geschrieben, {res.BlocksSkipped} unverändert. Der Controller startet neu.";
            }
            else
            {
                card.IsWaiting = true;
                card.Status = "Warte auf den Bootloader: Controller aus, L1 + R1 + Start halten, Kabel einstecken …";
                _wait = new CancellationTokenSource();
                EightBitDo.Hid.HidrawInfo? boot;
                try { boot = await UltimateUpdate.WaitForBootloaderAsync(TimeSpan.FromMinutes(2), _wait.Token); }
                catch (OperationCanceledException) { boot = null; }
                finally { card.IsWaiting = false; }
                if (boot == null) { card.Status = "Kein Bootloader erschienen – abgebrochen, nichts geschrieben."; return; }
                card.Status = "Bootloader gefunden, schreibe …";
                writing = true;
                await Task.Run(() => UltimateUpdate.Run(boot, fw, progress));
                InstalledFirmware.ForgetUltimate();
                card.Progress = 100;
                card.Status = $"✅ Firmware {info.Version} eingespielt. Der Controller startet neu.";
                card.JustInstalled = info.Version;
                card.InstalledNumber = FirmwareVersion.ToNumber(info.Version);
                card.Installed = $"{info.Version} (eben installiert)";
                card.Refresh();
                UpdateBadge();
            }
            writing = false;
            card.Status += " Prüfe das Ergebnis …";
            var (outcome, seen) = await VerifyAsync(card.Target, info.Version);
            card.Report = new FlashReport(card.Target, before, info.Version, outcome, seen);
        }
        catch (Exception e)
        {
            card.Status = "❌ " + e.Message;
            // errors before the first write changed nothing on the controller and are not worth a report
            if (writing) card.Report = new FlashReport(card.Target, before, info.Version, FlashOutcome.Failed, Error: e.Message, Percent: card.Progress);
        }
        finally
        {
            card.IsBusy = false;
            Flashing = false;
            AfterFlash?.Invoke();
            await Task.Delay(3000);
            await RefreshInstalledAsync();
        }
    }
}
