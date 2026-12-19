using System.Windows;
using System.Windows.Input;
using UnruhTime.App.Shell;
using UnruhTime.Core;

namespace UnruhTime.App.Views;

/// <summary>Records a new task picker hotkey by pressing it.</summary>
public partial class HotkeyDialog : Window
{
    private readonly Func<Hotkey, string?> _apply;
    private Hotkey? _hotkey;

    /// <param name="current">The hotkey in use now.</param>
    /// <param name="currentActive">False if the current hotkey is taken by another program.</param>
    /// <param name="apply">Registers and saves a hotkey; returns an error message or null on success.</param>
    public HotkeyDialog(Hotkey current, bool currentActive, Func<Hotkey, string?> apply)
    {
        InitializeComponent();
        _apply = apply;
        Icon = AppIcons.WindowIcon;
        Show(current);
        SetStatus(currentActive
            ? $"Current: {current}"
            : $"{current} is used by another program — please choose another combination.", error: !currentActive);
        Loaded += (_, _) => KeyBox.Focus();
    }

    private void KeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.Tab or Key.Escape)
        {
            if (key == Key.Escape)
            {
                Close();
            }

            return;
        }

        var name = GlobalHotkey.FromKey(key);
        var mods = Keyboard.Modifiers;
        var win = Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin);
        if (name is null)
        {
            SetStatus($"{key} is not supported. Use a letter, digit, F-key, Space, Insert, Delete, Home, End, PageUp/Down, Pause or an arrow key.", error: true);
            return;
        }

        var candidate = new Hotkey(mods.HasFlag(ModifierKeys.Control), mods.HasFlag(ModifierKeys.Alt), mods.HasFlag(ModifierKeys.Shift), win || mods.HasFlag(ModifierKeys.Windows), name);
        if (!Hotkey.TryParse(candidate.ToString(), out var parsed, out var error))
        {
            KeyBox.Text = candidate.ToString();
            SetStatus(error!, error: true);
            _hotkey = null;
            return;
        }

        Show(parsed!);
        SetStatus("Press Save to use this combination.", error: false);
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        Show(Hotkey.Default);
        SetStatus("Press Save to use this combination.", error: false);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_hotkey is null)
        {
            return;
        }

        if (_apply(_hotkey) is { } error)
        {
            SetStatus(error, error: true);
            return;
        }

        DialogResult = true;
    }

    private void Show(Hotkey hotkey)
    {
        _hotkey = hotkey;
        KeyBox.Text = hotkey.ToString();
    }

    private void SetStatus(string text, bool error)
    {
        StatusText.Text = text;
        if (error)
        {
            StatusText.Foreground = (System.Windows.Media.Brush)FindResource("SystemFillColorCriticalBrush");
            StatusText.Opacity = 1;
        }
        else
        {
            StatusText.ClearValue(ForegroundProperty);
            StatusText.Opacity = 0.7;
        }
    }
}
