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
    [NotifyPropertyChangedFor(nameof(HasOtherPad), nameof(IsConnected), nameof(OtherPadTitle), nameof(OtherPadInfo), nameof(OtherPadProfiles))]
    [NotifyCanExecuteChangedFor(nameof(SaveOtherPadCommand))]
    private PadSnapshot? _otherPad;

    public bool HasOtherPad => OtherPad != null;
    public bool IsConnected => HasDevice || HasOtherPad || PadTest.HasPad;

    partial void OnOtherPadChanged(PadSnapshot? value)
    {
        if (SelectedDevice != null) return;
        DeviceTitle = value?.Model.Name ?? "Kein Controller verbunden";
        DeviceDetails = value != null ? "Nur Anzeige – es wird nichts geschrieben" : "Pro 3: Receiver einstecken, Pad an · Ultimate: per USB-Kabel anschließen";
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

    private void ShowDemoPad()
    {
        if (OtherPad != null) return;
        OtherPad = ReadOnlyPad.Demo();
        PadTest.ShowDemo();
        Status = "Beispieldaten – echte Geräte werden nicht angesprochen";
    }

    private string? _otherPath;
    private DateTime _otherRetry;
    private bool _otherReading;

    /// <summary>Runs on every hotplug tick; a receiver whose pad is still off is asked again every 10 s.</summary>
    private void RefreshOtherPad(bool mainDevice)
    {
        if (_otherReading) return;
        var info = mainDevice ? null : ReadOnlyPad.Candidates().FirstOrDefault();
        if (info?.DevicePath != _otherPath) { OtherPad = null; _otherPath = info?.DevicePath; _otherRetry = default; }
        if (info == null || OtherPad != null || DateTime.UtcNow < _otherRetry) return;
        _otherRetry = DateTime.UtcNow.AddSeconds(10);
        _ = ReadOtherPadAsync(info);
    }

    private async Task ReadOtherPadAsync(HidrawInfo info)
    {
        _otherReading = true;
        try
        {
            var pad = await Task.Run(() => ReadOnlyPad.Read(info));
            if (_otherPath != info.DevicePath) return;
            OtherPad = pad;
            Status = pad == null ? "8BitDo-Gerät gefunden, aber kein bekannter Controller – ist er eingeschaltet?" : $"{pad.Model.Name} gelesen (nur Anzeige)";
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException)
        {
            Status = "Fehler: " + e.Message;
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
