using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace UnruhTime.App.Shell;

/// <summary>System-wide hotkeys via RegisterHotKey, received by a hidden message-only window.</summary>
public sealed partial class GlobalHotkey : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x1, ModControl = 0x2, ModShift = 0x4, ModWin = 0x8, ModNoRepeat = 0x4000;

    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _actions = [];
    private int _nextId = 1;

    public GlobalHotkey()
    {
        _source = new HwndSource(new HwndSourceParameters("UnruhTimeHotkeys")
        {
            WindowStyle = 0,
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE
        });
        _source.AddHook(WndProc);
    }

    /// <summary>Registers a hotkey; returns false if another program already uses it.</summary>
    public bool Register(ModifierKeys modifiers, Key key, Action action)
    {
        uint mods = ModNoRepeat;
        if (modifiers.HasFlag(ModifierKeys.Alt)) mods |= ModAlt;
        if (modifiers.HasFlag(ModifierKeys.Control)) mods |= ModControl;
        if (modifiers.HasFlag(ModifierKeys.Shift)) mods |= ModShift;
        if (modifiers.HasFlag(ModifierKeys.Windows)) mods |= ModWin;

        var id = _nextId++;
        if (!RegisterHotKey(_source.Handle, id, mods, (uint)KeyInterop.VirtualKeyFromKey(key)))
        {
            return false;
        }

        _actions[id] = action;
        return true;
    }

    /// <summary>Registers a hotkey given in the app's notation (see <see cref="Core.Hotkey"/>).</summary>
    public bool Register(Core.Hotkey hotkey, Action action)
    {
        var modifiers = ModifierKeys.None;
        if (hotkey.Ctrl) modifiers |= ModifierKeys.Control;
        if (hotkey.Alt) modifiers |= ModifierKeys.Alt;
        if (hotkey.Shift) modifiers |= ModifierKeys.Shift;
        if (hotkey.Win) modifiers |= ModifierKeys.Windows;
        return Register(modifiers, ToKey(hotkey.Key), action);
    }

    /// <summary>Converts a key name of <see cref="Core.Hotkey"/> ("G", "5", "F9", "PageUp") to a WPF key.</summary>
    public static Key ToKey(string name)
        => name.Length == 1 && char.IsAsciiDigit(name[0])
            ? Enum.Parse<Key>("D" + name)
            : Enum.Parse<Key>(name, ignoreCase: true);

    /// <summary>Converts a pressed WPF key back to a <see cref="Core.Hotkey"/> key name, or null if not supported.</summary>
    public static string? FromKey(Key key) => key switch
    {
        >= Key.A and <= Key.Z => key.ToString(),
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => ((int)(key - Key.NumPad0)).ToString(),
        >= Key.F1 and <= Key.F24 => key.ToString(),
        Key.PageUp => "PageUp",     // same value as Key.Prior
        Key.PageDown => "PageDown", // same value as Key.Next
        Key.Space => "Space",
        Key.Insert => "Insert",
        Key.Delete => "Delete",
        Key.Home => "Home",
        Key.End => "End",
        Key.Pause => "Pause",
        Key.Up => "Up",
        Key.Down => "Down",
        Key.Left => "Left",
        Key.Right => "Right",
        _ => null,
    };

    /// <summary>Unregisters all hotkeys.</summary>
    public void UnregisterAll()
    {
        foreach (var id in _actions.Keys)
        {
            UnregisterHotKey(_source.Handle, id);
        }

        _actions.Clear();
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && _actions.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            action();
        }

        return IntPtr.Zero;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(IntPtr hWnd, int id);
}
