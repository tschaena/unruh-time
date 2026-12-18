using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Color = System.Drawing.Color;
using Pen = System.Drawing.Pen;

namespace UnruhTime.App.Shell;

/// <summary>
/// The app icon, drawn in code: a stylised balance wheel ("Unruh"), grey when idle and green while
/// tracking.
/// </summary>
public static partial class AppIcons
{
    private static readonly Color Idle = Color.FromArgb(128, 128, 128);
    private static readonly Color Running = Color.FromArgb(46, 160, 67);

    public static Icon IdleIcon { get; } = Create(Idle, 32);

    public static Icon RunningIcon { get; } = Create(Running, 32);

    public static ImageSource WindowIcon { get; } = ToImageSource(Create(Running, 64));

    private static Icon Create(Color color, int size)
    {
        using var bmp = Draw(color, size);
        var handle = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(handle);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    /// <summary>Draws the balance wheel (also used to create Assets\UnruhTime.ico).</summary>
    internal static Bitmap Draw(Color color, int size)
    {
        var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            var s = size / 32f;
            using var rim = new Pen(color, 3.2f * s);
            using var spoke = new Pen(color, 2f * s);
            using var hub = new SolidBrush(color);

            // rim
            g.DrawEllipse(rim, 3.5f * s, 3.5f * s, 25f * s, 25f * s);

            // three spokes
            var c = 16f * s;
            for (var i = 0; i < 3; i++)
            {
                var a = (i * 120 - 90) * Math.PI / 180;
                g.DrawLine(spoke, c, c, c + (float)Math.Cos(a) * 11f * s, c + (float)Math.Sin(a) * 11f * s);
            }

            // hub
            g.FillEllipse(hub, c - 3.5f * s, c - 3.5f * s, 7f * s, 7f * s);
        }

        return bmp;
    }

    /// <summary>The running (green) wheel; used to generate the exe icon.</summary>
    internal static Bitmap DrawRunning(int size) => Draw(Running, size);

    private static ImageSource ToImageSource(Icon icon)
    {
        var source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        source.Freeze();
        return source;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(IntPtr handle);
}
