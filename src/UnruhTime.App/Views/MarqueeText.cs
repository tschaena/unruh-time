using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Controls;
using System.Windows.Media;

namespace UnruhTime.App.Views;

/// <summary>
/// One line of text. If it does not fit into the available width, the whole text runs through slowly like
/// a ticker (after a short pause at the start); otherwise it just stands still. Font and colour are taken
/// from the surrounding like in any text block.
/// </summary>
public sealed class MarqueeText : Decorator
{
    /// <summary>Scroll speed in device-independent pixels per second.</summary>
    private const double Speed = 35;

    /// <summary>Distance between the end of the text and its repetition.</summary>
    private const double Gap = 48;

    /// <summary>Standing time at the start of every round.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(2.5);

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(MarqueeText),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsMeasure, (d, _) => ((MarqueeText)d).TextChanged()));

    private readonly TextBlock _first = new() { TextWrapping = TextWrapping.NoWrap };
    private readonly TextBlock _second = new() { TextWrapping = TextWrapping.NoWrap, Visibility = Visibility.Collapsed };
    private readonly TranslateTransform _shift = new();
    private double _scrollWidth;

    public MarqueeText()
    {
        ClipToBounds = true;
        _second.Margin = new Thickness(Gap, 0, 0, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal, RenderTransform = _shift };
        row.Children.Add(_first);
        row.Children.Add(_second);
        Child = row;
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private void TextChanged()
    {
        _first.Text = _second.Text = Text;
        StopScrolling();
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size constraint)
    {
        Child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return new Size(Math.Min(_first.DesiredSize.Width, constraint.Width), _first.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var overflows = _first.DesiredSize.Width > arrangeSize.Width + 0.5;
        var wanted = overflows ? Visibility.Visible : Visibility.Collapsed;
        if (_second.Visibility != wanted)
        {
            _second.Visibility = wanted;
            Child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }

        Child.Arrange(new Rect(0, 0, Child.DesiredSize.Width, arrangeSize.Height));

        var width = overflows ? _first.DesiredSize.Width + Gap : 0;
        if (Math.Abs(width - _scrollWidth) > 0.5)
        {
            _scrollWidth = width;
            if (overflows)
            {
                StartScrolling(width);
            }
            else
            {
                StopScrolling();
            }
        }

        return arrangeSize;
    }

    private void StartScrolling(double distance)
    {
        var scroll = TimeSpan.FromSeconds(distance / Speed);
        var animation = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(Pause)));
        animation.KeyFrames.Add(new LinearDoubleKeyFrame(-distance, KeyTime.FromTimeSpan(Pause + scroll)));
        _shift.BeginAnimation(TranslateTransform.XProperty, animation);
    }

    private void StopScrolling()
    {
        _scrollWidth = 0;
        _shift.BeginAnimation(TranslateTransform.XProperty, null);
        _shift.X = 0;
    }
}
