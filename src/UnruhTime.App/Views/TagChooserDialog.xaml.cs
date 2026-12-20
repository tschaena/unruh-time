using System.Windows;
using UnruhTime.Core.Services;

namespace UnruhTime.App.Views;

/// <summary>Asks which existing tag another tag should be merged into.</summary>
public partial class TagChooserDialog : Window
{
    private TagChooserDialog(string prompt, IReadOnlyList<Tag> choices)
    {
        InitializeComponent();
        PromptText.Text = prompt;
        Choice.ItemsSource = choices;
        Choice.DisplayMemberPath = "Name";
        Choice.SelectedIndex = choices.Count > 0 ? 0 : -1;
        Loaded += (_, _) => Choice.Focus();
    }

    /// <summary>The chosen tag, or null if cancelled.</summary>
    public static Tag? Choose(Window? owner, string prompt, IReadOnlyList<Tag> choices)
    {
        var dialog = new TagChooserDialog(prompt, choices) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Choice.SelectedItem as Tag : null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (Choice.SelectedItem is not null)
        {
            DialogResult = true;
        }
    }
}
