using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace EightBitDo.Gui.Views;

/// <summary>Shared palette for the hand-drawn visualisations (matches the tokens in App.axaml).</summary>
internal static class Ink
{
    public static readonly Color Accent = Color.Parse("#3fa9e6");
    public static readonly IBrush AccentBrush = new SolidColorBrush(Accent);
    public static readonly IBrush AccentFill = new SolidColorBrush(Color.FromArgb(0x30, 0x3f, 0xa9, 0xe6));
    public static readonly IBrush AccentFillStrong = new SolidColorBrush(Color.FromArgb(0x55, 0x3f, 0xa9, 0xe6));
    public static readonly IBrush Ring = new SolidColorBrush(Color.Parse("#3a4049"));
    public static readonly IBrush Grid = new SolidColorBrush(Color.Parse("#2a2f36"));
    public static readonly IBrush Hole = new SolidColorBrush(Color.Parse("#121418"));
    public static readonly IBrush Faint = new SolidColorBrush(Color.Parse("#5f6670"));
    public static readonly IBrush Dim = new SolidColorBrush(Color.Parse("#8c939d"));
    public static readonly IBrush Off = new SolidColorBrush(Color.Parse("#2c3138"));
    public static readonly Color Live = Color.Parse("#3ddc97");
    public static readonly IBrush LiveBrush = new SolidColorBrush(Live);
    public static readonly IBrush LiveSoft = new SolidColorBrush(Color.FromArgb(0x40, 0x3d, 0xdc, 0x97));
    public static readonly Typeface Face = new(FontFamily.Default);

    public static FormattedText Text(string s, double size, IBrush brush, FontWeight weight = FontWeight.Normal) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, weight), size, brush);
}

/// <summary>Top view of a stick's travel: outer ring = 100 %, blue disc = range, dark core = deadzone.</summary>
public class StickDiagram : Control
{
    public static readonly StyledProperty<int> DeadzoneProperty = AvaloniaProperty.Register<StickDiagram, int>(nameof(Deadzone));
    public static readonly StyledProperty<int> RangeProperty = AvaloniaProperty.Register<StickDiagram, int>(nameof(Range), 100);
    public static readonly StyledProperty<bool> InvertXProperty = AvaloniaProperty.Register<StickDiagram, bool>(nameof(InvertX));
    public static readonly StyledProperty<bool> InvertYProperty = AvaloniaProperty.Register<StickDiagram, bool>(nameof(InvertY));
    public static readonly StyledProperty<bool> LiveProperty = AvaloniaProperty.Register<StickDiagram, bool>(nameof(Live));
    public static readonly StyledProperty<double> LiveXProperty = AvaloniaProperty.Register<StickDiagram, double>(nameof(LiveX));
    public static readonly StyledProperty<double> LiveYProperty = AvaloniaProperty.Register<StickDiagram, double>(nameof(LiveY));
    /// <summary>true: LiveX/Y are what the game receives (after deadzone); false: raw stick position.</summary>
    public static readonly StyledProperty<bool> LiveIsOutputProperty = AvaloniaProperty.Register<StickDiagram, bool>(nameof(LiveIsOutput));

    static StickDiagram() =>
        AffectsRender<StickDiagram>(DeadzoneProperty, RangeProperty, InvertXProperty, InvertYProperty,
                                    LiveProperty, LiveXProperty, LiveYProperty, LiveIsOutputProperty);

    public bool Live { get => GetValue(LiveProperty); set => SetValue(LiveProperty, value); }
    public double LiveX { get => GetValue(LiveXProperty); set => SetValue(LiveXProperty, value); }
    public double LiveY { get => GetValue(LiveYProperty); set => SetValue(LiveYProperty, value); }
    public bool LiveIsOutput { get => GetValue(LiveIsOutputProperty); set => SetValue(LiveIsOutputProperty, value); }

