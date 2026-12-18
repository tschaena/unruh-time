using System.Windows;
using UnruhTime.Core;
using UnruhTime.App.Shell;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>
/// "You were away from 10:12 to 10:47" — keep, discard or assign the time. Until it is answered
/// nothing changes (the timer keeps running); closing the window counts as "keep".
/// </summary>
public partial class AwayDialog : Window
{
    private readonly UnruhApp _app;
    private readonly IReadOnlyList<TaskChoice> _choices;

    public AwayDialog(UnruhApp app, Absence absence)
    {
        InitializeComponent();
        _app = app;
        Absence = absence;
        Icon = AppIcons.WindowIcon;

        var zone = app.Clock.LocalTimeZone;
        var from = TimeZoneInfo.ConvertTime(absence.From, zone);
        var to = TimeZoneInfo.ConvertTime(absence.To, zone);
        var sameDay = from.Date == to.Date;
        HeadlineText.Text = absence.Reason == AbsenceReason.AppNotRunning
            ? "Unruh Time was not running while you tracked"
            : "Welcome back! You were away";
        PeriodText.Text = sameDay
            ? $"{from:HH:mm} – {to:HH:mm}  ·  {Duration.FormatHm(absence.Length)}"
            : $"{from:ddd HH:mm} – {to:ddd HH:mm}  ·  {Duration.FormatHm(absence.Length)}";
        DetailText.Text = $"Task: {absence.TaskName}" + (sameDay ? $"  ·  {from:dddd, d MMMM}" : string.Empty);
        KeepText.Text = $"Keep it for '{absence.TaskName}'";

        _choices = TaskChoices.Load(app, exclude: absence.TaskId);
        TaskBox.ItemsSource = _choices;
        TaskHint.Text = $"Typing a new name creates a task in '{app.Phases.GetDefault().Name}'.";

        var running = app.Tracking.GetRunning()?.Task.Id == absence.TaskId;
        ResumeBox.Content = $"Continue tracking '{absence.TaskName}' from {to:HH:mm}";
        ResumeBox.Visibility = running ? Visibility.Visible : Visibility.Collapsed;

        DiscardOption.IsChecked = true;
        Loaded += (_, _) => DiscardOption.Focus();
    }

    public Absence Absence { get; }

    /// <summary>Raised after the answer was applied (not for "keep").</summary>
    public event EventHandler? Applied;

    private void Option_Changed(object sender, RoutedEventArgs e)
    {
        if (ResumeBox is not null)
        {
            ResumeBox.IsEnabled = KeepOption.IsChecked != true;
        }

        if (AssignOption.IsChecked == true)
        {
            Dispatcher.BeginInvoke(() => TaskBox.Focus());
        }
    }

    private void TaskBox_GotFocus(object sender, RoutedEventArgs e) => AssignOption.IsChecked = true;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (KeepOption.IsChecked == true)
            {
                Close();
                return;
            }

            var resume = ResumeBox.IsChecked == true;
            if (AssignOption.IsChecked == true)
            {
                var taskId = TaskChoices.Resolve(_app, _choices, TaskBox.SelectedItem, TaskBox.Text);
                _app.Absence.Resolve(Absence, AbsenceAction.Assign, resume, taskId);
            }
            else
            {
                _app.Absence.Resolve(Absence, AbsenceAction.Discard, resume);
            }

            Applied?.Invoke(this, EventArgs.Empty);
            Close();
        }
        catch (UnruhException ex)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
    }
}
