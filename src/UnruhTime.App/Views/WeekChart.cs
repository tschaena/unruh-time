using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace UnruhTime.App.Views;

/// <summary>One series of the <see cref="WeekChart"/>: a name, a colour slot and the hours of each week.</summary>
public sealed record WeekSeries(string Name, int Slot, IReadOnlyList<double> Hours);

/// <summary>
/// Grouped bars: hours per week (x) for a few series. Colours come from one fixed categorical order
/// (a series keeps its slot), thin bars with a rounded top end, a faint grid and a tooltip per bar.
/// </summary>
public sealed class WeekChart : FrameworkElement
{
    private const double Left = 44;
    private const double Bottom = 24;
    private const double Top = 8;

    // Categorical slots 1-8, light and dark steps of one validated palette.
    private static readonly string[] Light = ["#257de0", "#f47230", "#00b894", "#f2a600", "#ee7fac", "#008a17", "#6a4ce2", "#ec4647"];
    private static readonly string[] Dark = ["#338ced", "#e76624", "#00a888", "#d28e05", "#e24d8b", "#0aac23", "#9887ef", "#eb6263"];

    public static readonly int SlotCount = Light.Length;

    private IReadOnlyList<string> _weeks = [];
    private IReadOnlyList<WeekSeries> _series = [];

    public WeekChart()
    {
        Height = 220;
        MinWidth = 240;
        Focusable = false;
        SnapsToDevicePixels = true;
    }

    public void SetData(IReadOnlyList<string> weeks, IReadOnlyList<WeekSeries> series)
    {
        _weeks = weeks;
        _series = series;
        ToolTip = null;
        InvalidateVisual();
    }

    /// <summary>The colour of a slot for the current theme (also used by the legend swatches).</summary>
    public static Color SlotColor(FrameworkElement scope, int slot)
    {
        var table = IsDark(scope) ? Dark : Light;
        return (Color)ColorConverter.ConvertFromString(table[Math.Clamp(slot, 0, table.Length - 1)]);
    }

    private static bool IsDark(FrameworkElement scope)
        => scope.TryFindResource("TextFillColorPrimaryBrush") is SolidColorBrush { Color: var c }
           && (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) > 140;

    private (double Max, double Step) Scale()
    {
        var peak = _series.SelectMany(s => s.Hours).DefaultIfEmpty(0).Max();
        if (peak <= 0)
        {
            return (1, 0.5);
        }

        var steps = new[] { 0.5, 1, 2, 5, 10, 20, 50, 100 };
        var step = steps.FirstOrDefault(s => peak / s <= 4, 100);
        return (Math.Ceiling(peak / step) * step, step);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth - Left;
        var height = ActualHeight - Top - Bottom;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var text = TryFindResource("TextFillColorSecondaryBrush") as Brush ?? Brushes.Gray;
        var grid = TryFindResource("ControlStrokeColorDefaultBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80));
        var gridPen = new Pen(grid, 1);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var (max, step) = Scale();

        double Y(double hours) => Top + height - hours / max * height;

        for (var v = 0.0; v <= max + 0.001; v += step)
        {
            var y = Math.Round(Y(v)) + 0.5;
            dc.DrawLine(gridPen, new Point(Left, y), new Point(Left + width, y));
            var label = Label(v.ToString("0.#", CultureInfo.CurrentCulture) + " h", text, dpi, 11);
            dc.DrawText(label, new Point(Left - 6 - label.Width, y - label.Height / 2));
        }

        if (_weeks.Count == 0)
        {
            return;
        }

        var slot = width / _weeks.Count;
        var visible = _series.Count;
        var barGap = 2.0;
        var groupWidth = Math.Min(slot * 0.7, Math.Max(visible, 1) * 22.0);
        var barWidth = Math.Max(2, (groupWidth - barGap * (visible - 1)) / Math.Max(visible, 1));
        var every = (int)Math.Ceiling(60 / slot);

        for (var w = 0; w < _weeks.Count; w++)
        {
            var groupLeft = Left + slot * w + (slot - (barWidth * visible + barGap * Math.Max(visible - 1, 0))) / 2;
            for (var i = 0; i < visible; i++)
            {
                var hours = _series[i].Hours[w];
                var barHeight = hours / max * height;
                if (barHeight < 0.5)
                {
                    continue;
                }

                var brush = new SolidColorBrush(SlotColor(this, _series[i].Slot));
                var x = groupLeft + i * (barWidth + barGap);
                var radius = Math.Min(4, barWidth / 2);
                dc.PushClip(new RectangleGeometry(new Rect(x, Y(hours), barWidth, barHeight)));
                // the rounded end is the data end; the baseline end is pushed out of the clip
                dc.DrawRoundedRectangle(brush, null, new Rect(x, Y(hours), barWidth, barHeight + radius * 2), radius, radius);
                dc.Pop();
            }

            if (w % every == 0)
            {
                var label = Label(_weeks[w], text, dpi, 11);
                dc.DrawText(label, new Point(Left + slot * w + (slot - label.Width) / 2, Top + height + 6));
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        var width = ActualWidth - Left;
        if (_weeks.Count == 0 || width <= 0 || p.X < Left)
        {
            ToolTip = null;
            return;
        }

        var w = (int)((p.X - Left) / (width / _weeks.Count));
        if (w < 0 || w >= _weeks.Count)
        {
            ToolTip = null;
            return;
        }

        var lines = _series.Select(s => $"{s.Name}: {Hm(s.Hours[w])}");
        ToolTip = $"Week of {_weeks[w]}\n" + string.Join("\n", lines);
    }

    private static string Hm(double hours)
    {
        var t = TimeSpan.FromHours(hours);
        return $"{(int)t.TotalHours}:{t.Minutes:00} h";
    }

    private static FormattedText Label(string text, Brush brush, double dpi, double size)
        => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, dpi);
}
