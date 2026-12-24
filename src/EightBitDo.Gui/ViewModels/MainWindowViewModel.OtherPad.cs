using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EightBitDo.Devices;
using EightBitDo.Devices.Pro3;
using EightBitDo.Hid;

namespace EightBitDo.Gui.ViewModels;

public sealed record PadProfileText(string Title, string Lines);

/// <summary>Ultimate 2 and arcade controllers: shown and backed up, never written (see <see cref="ReadOnlyPad"/>).</summary>
public partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOtherPad), nameof(OtherPadTitle), nameof(OtherPadInfo), nameof(OtherPadProfiles))]
    [NotifyCanExecuteChangedFor(nameof(SaveOtherPadCommand))]
    private PadSnapshot? _otherPad;

    public bool HasOtherPad => OtherPad != null;

    partial void OnOtherPadChanged(PadSnapshot? value)
    {
        if (value == null || Current?.Kind != PadKind.ReadOnly) return;
        DeviceTitle = value.Model.Name;
        DeviceDetails = "Nur Anzeige – es wird nichts geschrieben";
    }

    public string OtherPadTitle => OtherPad?.Model.Name ?? "";
    public string OtherPadInfo => OtherPad is not { } p ? ""
        : (p.Simulated ? "Beispieldaten, kein echter Controller. " : "")
          + (p.Firmware is { } f ? $"Firmware {f:0.00}. " : "")
          + (p.Problems.Count == 0 ? "" : "Der Speicheraufbau passt nicht wie erwartet, die Anzeige ist wahrscheinlich falsch. ");
    public IReadOnlyList<PadProfileText> OtherPadProfiles => OtherPad is not { } p ? []
        : Enumerable.Range(0, Pro3Layout.ProfileCount).Select(i => new PadProfileText(
            p.Config.GetProfile(i) is { Name.Length: > 0 } prof ? $"Profil {i + 1}: {prof.Name}" : $"Profil {i + 1}",
            string.Join("\n", PadModel.Describe(p.Config, i)))).ToList();

    /// <summary>EIGHTBITDO_DEMO_PAD=1: made-up pad instead of real devices, to look at this page without the hardware.</summary>
    private static readonly bool DemoPad = Environment.GetEnvironmentVariable("EIGHTBITDO_DEMO_PAD") == "1";

    private static List<ConnectedPad> DemoPads()
    {
        static HidrawInfo Hid(ushort pid, string name) => new("/demo/" + name, 0x2DC8, pid, name, []);
        return ConnectedPad.List([Hid(0x6012, "Ultimate 2"), Hid(0x3109, "Ultimate Wireless Controller")], false, [new XboxModePad("", "SF30 Pro")]);
    }

    private string? _otherPath;
    private DateTime _otherRetry;
    private bool _otherReading;

    /// <summary>Runs on every hotplug tick; a receiver whose pad is still off is asked again every 10 s.</summary>
    private void RefreshOtherPad()
    {
        if (DemoPad) { OtherPad = Current?.Kind == PadKind.ReadOnly ? OtherPad ?? ReadOnlyPad.Demo() : null; return; }
        if (_otherReading) return;
        var info = Current?.Kind == PadKind.ReadOnly ? Current.Hid : null;
        if (info?.DevicePath != _otherPath) { OtherPad = null; _otherPath = info?.DevicePath; _otherRetry = default; }
        if (info == null || OtherPad != null || DateTime.UtcNow < _otherRetry) return;
        _otherRetry = DateTime.UtcNow.AddSeconds(10);
        _ = ReadOtherPadAsync(info);
    }

    private async Task ReadOtherPadAsync(HidrawInfo info)
    {
        _otherReading = true;
        // the user may have opened another controller while this one was still answering
        bool StillOpen() => Current is { Kind: PadKind.ReadOnly, Hid: { } h } && Pro3Update.IsSamePad(h, info);
        try
        {
            var pad = await Task.Run(() => ReadOnlyPad.Read(info));
            if (_otherPath != info.DevicePath || !StillOpen()) return;
            OtherPad = pad;
            Status = pad == null ? "8BitDo-Gerät gefunden, aber kein bekannter Controller – ist er eingeschaltet?" : $"{pad.Model.Name} gelesen (nur Anzeige)";
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException)
        {
            if (StillOpen()) Status = "Fehler: " + e.Message;
        }
        finally { _otherReading = false; }
    }

    private bool CanSaveOtherPad() => OtherPad is { Simulated: false };

    [RelayCommand(CanExecute = nameof(CanSaveOtherPad))]
    private void SaveOtherPad()
    {
        try { Status = $"Gesichert: {OtherPad!.Save()}"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status = "Fehler: " + e.Message; }
    }

    /// <summary>Reads everything the diagnostic file needs; null when it failed (reason in the status bar).</summary>
    public async Task<Diagnostics?> CollectDiagnosticsAsync()
    {
        Diagnostics? result = null;
        await RunAsync("Sammle Diagnose-Daten (nur lesen) …", () => Diagnostics.Collect(), d =>
        {
            result = d;
            return d.Devices.Count == 0 ? "Kein 8BitDo-Gerät gefunden – Controller anschließen und einschalten" : "Diagnose-Daten gelesen";
        });
        return result is { Devices.Count: > 0 } ? result : null;
    }
}
