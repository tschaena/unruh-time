using System.Windows;
using System.Windows.Media;

namespace UnruhTime.App.Views;

/// <summary>
/// Actual vs. planned as a bar: the actual time as a filled bar (red beyond the plan), the planned
/// time as a marker. All bars of a report share one scale.
/// </summary>
public sealed class PlanBar : FrameworkElement
{
    public static readonly DependencyProperty PlannedProperty = Register(nameof(Planned));
    public static readonly DependencyProperty ActualProperty = Register(nameof(Actual));
    public static readonly DependencyProperty ScaleProperty = Register(nameof(Scale));

    public static readonly DependencyProperty HasPlanProperty = DependencyProperty.Register(
        nameof(HasPlan), typeof(bool), typeof(PlanBar), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public PlanBar()
    {
        Height = 10;
    }

    public double Planned { get => (double)GetValue(PlannedProperty); set => SetValue(PlannedProperty, value); }

    public double Actual { get => (double)GetValue(ActualProperty); set => SetValue(ActualProperty, value); }

    public double Scale { get => (double)GetValue(ScaleProperty); set => SetValue(ScaleProperty, value); }

    public bool HasPlan { get => (bool)GetValue(HasPlanProperty); set => SetValue(HasPlanProperty, value); }

    private static DependencyProperty Register(string name) => DependencyProperty.Register(
        name, typeof(double), typeof(PlanBar), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || Scale <= 0)
        {
            return;
        }

        var track = TryFindResource("ControlAltFillColorSecondaryBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0x80, 0x80, 0x80));
        var accent = TryFindResource("AccentFillColorDefaultBrush") as Brush ?? Brushes.SteelBlue;
        var over = TryFindResource("SystemFillColorCriticalBrush") as Brush ?? Brushes.IndianRed;
        var neutral = TryFindResource("TextFillColorTertiaryBrush") as Brush ?? Brushes.Gray;
        var marker = TryFindResource("TextFillColorPrimaryBrush") as Brush ?? Brushes.Black;

        double X(double hours) => Math.Clamp(hours / Scale, 0, 1) * width;

        dc.DrawRoundedRectangle(track, null, new Rect(0, 0, width, height), height / 2, height / 2);

        var actual = X(Actual);
        if (!HasPlan)
        {
            Fill(dc, neutral, 0, actual, height);
            return;
        }

        var planned = X(Planned);
        Fill(dc, accent, 0, Math.Min(actual, planned), height);
        if (actual > planned)
        {
            Fill(dc, over, planned, actual, height);
        }

        dc.DrawRectangle(marker, null, new Rect(Math.Clamp(planned - 1, 0, width - 2), -2, 2, height + 4));
    }

    private static void Fill(DrawingContext dc, Brush brush, double from, double to, double height)
    {
        if (to - from >= 0.5)
        {
            dc.DrawRoundedRectangle(brush, null, new Rect(from, 0, to - from, height), height / 2, height / 2);
        }
    }
}
