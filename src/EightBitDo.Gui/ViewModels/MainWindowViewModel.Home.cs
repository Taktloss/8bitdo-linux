using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EightBitDo.Devices;

namespace EightBitDo.Gui.ViewModels;

/// <summary>A controller in the start menu, with the user's own photo if there is one.</summary>
public sealed record PadCard(ConnectedPad Pad)
{
    public Bitmap? Photo => Pad.Kind switch
    {
        PadKind.Pro3 => Skins.FrontPhoto,
        PadKind.UltimateConfig or PadKind.UltimateGamepad => Skins.UltimateFrontPhoto,
        PadKind.XboxMode when Pad.Title.StartsWith("SF30 Pro", StringComparison.OrdinalIgnoreCase) => Skins.Sf30ProPhoto,
        _ => null,
    };
    public bool HasPhoto => Photo != null;
}

/// <summary>Start menu: all connected controllers, one of them open, and the way back.</summary>
public partial class MainWindowViewModel
{
    private readonly PadChooser _chooser = new();
    private List<ConnectedPad> _found = [];

    public PadTestViewModel PadTest { get; } = new();

    /// <summary>Controllers that can be opened.</summary>
    public ObservableCollection<PadCard> Pads { get; } = [];
    /// <summary>Seen, but nothing to open (e.g. the Ultimate's dock).</summary>
    public ObservableCollection<PadCard> OtherDevices { get; } = [];

    /// <summary>The open controller; null = start menu.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnected), nameof(ShowMain), nameof(ShowHome), nameof(ShowPadTest), nameof(ShowProfiles), nameof(ShowEditor), nameof(CanReread))]
    private ConnectedPad? _current;

    public bool IsConnected => Current != null;
    public bool ShowHome => !ShowFirmware && Current == null;
    public bool ShowPadTest => !ShowFirmware && Current?.Kind == PadKind.XboxMode;
    public bool ShowMain => !ShowFirmware && Current != null && !ShowPadTest;
    public bool ShowProfiles => Current?.IsConfigurable == true;
    /// <summary>The open controller is the one whose profiles are loaded (they stay loaded while another page is shown).</summary>
    public bool ShowEditor => Loaded && Current?.Hid is { } h && SelectedDevice is { } sel && Pro3Update.IsSamePad(h, sel);

    public bool CanReread => ShowProfiles && Current?.Kind != PadKind.UltimateGamepad;

    public bool HasPads => Pads.Count > 0;
    public bool HasOtherDevices => OtherDevices.Count > 0;
    public string HomeTitle => HasPads ? "Controller auswählen" : "Kein Controller verbunden";
    public string HomeText => HasPads
        ? "Neue Controller erscheinen hier von selbst."
        : "Pro 3: Receiver einstecken, Controller einschalten. Ultimate: per USB-Kabel anschließen. SF30 Pro: mit START+X einschalten und per USB-Kabel anschließen.";

    /// <summary>The slide-in menu on the left; closes after every choice or a click next to it.</summary>
    [ObservableProperty] private bool _menuOpen;

    [RelayCommand] private void ToggleMenu() => MenuOpen = !MenuOpen;
    [RelayCommand] private void OpenFirmware() { MenuOpen = false; ShowFirmware = true; }

    /// <summary>Asks before unsaved changes get lost: title, text, yes button.</summary>
    public Func<string, string, string, Task<bool>>? Confirm { get; set; }

    private string _configDetails = "";

