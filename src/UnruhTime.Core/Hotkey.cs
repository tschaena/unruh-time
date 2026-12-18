using System.Text.RegularExpressions;

namespace UnruhTime.Core;

/// <summary>Names of settings stored in the database.</summary>
public static class SettingKeys
{
    /// <summary>Global hotkey for the task picker, e.g. "Ctrl+Alt+G".</summary>
    public const string PickerHotkey = "hotkey.picker";
}

/// <summary>
/// A global hotkey such as "Ctrl+Alt+G". At least one of Ctrl, Alt or Win is required. Keys:
/// A–Z, 0–9, F1–F24, Space, Insert, Delete, Home, End, PageUp, PageDown, Pause, Up, Down, Left, Right.
/// </summary>
public sealed partial record Hotkey(bool Ctrl, bool Alt, bool Shift, bool Win, string Key)
{
    public static Hotkey Default { get; } = Parse("Ctrl+Alt+G");

    private static readonly string[] NamedKeys =
        ["Space", "Insert", "Delete", "Home", "End", "PageUp", "PageDown", "Pause", "Up", "Down", "Left", "Right"];

    public static Hotkey Parse(string text)
        => TryParse(text, out var hotkey, out var error) ? hotkey! : throw new UnruhException(error!);

    public static bool TryParse(string? text, out Hotkey? hotkey, out string? error)
    {
        hotkey = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "The hotkey is empty.";
            return false;
        }

        bool ctrl = false, alt = false, shift = false, win = false;
        string? key = null;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control" or "strg":
                    ctrl = true;
                    break;
                case "alt":
                    alt = true;
                    break;
                case "shift":
                    shift = true;
                    break;
                case "win" or "windows":
                    win = true;
                    break;
                default:
                    if (key is not null)
                    {
                        error = $"'{text}' has more than one key. Use e.g. Ctrl+Alt+T.";
                        return false;
                    }

                    key = NormalizeKey(raw);
                    if (key is null)
                    {
                        error = $"'{raw}' is not a supported key. Use A–Z, 0–9, F1–F24, Space, Insert, Delete, Home, End, PageUp, PageDown, Pause or an arrow key.";
                        return false;
                    }

                    break;
            }
        }

        if (key is null)
        {
            error = $"'{text}' has no key. Use e.g. Ctrl+Alt+T.";
            return false;
        }

        if (!ctrl && !alt && !win)
        {
            error = "The hotkey needs Ctrl, Alt or Win, so it does not get in the way of normal typing.";
            return false;
        }

        hotkey = new Hotkey(ctrl, alt, shift, win, key);
        return true;
    }

    public override string ToString()
    {
        var parts = new List<string>();
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        if (Win) parts.Add("Win");
        parts.Add(Key);
        return string.Join('+', parts);
    }

    private static string? NormalizeKey(string raw)
    {
        if (raw.Length == 1 && char.IsAsciiLetterOrDigit(raw[0]))
        {
            return raw.ToUpperInvariant();
        }

        if (FunctionKey().Match(raw) is { Success: true } f && int.Parse(f.Groups[1].Value) is >= 1 and <= 24)
        {
            return "F" + int.Parse(f.Groups[1].Value);
        }

        return NamedKeys.FirstOrDefault(n => string.Equals(n, raw, StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex("^[Ff](\\d{1,2})$")]
    private static partial Regex FunctionKey();
}
