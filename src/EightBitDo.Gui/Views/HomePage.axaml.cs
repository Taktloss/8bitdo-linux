using Avalonia.Controls;
using Avalonia.Interactivity;

namespace EightBitDo.Gui.Views;

public partial class HomePage : UserControl
{
    public HomePage() => InitializeComponent();

    private void OnDiagnose(object? sender, RoutedEventArgs e) => (TopLevel.GetTopLevel(this) as MainWindow)?.OnDiagnose(sender, e);
}