    public int Deadzone { get => GetValue(DeadzoneProperty); set => SetValue(DeadzoneProperty, value); }
    public int Range { get => GetValue(RangeProperty); set => SetValue(RangeProperty, value); }
    public bool InvertX { get => GetValue(InvertXProperty); set => SetValue(InvertXProperty, value); }
    public bool InvertY { get => GetValue(InvertYProperty); set => SetValue(InvertYProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0) return;
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var r = size / 2 - 16;                       // leave room for the axis labels
        var dashed = new Pen(Ink.Grid, 1, new DashStyle([3, 4], 0));

        // grid: quarter rings and crosshair
        foreach (var f in new[] { 0.25, 0.5, 0.75 }) ctx.DrawEllipse(null, dashed, c, r * f, r * f);
        ctx.DrawLine(new Pen(Ink.Grid, 1), new Point(c.X - r, c.Y), new Point(c.X + r, c.Y));
        ctx.DrawLine(new Pen(Ink.Grid, 1), new Point(c.X, c.Y - r), new Point(c.X, c.Y + r));

        // range disc
        var rr = r * Math.Clamp(Range, 0, 100) / 100.0;
        ctx.DrawEllipse(Ink.AccentFill, new Pen(Ink.AccentBrush, 1.5), c, rr, rr);

        // deadzone core
        var dr = r * Math.Clamp(Deadzone, 0, 100) / 100.0;
        if (dr > 0.5) ctx.DrawEllipse(Ink.Hole, new Pen(Ink.Faint, 1, new DashStyle([2, 3], 0)), c, dr, dr);

        // outer limit
        ctx.DrawEllipse(null, new Pen(Ink.Ring, 2), c, r, r);

        // stick cap / live position
        if (!Live) ctx.DrawEllipse(Ink.AccentBrush, null, c, 4, 4);
        else
        {
            var lx = Math.Clamp(LiveX, -1, 1);
            var ly = Math.Clamp(LiveY, -1, 1);
            var p = new Point(c.X + r * lx, c.Y + r * ly);
            var mag = Math.Min(1, Math.Sqrt(lx * lx + ly * ly));
            // raw view: inside the deadzone the game gets nothing → grey dot
            bool dead = !LiveIsOutput && mag * 100 < Deadzone;
            ctx.DrawLine(new Pen(dead ? Ink.Faint : Ink.LiveBrush, 1.5), c, p);
            ctx.DrawEllipse(dead ? Ink.Off : Ink.LiveSoft, null, p, 11, 11);
            ctx.DrawEllipse(dead ? Ink.Dim : Ink.LiveBrush, new Pen(Ink.Hole, 1.5), p, 6, 6);
            var t = Ink.Text($"{mag * 100:0} %", 11, dead ? Ink.Faint : Ink.LiveBrush, FontWeight.SemiBold);
            ctx.DrawText(t, new Point(c.X - r, c.Y + r - t.Height + 2));
        }

        // axis labels show inversion
        var x = Ink.Text(InvertX ? "−X" : "+X", 11, InvertX ? Ink.AccentBrush : Ink.Faint, FontWeight.SemiBold);
        var y = Ink.Text(InvertY ? "−Y" : "+Y", 11, InvertY ? Ink.AccentBrush : Ink.Faint, FontWeight.SemiBold);
        ctx.DrawText(x, new Point(c.X + r + 3, c.Y - x.Height - 1));
        ctx.DrawText(y, new Point(c.X + 4, c.Y - r - y.Height - 1));
    }
}

/// <summary>Trigger response: output (y) over press travel (x); flat until Start, full at End.</summary>
public class TriggerCurve : Control
{
    public static readonly StyledProperty<int> StartProperty = AvaloniaProperty.Register<TriggerCurve, int>(nameof(Start));
    public static readonly StyledProperty<int> EndProperty = AvaloniaProperty.Register<TriggerCurve, int>(nameof(End), 100);
    public static readonly StyledProperty<bool> LiveProperty = AvaloniaProperty.Register<TriggerCurve, bool>(nameof(Live));
    /// <summary>0..1: raw press travel, or (with LiveIsOutput) the value the game receives.</summary>
    public static readonly StyledProperty<double> LiveValueProperty = AvaloniaProperty.Register<TriggerCurve, double>(nameof(LiveValue));
    public static readonly StyledProperty<bool> LiveIsOutputProperty = AvaloniaProperty.Register<TriggerCurve, bool>(nameof(LiveIsOutput));

    static TriggerCurve() => AffectsRender<TriggerCurve>(StartProperty, EndProperty, LiveProperty, LiveValueProperty, LiveIsOutputProperty);

    public bool Live { get => GetValue(LiveProperty); set => SetValue(LiveProperty, value); }
    public double LiveValue { get => GetValue(LiveValueProperty); set => SetValue(LiveValueProperty, value); }
    public bool LiveIsOutput { get => GetValue(LiveIsOutputProperty); set => SetValue(LiveIsOutputProperty, value); }

