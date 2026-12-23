using System.Windows;
using UnruhTime.Core;
using UnruhTime.Core.Services;

namespace UnruhTime.App.Views;

public sealed record TaskDialogResult(string Name, TimeSpan? Planned, string? Description, TaskState State, bool StartNow, string? JournalLink, IReadOnlyList<string> Tags)
{
    /// <summary>Saves the values of the edit dialog to an existing task.</summary>
    public void ApplyTo(UnruhApp app, TaskItem task)
    {
        app.Tasks.Update(task with
        {
            Name = Name,
            Planned = Planned,
            Description = Description,
            State = State,
            JournalLink = JournalLink,
        });
        app.Tags.SetTags(task.Id, Tags);
    }
}

/// <summary>Creates (task = null) or edits a task.</summary>
public partial class TaskDialog : Window
{
    private TaskDialogResult? _result;

    private TaskDialog(string title, TaskItem? task, IReadOnlyList<Tag> current, IReadOnlyList<Tag> known)
    {
        InitializeComponent();
        Title = title;
        TagsBox.Text = string.Join(' ', current.Select(t => "#" + t.Name));
        var offered = known.Where(k => !k.Archived).Select(k => "#" + k.Name).ToList();
        KnownTagsText.Text = offered.Count == 0
            ? "Optional. Separate tags with spaces; a new tag is created when you use it."
            : "Existing: " + string.Join(' ', offered);
        StateBox.ItemsSource = Enum.GetValues<TaskState>();

        if (task is null)
        {
            StatePanel.Visibility = Visibility.Collapsed;
            StateBox.SelectedItem = TaskState.Open;
            StartNowBox.IsChecked = true;
        }
        else
        {
            NameBox.Text = task.Name;
            PlannedBox.Text = task.Planned is { } p ? Duration.FormatShort(p) : string.Empty;
            DescriptionBox.Text = task.Description ?? string.Empty;
            JournalLinkBox.Text = task.JournalLink ?? string.Empty;
            StateBox.SelectedItem = task.State;
            StartNowBox.Visibility = Visibility.Collapsed;
        }

        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    public static TaskDialogResult? Show(
        Window? owner, string title, TaskItem? task, IReadOnlyList<Tag> current, IReadOnlyList<Tag> known)
    {
        var dialog = new TaskDialog(title, task, current, known) { Owner = owner };
        if (owner is null)
        {
            // opened from the mini window: stay in front of other programs
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.Topmost = true;
            dialog.ShowInTaskbar = true;
            dialog.Loaded += (_, _) => dialog.Activate();
        }

        return dialog.ShowDialog() == true ? dialog._result : null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            ShowError("Please enter a name.");
            NameBox.Focus();
            return;
        }

        TimeSpan? planned = null;
        if (!string.IsNullOrWhiteSpace(PlannedBox.Text))
        {
            if (!Duration.TryParse(PlannedBox.Text, out var value))
            {
                ShowError($"'{PlannedBox.Text.Trim()}' is not a valid duration. Use e.g. 2h30m, 90m, 1:30 or 1.5.");
                PlannedBox.Focus();
                PlannedBox.SelectAll();
                return;
            }

            planned = value;
        }

        string? link;
        try
        {
            link = TaskService.NormalizeJournalLink(JournalLinkBox.Text);
        }
        catch (UnruhException ex)
        {
            ShowError(ex.Message);
            JournalLinkBox.Focus();
            return;
        }

        List<string> tags;
        try
        {
            tags = TagsBox.Text.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries)
                .Select(TagService.NormalizeName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (UnruhException ex)
        {
            ShowError(ex.Message);
            TagsBox.Focus();
            return;
        }

        var description = string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : DescriptionBox.Text.Trim();
        _result = new TaskDialogResult(name, planned, description, (TaskState)StateBox.SelectedItem, StartNowBox.IsChecked == true, link, tags);
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
