using System.Windows;

namespace UnruhTime.App.Views;

public partial class PhaseDialog : Window
{
    private PhaseDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => NameBox.Focus();
    }

    public static (string Name, bool MakeDefault)? Show(Window? owner)
    {
        var dialog = new PhaseDialog { Owner = owner };
        return dialog.ShowDialog() == true
            ? (dialog.NameBox.Text.Trim(), dialog.DefaultBox.IsChecked == true)
            : null;
    }

    /// <summary>Asks for a new name of a phase; null if cancelled.</summary>
    public static string? ShowRename(Window? owner, string currentName, string title = "Rename phase", string label = "Name")
    {
        var dialog = new PhaseDialog { Owner = owner, Title = title };
        dialog.LabelText.Text = label;
        dialog.NameBox.Text = currentName;
        dialog.NameBox.SelectAll();
        dialog.DefaultBox.Visibility = Visibility.Collapsed;
        dialog.OkButton.Content = "Rename";
        return dialog.ShowDialog() == true ? dialog.NameBox.Text.Trim() : null;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            NameBox.Focus();
            return;
        }

        DialogResult = true;
    }
}
