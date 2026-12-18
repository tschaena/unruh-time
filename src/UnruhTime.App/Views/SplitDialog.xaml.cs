using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using UnruhTime.Core;
using UnruhTime.Core.Services;
using UnruhTime.App.Shell;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>
/// Splits a slice with a slider (or a typed time) and lets each part have its own task — the
/// "forgot to switch" fix.
/// </summary>
public partial class SplitDialog : Window
{
    private readonly UnruhApp _app;
    private readonly SliceInfo _slice;
    private readonly IReadOnlyList<TaskChoice> _choices;
    private readonly TimeZoneInfo _zone;
    private readonly DateTimeOffset _start;
    private readonly DateTimeOffset _end;
    private DateTimeOffset _at;
    private bool _updating;

    public SplitDialog(UnruhApp app, SliceInfo slice, IReadOnlyList<TaskChoice> choices)
    {
        InitializeComponent();
        _app = app;
        _slice = slice;
        _choices = choices.Any(c => c.TaskId == slice.Task.Id) ? choices : TaskChoices.Load(app, include: slice.Task);
        _zone = app.Clock.LocalTimeZone;
        Icon = AppIcons.WindowIcon;

        _start = slice.Slice.Start;
        _end = slice.Slice.End ?? DateTimeOffset.FromUnixTimeSeconds(app.Clock.GetUtcNow().ToUnixTimeSeconds());
        SliceText.Text = slice.Task.Name;
        RangeText.Text = $"{Local(_start):dddd, d MMMM}  ·  {Local(_start):HH:mm:ss} – {(slice.Slice.IsRunning ? "now" : Local(_end).ToString("HH:mm:ss"))}  ·  {Duration.FormatHms(_end - _start)}";
        StartLabel.Text = Local(_start).ToString("HH:mm:ss");
        EndLabel.Text = slice.Slice.IsRunning ? "now" : Local(_end).ToString("HH:mm:ss");

        BeforeTask.ItemsSource = _choices;
        AfterTask.ItemsSource = _choices;
        BeforeTask.SelectedItem = _choices.FirstOrDefault(c => c.TaskId == slice.Task.Id);
        AfterTask.Text = string.Empty;
        TaskHint.Text = $"Choose the task for each part; leave one as '{slice.Task.Name}'. Typing a new name creates a task in '{app.Phases.GetDefault().Name}'."
                        + (slice.Slice.IsRunning ? " The part after keeps running." : string.Empty);

        SplitSlider.Minimum = 0;
        SplitSlider.Maximum = (_end - _start).TotalSeconds;
        SetAt(RoundToMinute(_start + (_end - _start) / 2));

        Loaded += (_, _) =>
        {
            UpdateBar();
            SplitSlider.Focus();
        };
    }

    private DateTimeOffset Local(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, _zone);

    /// <summary>Rounds to a whole clock minute, staying strictly inside the slice.</summary>
    private DateTimeOffset RoundToMinute(DateTimeOffset value)
    {
        var rounded = new DateTimeOffset(value.Ticks - value.Ticks % TimeSpan.TicksPerMinute, value.Offset);
        if (value.Second >= 30)
        {
            rounded = rounded.AddMinutes(1);
        }

        return rounded > _start && rounded < _end ? rounded : value;
    }

    private void SetAt(DateTimeOffset at)
    {
        _at = at;
        _updating = true;
        try
        {
            SplitSlider.Value = (at - _start).TotalSeconds;
            AtBox.Text = Local(at).ToString("HH:mm:ss");
        }
        finally
        {
            _updating = false;
        }

        BeforeTime.Text = $"{Local(_start):HH:mm:ss} – {Local(at):HH:mm:ss}";
        AfterTime.Text = $"{Local(at):HH:mm:ss} – {(_slice.Slice.IsRunning ? "now" : Local(_end).ToString("HH:mm:ss"))}";
        BeforeDuration.Text = Duration.FormatHms(at - _start);
        AfterDuration.Text = Duration.FormatHms(_end - at);
        UpdateBar();
    }