    public int Start { get => GetValue(StartProperty); set => SetValue(StartProperty, value); }
    public int End { get => GetValue(EndProperty); set => SetValue(EndProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        const double padL = 4, padB = 18, padT = 6, padR = 6;
        var w = Bounds.Width - padL - padR;
        var h = Bounds.Height - padT - padB;
        if (w <= 0 || h <= 0) return;
        // keep 100 % output a little below the frame so the plateau reads as a line, not a border
        Point P(double tx, double ty) => new(padL + w * tx, padT + h * (1 - ty * 0.86) - h * 0.04);

        // frame + grid
        var grid = new Pen(Ink.Grid, 1);
        for (int i = 1; i < 4; i++)
            ctx.DrawLine(grid, new Point(padL + w * i / 4, padT), new Point(padL + w * i / 4, padT + h));
        foreach (var ty in new[] { 0.5, 1.0 })
            ctx.DrawLine(grid, P(0, ty), P(1, ty));
        ctx.DrawRectangle(null, new Pen(Ink.Ring, 1), new Rect(padL, padT, w, h), 4, 4);

        var s = Math.Clamp(Start, 0, 100) / 100.0;
        var e = Math.Clamp(End, 0, 100) / 100.0;
        if (e < s) e = s;

        // area under the curve
        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(P(s, 0), true);
            g.LineTo(P(e, 1)); g.LineTo(P(1, 1)); g.LineTo(P(1, 0));
            g.EndFigure(true);
        }
        ctx.DrawGeometry(Ink.AccentFill, null, area);

        // the curve
        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(P(0, 0), false);
            g.LineTo(P(s, 0)); g.LineTo(P(e, 1)); g.LineTo(P(1, 1));
            g.EndFigure(false);
        }
        ctx.DrawGeometry(null, new Pen(Ink.AccentBrush, 2.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), line);

        // handles at start / full
        ctx.DrawEllipse(Ink.Hole, new Pen(Ink.AccentBrush, 2), P(s, 0), 4.5, 4.5);
        ctx.DrawEllipse(Ink.AccentBrush, null, P(e, 1), 4.5, 4.5);

        if (Live)
        {
            var v = Math.Clamp(LiveValue, 0, 1);
            var pen = new Pen(Ink.LiveBrush, 1.5, new DashStyle([3, 3], 0));
            if (LiveIsOutput)
            {
                // what the game receives: a level line
                ctx.DrawLine(pen, P(0, v), P(1, v));
                var t = Ink.Text($"Ausgabe {v * 100:0} %", 11, Ink.LiveBrush, FontWeight.SemiBold);
                ctx.DrawText(t, new Point(padL + 6, Math.Max(padT, P(0, v).Y - t.Height - 2)));
            }
            else
            {
                // raw travel: vertical marker, and the resulting output on the curve
                double o = v <= s ? 0 : v >= e ? 1 : (v - s) / Math.Max(1e-6, e - s);
                ctx.DrawLine(pen, new Point(P(v, 0).X, padT), new Point(P(v, 0).X, padT + h));
                ctx.DrawEllipse(Ink.LiveBrush, new Pen(Ink.Hole, 1.5), P(v, o), 6, 6);
                var t = Ink.Text($"Weg {v * 100:0} % → {o * 100:0} %", 11, Ink.LiveBrush, FontWeight.SemiBold);
                var tx = Math.Clamp(P(v, 0).X + 6, padL + 4, padL + w - t.Width - 4);
                ctx.DrawText(t, new Point(tx, padT + 4));
            }
        }

        // x-axis caption
        var a = Ink.Text("0 %", 11, Ink.Faint);
        var b = Ink.Text("Druckweg", 11, Ink.Faint);
        var z = Ink.Text("100 %", 11, Ink.Faint);
        var by = padT + h + 3;
        ctx.DrawText(a, new Point(padL, by));
        ctx.DrawText(b, new Point(padL + (w - b.Width) / 2, by));
        ctx.DrawText(z, new Point(padL + w - z.Width, by));
    }
}

/// <summary>Five rising bars for a 0–5 level.</summary>
public class LevelMeter : Control
{
    public static readonly StyledProperty<int> LevelProperty = AvaloniaProperty.Register<LevelMeter, int>(nameof(Level));
    public static readonly StyledProperty<int> MaximumProperty = AvaloniaProperty.Register<LevelMeter, int>(nameof(Maximum), 5);

    static LevelMeter() => AffectsRender<LevelMeter>(LevelProperty, MaximumProperty);

    public int Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public int Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var n = Math.Max(1, Maximum);
        var gap = Math.Max(4, Bounds.Width * 0.025);
        var bw = (Bounds.Width - gap * (n - 1)) / n;
        if (bw <= 0) return;
        for (int i = 0; i < n; i++)
        {
            var hh = Bounds.Height * (0.2 + 0.8 * (i + 1) / n);
            var rect = new Rect(i * (bw + gap), Bounds.Height - hh, bw, hh);
            ctx.DrawRectangle(i < Level ? Ink.AccentBrush : Ink.Off, null, rect, 3, 3);
        }
    }
}
