using Avalonia.Data.Converters;
using Avalonia.Media;
using EightBitDo.Devices.Pro3;

namespace EightBitDo.Gui.ViewModels;

public static class Converters
{
    public static readonly IValueConverter BoldIfTrue =
        new FuncValueConverter<bool, FontWeight>(b => b ? FontWeight.Bold : FontWeight.Normal);

    public static readonly IValueConverter FactoryText =
        new FuncValueConverter<bool, string>(on => on ? "Aktiv am Controller" : "nicht änderbar");

    public static readonly IValueConverter TriggerName =
        new FuncValueConverter<Pro3MacroTrigger, string>(MacroEditorViewModel.TriggerName);

    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#3fa9e6"));
    private static readonly IBrush Normal = new SolidColorBrush(Color.Parse("#d0d0d0"));
    private static readonly IBrush Transparent = Brushes.Transparent;

    /// <summary>Badge text colour: blue when the key is remapped.</summary>
    public static readonly IValueConverter ChangedBrush =
        new FuncValueConverter<bool, IBrush>(b => b ? Accent : Normal);

    /// <summary>Selection ring around a controller part.</summary>
    public static readonly IValueConverter SelectedRing =
        new FuncValueConverter<bool, IBrush>(b => b ? Accent : Transparent);

    private static readonly IBrush PillBorder = new SolidColorBrush(Color.Parse("#3b3f47"));
    private static readonly IBrush PillFill = new SolidColorBrush(Color.Parse("#24272c"));
    private static readonly IBrush PillFillChanged = new SolidColorBrush(Color.Parse("#1b3445"));
    private static readonly IBrush Leader = new SolidColorBrush(Color.Parse("#a7acb7"));

    /// <summary>Callout outline: accent when the key is remapped.</summary>
    public static readonly IValueConverter ChangedBorder =
        new FuncValueConverter<bool, IBrush>(b => b ? Accent : PillBorder);

    /// <summary>Callout background: accent-tinted when the key is remapped.</summary>
    public static readonly IValueConverter ChangedFill =
        new FuncValueConverter<bool, IBrush>(b => b ? PillFillChanged : PillFill);

    /// <summary>Leader line from callout to controller part: accent while selected.</summary>
    public static readonly IValueConverter LeaderBrush =
        new FuncValueConverter<bool, IBrush>(b => b ? Accent : Leader);

    public static readonly IValueConverter TriggerBar =
        new FuncValueConverter<int, double>(p => Math.Clamp(p, 0, 100) * 2.2);

    public static readonly IValueConverter StickRadius =
        new FuncValueConverter<int, double>(p => Math.Clamp(p, 0, 100) * 0.9);
}
