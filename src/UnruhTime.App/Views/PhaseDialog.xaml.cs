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
