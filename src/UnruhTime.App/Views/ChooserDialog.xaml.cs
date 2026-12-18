using System.Windows;
using UnruhTime.Core;
using UnruhTime.App.Shell;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>Asks for one choice: a task (editable, a new name creates a task) or a phase.</summary>
public partial class ChooserDialog : Window
{
    private Func<string?>? _accept;

    private ChooserDialog(string title, string prompt)
    {
        InitializeComponent();
        Title = title;
        PromptText.Text = prompt;
        Icon = AppIcons.WindowIcon;
        Loaded += (_, _) => Choice.Focus();
    }

    /// <summary>Returns the chosen task (an existing one, or a name to create in the default phase), or null if cancelled.</summary>
    public static TaskRef? ChooseTask(Window? owner, string title, string prompt, IReadOnlyList<TaskChoice> choices, UnruhApp app, bool allowCreate = true, string okText = "OK")
    {
        var dialog = new ChooserDialog(title, prompt) { Owner = owner };
        dialog.OkButton.Content = okText;
        dialog.Choice.IsEditable = allowCreate;
        dialog.Choice.ItemsSource = choices;
        dialog.HintText.Text = allowCreate ? $"Type a new name to create a task in '{app.Phases.GetDefault().Name}'." : string.Empty;
        TaskRef? result = null;
        dialog._accept = () =>
        {
            try
            {
                result = TaskChoices.Resolve(choices, dialog.Choice.SelectedItem, dialog.Choice.Text, allowCreate);
                return null;
            }
            catch (UnruhException ex)
            {
                return ex.Message;
            }
        };
        return dialog.ShowDialog() == true ? result : null;
    }

    /// <summary>Returns the chosen phase, or null if cancelled.</summary>
    public static Phase? ChoosePhase(Window? owner, string title, string prompt, IReadOnlyList<Phase> phases)
    {
        var dialog = new ChooserDialog(title, prompt) { Owner = owner };
        dialog.Choice.ItemsSource = phases.Select(p => new PhaseItem(p)).ToList();
        dialog.Choice.DisplayMemberPath = nameof(PhaseItem.Display);
        dialog.Choice.SelectedIndex = 0;
        dialog._accept = () => dialog.Choice.SelectedItem is null ? "Please choose a phase." : null;
        return dialog.ShowDialog() == true ? ((PhaseItem)dialog.Choice.SelectedItem).Phase : null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (_accept?.Invoke() is { } error)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        DialogResult = true;
    }
}