    private void UpdateBar()
    {
        var total = (_end - _start).TotalSeconds;
        var before = Math.Clamp((_at - _start).TotalSeconds / total, 0.0001, 0.9999);
        BeforeColumn.Width = new GridLength(before, GridUnitType.Star);
        AfterColumn.Width = new GridLength(1 - before, GridUnitType.Star);
        BeforeBar.Background = BrushFor(BeforeTask);
        AfterBar.Background = BrushFor(AfterTask);
        BeforeBarText.Text = NameOf(BeforeTask);
        AfterBarText.Text = NameOf(AfterTask);
    }

    private Brush BrushFor(ComboBox box)
        => Chosen(box) is { } c
            ? TaskColors.For(c.TaskId)
            : TryFindResource("ControlStrongFillColorDisabledBrush") as Brush ?? Brushes.Gray;

    private TaskChoice? Chosen(ComboBox box)
        => box.SelectedItem is TaskChoice c && c.Display == box.Text
            ? c
            : _choices.FirstOrDefault(x => string.Equals(x.Display, box.Text.Trim(), StringComparison.OrdinalIgnoreCase));

    private static string NameOf(ComboBox box) => box.Text.Trim() is { Length: > 0 } t ? t : "choose a task…";

    private void SplitSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // A slice shorter than 2 seconds has no whole second inside it to split at.
        var lastSecond = Math.Floor(SplitSlider.Maximum) - 1;
        if (_updating || lastSecond < 1)
        {
            return;
        }

        var at = RoundToMinute(_start + TimeSpan.FromSeconds(Math.Round(e.NewValue)));
        if (at <= _start || at >= _end)
        {
            at = _start + TimeSpan.FromSeconds(Math.Clamp(Math.Round(e.NewValue), 1, lastSecond));
        }

        ErrorText.Visibility = Visibility.Collapsed;
        SetAt(at);
    }

    private void AtBox_LostFocus(object sender, RoutedEventArgs e) => ApplyTypedTime();

    private void AtBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = !ApplyTypedTime(); // Enter in a valid box goes on to "Split"
        }
    }

    private bool ApplyTypedTime()
    {
        if (TryReadTypedTime(out var at, out var error))
        {
            ErrorText.Visibility = Visibility.Collapsed;
            if (at != _at)
            {
                SetAt(at);
            }

            return true;
        }

        ShowError(error);
        return false;
    }

    private bool TryReadTypedTime(out DateTimeOffset at, out string error)
    {
        error = string.Empty;
        var day = DateOnly.FromDateTime(Local(_start).Date);
        if (!TimeInput.TryParseOn(day, AtBox.Text, _zone, out at))
        {
            error = $"'{AtBox.Text}' is not a valid time. Use HH:mm or HH:mm:ss.";
            return false;
        }

        // slices running past midnight: a time before the start means the next day
        if (at <= _start && TimeInput.TryParseOn(day.AddDays(1), AtBox.Text, _zone, out var nextDay))
        {
            at = nextDay;
        }

        if (at <= _start || at >= _end)
        {
            error = $"The split time must lie between {StartLabel.Text} and {EndLabel.Text}.";
            return false;
        }

        return true;
    }

    private void Task_Changed(object sender, SelectionChangedEventArgs e) => Dispatcher.BeginInvoke(UpdateBar);

    private void Task_KeyUp(object sender, KeyEventArgs e) => UpdateBar();

    private void Split_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!TryReadTypedTime(out var at, out var error))
            {
                throw new UnruhException(error);
            }

            if (string.IsNullOrWhiteSpace(BeforeTask.Text) || string.IsNullOrWhiteSpace(AfterTask.Text))
            {
                throw new UnruhException("Please choose a task for both parts.");
            }

            var before = TaskChoices.Resolve(_app, _choices, BeforeTask.SelectedItem, BeforeTask.Text);
            var after = TaskChoices.Resolve(_app, _choices, AfterTask.SelectedItem, AfterTask.Text);
            _app.Slices.Split(_slice.Slice.Id, at, beforeTaskId: before, afterTaskId: after);
            DialogResult = true;
        }
        catch (UnruhException ex)
        {
            ShowError(ex.Message);
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
