using Avalonia;
using Avalonia.Controls;

namespace EightBitDo.Gui.Views;

/// <summary>Attached property: keeps a ScrollViewer scrolled to the end while true (e.g. during a recording).</summary>
public static class AutoScroll
{
    public static readonly AttachedProperty<bool> ToEndProperty =
        AvaloniaProperty.RegisterAttached<ScrollViewer, bool>("ToEnd", typeof(AutoScroll));

    static AutoScroll()
    {
        ToEndProperty.Changed.AddClassHandler<ScrollViewer>((sv, e) =>
        {
            sv.ScrollChanged -= OnScrollChanged;
            if (e.NewValue is true)
            {
                sv.ScrollChanged += OnScrollChanged;
                sv.ScrollToEnd();
            }
        });
    }

    private static void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (sender is ScrollViewer sv && (e.ExtentDelta.Y != 0 || e.ExtentDelta.X != 0)) sv.ScrollToEnd();
    }

    public static bool GetToEnd(ScrollViewer sv) => sv.GetValue(ToEndProperty);
    public static void SetToEnd(ScrollViewer sv, bool value) => sv.SetValue(ToEndProperty, value);
}
