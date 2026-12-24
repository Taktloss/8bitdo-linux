using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EightBitDo.Hid;

namespace EightBitDo.Gui.ViewModels;

/// <summary>Button test page for 8BitDo pads in Xbox mode; works next to a connected Pro 3 / Ultimate.</summary>
public partial class MainWindowViewModel
{
    public PadTestViewModel PadTest { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMain))]
    private bool _showPadTest;

    public bool ShowMain => !ShowFirmware && !ShowPadTest;

    [RelayCommand] private void OpenPadTest() => ShowPadTest = true;

    partial void OnShowPadTestChanged(bool value)
    {
        PadTest.SetActive(value);
        if (value)
        {
            ShowFirmware = false;
            if (IsLiveTest) StopLiveTest();
        }
        else if (ShowMain) AutoStartLive();
    }

    /// <summary>Runs on every hotplug tick after the configurable controllers have been looked up.</summary>
    private void RefreshPadTest()
    {
        var pad = XboxModePad.Find();
        bool changed = pad != PadTest.Pad, alone = SelectedDevice == null && OtherPad == null && !UltimateWaiting;
        if (changed)
        {
            PadTest.Pad = pad;
            OnPropertyChanged(nameof(IsConnected));
            if (pad == null) ShowPadTest = false;
            else if (alone && !ShowFirmware) ShowPadTest = true;   // nothing else to show
        }
        if (!alone) return;
        if (pad != null)
        {
            DeviceTitle = pad.Name;
            DeviceDetails = "Nur Tastentest – einstellen lässt sich dieser Controller nicht";
            if (changed) Status = $"{pad.Name} am Kabel erkannt";
        }
        else if (changed)
        {
            DeviceTitle = "Kein Controller verbunden";
            DeviceDetails = "Pro 3: Receiver einstecken, Pad an · Ultimate: per USB-Kabel anschließen";
            Status = "Controller getrennt";
        }
    }
}