    /// <summary>Runs on every hotplug tick.</summary>
    private void ShowPads(List<ConnectedPad> found)
    {
        if (found.Count != _found.Count || !found.Zip(_found).All(p => p.First.SameAs(p.Second)))
        {
            Pads.Clear();
            OtherDevices.Clear();
            foreach (var p in found) (p.CanOpen ? Pads : OtherDevices).Add(new PadCard(p));
            foreach (var n in new[] { nameof(HasPads), nameof(HasOtherDevices), nameof(HomeTitle), nameof(HomeText) })
                OnPropertyChanged(n);
        }
        _found = found;
        _chooser.Update(found, DateTime.UtcNow);
        // unsaved changes wait for a controller that is gone: do not open another one over them without asking
        if (_chooser.Current is { Hid: { } next, IsConfigurable: true } && SelectedDevice == null && HasUnsaved && Identity(next) != _editorsOf)
            _chooser.Open(null);
        Current = _chooser.Current;
        PadTest.ResumeAfterError();
        if (Current == null && Status.StartsWith("Suche", StringComparison.Ordinal)) Status = HasPads ? "Bereit" : "Kein 8BitDo-Controller gefunden";
    }

    private static string PadIdentity(ConnectedPad p) => p.Hid is { } h ? Identity(h) : UltimateIdentity;

    private bool CanSwitch() => !Busy;

    [RelayCommand(CanExecute = nameof(CanSwitch))]
    private async Task OpenPadAsync(PadCard card)
    {
        var pad = card.Pad;
        MenuOpen = false;
        if (pad.SameAs(Current)) { ShowFirmware = false; return; }
        bool replaces = pad.IsConfigurable && SelectedDevice != null && pad.Path != SelectedDevice.DevicePath;
        if (HasUnsaved && (replaces || SelectedDevice == null && pad is { Hid: not null, IsConfigurable: true }))
        {
            if (!await MayReplaceEditorsAsync(pad.Title, PadIdentity(pad))) return;
            if (Busy || !_found.Any(p => p.SameAs(pad))) return;   // changed while the question was open
        }
        if (IsLiveTest) await StopLiveTestAsync();   // an Ultimate goes back into config mode first
        if (replaces) SelectedDevice = null;
        ShowFirmware = false;
        _chooser.Open(pad);
        Current = pad;
    }

    [RelayCommand(CanExecute = nameof(CanSwitch))]
    private void GoHome()
    {
        MenuOpen = false;
        ShowFirmware = false;
        _chooser.Open(null);
        Current = null;
        Status = SelectedDevice != null && Profiles.FirstOrDefault(p => p.IsDirty) is { } dirty
            ? $"{dirty.Number} hat ungespeicherte Änderungen – sie bleiben erhalten, bis du einen anderen Controller einstellst"
            : IsUltimate ? "Der Ultimate bleibt im Einstellungsmodus, bis du ihn freigibst oder das Programm schließt" : "Bereit";
    }

    partial void OnCurrentChanged(ConnectedPad? oldValue, ConnectedPad? newValue)
    {
        var value = newValue;
        if (IsLiveTest && (!ShowMain || oldValue?.Key != value?.Key)) StopLiveTest();
        UltimateWaiting = value?.Kind == PadKind.UltimateGamepad;
        PadTest.Pad = value?.Xbox;
        PadTest.SetActive(ShowPadTest);
        RefreshOtherPad();
        if (value == null) return;

        DeviceTitle = value.Title;
        DeviceDetails = value.Detail;
        switch (value.Kind)
        {
            case PadKind.UltimateGamepad:
                Status = "„Ultimate einstellen“ schaltet ihn in den Einstellungsmodus";
                break;
            case PadKind.XboxMode:
                DeviceDetails = "Nur Tastentest – einstellen lässt sich dieser Controller nicht";
                Status = $"{value.Title} am Kabel erkannt";
                if (DemoPad) PadTest.ShowDemo();
                break;
            case PadKind.ReadOnly:
                Status = DemoPad ? "Beispieldaten – echte Geräte werden nicht angesprochen" : "Lese Controller …";
                break;
            default:
                if (SelectedDevice is not { } sel || !Pro3Update.IsSamePad(value.Hid!, sel)) SelectedDevice = value.Hid;   // reads it
                else if (Loaded)
                {
                    DeviceTitle = Title(SelectedDevice!);
                    DeviceDetails = _configDetails;
                    Status = $"{DeviceTitle} geöffnet";
                    AutoStartLive();
                }
                else if (!Busy) _ = ReadAsync(p => !p.IsDirty);
                break;
        }
    }
}
