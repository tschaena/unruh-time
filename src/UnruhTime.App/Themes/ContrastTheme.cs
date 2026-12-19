using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace UnruhTime.App.Themes;

/// <summary>
/// Lays Contrast.Light.xaml or Contrast.Dark.xaml over the Fluent theme (the last merged dictionary wins),
/// matching the theme WPF has chosen; follows when Windows switches between light and dark.
/// </summary>
public static class ContrastTheme
{
    private static ResourceDictionary? _current;
    private static bool? _currentDark;

    public static void Apply(Application app)
    {
        Update(app);
        SystemEvents.UserPreferenceChanged += (_, _) =>
            // after WPF has swapped its own Fluent dictionary
            app.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Update(app));
    }

    private static void Update(Application app)
    {
        var dark = IsDark(app);
        var merged = app.Resources.MergedDictionaries;
        if (_current is not null && dark == _currentDark && merged.Count > 0 && ReferenceEquals(merged[^1], _current))
        {
            return;
        }

        if (_current is not null)
        {
            merged.Remove(_current);
        }

        _current = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/UnruhTime;component/Themes/Contrast.{(dark ? "Dark" : "Light")}.xaml"),
        };
        _currentDark = dark;
        merged.Add(_current);
    }

    /// <summary>Dark if the Fluent window background WPF loaded is dark (not overridden by the contrast files).</summary>
    private static bool IsDark(Application app)
        => app.TryFindResource("ApplicationBackgroundColor") is Color c && 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 128;
}
