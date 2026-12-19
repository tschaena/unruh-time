using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>
/// A horizontal bar of one day: colored blocks for the slices, an hour scale and a "now" marker.
/// Clicking a block raises <see cref="SegmentClicked"/>.
/// </summary>
public sealed class DayTimeline : FrameworkElement
{
    private const double BarTop = 4;
    private const double BarHeight = 28;
    private const double LabelGap = 6;

    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<TimelineSegment>), typeof(DayTimeline),
        new FrameworkPropertyMetadata(Array.Empty<TimelineSegment>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DayStartProperty = DependencyProperty.Register(
        nameof(DayStart), typeof(DateTimeOffset), typeof(DayTimeline),
        new FrameworkPropertyMetadata(default(DateTimeOffset), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty NowProperty = DependencyProperty.Register(
        nameof(Now), typeof(DateTimeOffset?), typeof(DayTimeline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectedSliceIdProperty = DependencyProperty.Register(
        nameof(SelectedSliceId), typeof(long?), typeof(DayTimeline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public DayTimeline()
    {
        Height = BarTop + BarHeight + LabelGap + 16;
        Cursor = Cursors.Arrow;
        ToolTipService.SetInitialShowDelay(this, 200);
    }

    public IReadOnlyList<TimelineSegment> Segments
    {
        get => (IReadOnlyList<TimelineSegment>)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    /// <summary>Local midnight of the day shown.</summary>
    public DateTimeOffset DayStart
    {
        get => (DateTimeOffset)GetValue(DayStartProperty);
        set => SetValue(DayStartProperty, value);
    }

    /// <summary>The current time, if the day shown is today.</summary>
    public DateTimeOffset? Now
    {
        get => (DateTimeOffset?)GetValue(NowProperty);
        set => SetValue(NowProperty, value);
    }

    public long? SelectedSliceId
    {
        get => (long?)GetValue(SelectedSliceIdProperty);
        set => SetValue(SelectedSliceIdProperty, value);
    }

    public event EventHandler<long>? SegmentClicked;

    /// <summary>The visible hours: at least 08:00–18:00, widened to whole hours around the slices.</summary>
    private (double FromHour, double ToHour) Range()
    {
        double from = 8, to = 18;
        foreach (var s in Segments)
        {
            from = Math.Min(from, Math.Floor(Hours(s.Start)));
            to = Math.Max(to, Math.Ceiling(Hours(s.End)));
        }

        if (Now is { } now)
        {
            to = Math.Max(to, Math.Ceiling(Hours(now)));
        }

        return (Math.Max(0, from), Math.Min(24, to));
    }

    private double Hours(DateTimeOffset value) => (value - DayStart).TotalHours;

    private double X(double hour, (double From, double To) range)
        => (hour - range.From) / (range.To - range.From) * ActualWidth;

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 0)
        {
            return;
        }

        var range = Range();
        var track = Brush("ControlAltFillColorSecondaryBrush", Color.FromArgb(0x18, 0x80, 0x80, 0x80));
        var tick = new Pen(Brush("ControlStrokeColorDefaultBrush", Color.FromArgb(0x30, 0x80, 0x80, 0x80)), 1);
        var label = Brush("TextFillColorSecondaryBrush", Colors.Gray);
        var selected = new Pen(Brush("TextFillColorPrimaryBrush", Colors.Black), 2);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        dc.DrawRoundedRectangle(track, null, new Rect(0, BarTop, ActualWidth, BarHeight), 4, 4);

        // hour scale
        var span = range.ToHour - range.FromHour;
        var step = span > 14 ? 2 : 1;
        for (var h = (int)range.FromHour; h <= range.ToHour; h++)
        {
            var x = Math.Round(X(h, range)) + 0.5;
            dc.DrawLine(tick, new Point(x, BarTop), new Point(x, BarTop + BarHeight));
            if (h % step != 0)
            {
                continue;
            }

            var text = new FormattedText($"{h:00}:00", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, label, dpi);
            var tx = Math.Clamp(x - text.Width / 2, 0, ActualWidth - text.Width);
            dc.DrawText(text, new Point(tx, BarTop + BarHeight + LabelGap));
        }

        // slices
        foreach (var s in Segments)
        {
            var x1 = Math.Max(0, X(Hours(s.Start), range));
            var x2 = Math.Min(ActualWidth, X(Hours(s.End), range));
            var width = Math.Max(2, x2 - x1);
            var rect = new Rect(x1, BarTop + 2, width, BarHeight - 4);
            dc.DrawRoundedRectangle(s.Brush, s.SliceId == SelectedSliceId ? selected : null, rect, 3, 3);
        }

        // now marker
        if (Now is { } now && Hours(now) is var nh && nh >= range.FromHour && nh <= range.ToHour)
        {
            var x = X(nh, range);
            var pen = new Pen((Brush)TryFindResource("SystemFillColorCriticalBrush") ?? Brushes.Red, 2);
            dc.DrawLine(pen, new Point(x, BarTop - 3), new Point(x, BarTop + BarHeight + 3));
        }
    }

    private TimelineSegment? HitTest(Point p)
    {
        if (p.Y < BarTop || p.Y > BarTop + BarHeight)
        {
            return null;
        }

        var range = Range();
        return Segments.LastOrDefault(s => p.X >= X(Hours(s.Start), range) - 2 && p.X <= X(Hours(s.End), range) + 2);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = HitTest(e.GetPosition(this));
        Cursor = hit is null ? Cursors.Arrow : Cursors.Hand;
        ToolTip = hit?.Title;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (HitTest(e.GetPosition(this)) is { } hit)
        {
            SegmentClicked?.Invoke(this, hit.SliceId);
            e.Handled = true;
        }
    }

    private Brush Brush(string key, Color fallback) => TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);
}
