using Avalonia.Data.Converters;

namespace EightBitDo.Gui.ViewModels;

public static class LiveConverters
{
    /// <summary>Stick axis -1..1 → Canvas offset inside a 48 px circle (dot 10 px).</summary>
    public static readonly IValueConverter StickPos = new FuncValueConverter<double, double>(v => 19 + v * 19);

    /// <summary>Trigger 0..1 → bar height in a 48 px track.</summary>
    public static readonly IValueConverter TriggerHeight = new FuncValueConverter<double, double>(v => Math.Clamp(v, 0, 1) * 48);
}
