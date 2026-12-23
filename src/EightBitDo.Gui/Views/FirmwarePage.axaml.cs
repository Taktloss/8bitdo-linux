using Avalonia.Controls;

namespace EightBitDo.Gui.Views;

public partial class FirmwarePage : UserControl
{
    public FirmwarePage() => InitializeComponent();

    private async void OpenRelease(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is EightBitDo.Gui.ViewModels.FirmwareViewModel vm && TopLevel.GetTopLevel(this) is { } top)
            await top.Launcher.LaunchUriAsync(new System.Uri(vm.AppUrl));
    }
}
