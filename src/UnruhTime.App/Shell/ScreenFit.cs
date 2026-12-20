using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace UnruhTime.App.Shell;

/// <summary>
/// Keeps a window inside the visible working area (screen without taskbar) of the monitor that shows most
/// of it, or of the nearest monitor if it is on none (e.g. after undocking). Works in physical pixels, so
/// monitors with different DPI need no conversion.
/// </summary>
internal static partial class ScreenFit
{
    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    /// <summary>
    /// Moves the window into the working area if it is not fully inside it. Returns true if it moved.
    /// <paramref name="topAllowance"/> (physical pixels) lets the window reach that far above the working area,
    /// for windows with a transparent margin that should sit flush against the top edge.
    /// </summary>
    public static bool MoveIntoWorkArea(Window window, int topAllowance = 0)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || !window.IsVisible || !GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            return false;
        }

        var work = info.Work;
        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        var x = Fit(rect.Left, width, work.Left, work.Right);
        var y = Fit(rect.Top, height, work.Top - topAllowance, work.Bottom);
        if (x == rect.Left && y == rect.Top)
        {
            return false;
        }

        return SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
    }

    /// <summary>Clamps a start coordinate so [start, start + size] lies in [min, max]; too large: aligned to min.</summary>
    private static int Fit(int start, int size, int min, int max)
        => size >= max - min ? min : Math.Clamp(start, min, max - size);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [LibraryImport("user32.dll")]
    private static partial IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
