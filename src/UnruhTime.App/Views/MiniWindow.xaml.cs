using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using UnruhTime.App.Shell;
using UnruhTime.App.ViewModels;

namespace UnruhTime.App.Views;

/// <summary>
/// Small always-on-top window showing the running task. Drag to move; double-click opens the main window;
/// drag the left or right edge to change the width; Ctrl+mouse wheel zooms the whole window.
/// </summary>
public partial class MiniWindow : Window
{
    public const double DefaultWidth = 340;
    public const double MinBaseWidth = 200;
    public const double MaxBaseWidth = 900;
    public const double MinScale = 0.8;
    public const double MaxScale = 2.5;
    private const double ScaleStep = 0.1;

    /// <summary>Transparent margin around the visible card (must match the Border margin in the XAML).</summary>
    private const double EdgeMargin = 8;

    /// <summary>The card sticks to the top screen edge when released within this distance (at 100 % zoom).</summary>
    private const double SnapDistance = 24;

    public const double DefaultOpacity = 0.8;
    public const double MinOpacity = 0.3;

    private double _idleOpacity = DefaultOpacity;

    private double _baseWidth = DefaultWidth;
    private double _scale = 1;
    private (bool Right, bool Bottom, double X, double Y)? _anchor;

    public MiniWindow(MiniViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Width = DefaultWidth;
        QuickLogPopup.CustomPopupPlacementCallback = PlaceQuickLog;
        // the mini window never takes the focus by itself; typing into the quick log field needs it
        viewModel.QuickLogOpened += (_, _) => Activate();
        Deactivated += (_, _) => viewModel.IsQuickLogOpen = false;

        // slightly see-through while idle, fully opaque under the mouse or while it has the focus
        Opacity = _idleOpacity;
        MouseEnter += (_, _) => UpdateOpacity();
        MouseLeave += (_, _) => UpdateOpacity();
        Activated += (_, _) => UpdateOpacity();
        Deactivated += (_, _) => UpdateOpacity();
    }

    /// <summary>How opaque the window is while the mouse is elsewhere and it has no focus (0.3–1).</summary>
    public double IdleOpacity
    {
        get => _idleOpacity;
        set
        {
            _idleOpacity = Math.Clamp(value, MinOpacity, 1);
            UpdateOpacity();
        }
    }

    private void UpdateOpacity() => Opacity = IsMouseOver || IsActive ? 1 : _idleOpacity;

    /// <summary>Keeps the window on the screen; its transparent top margin may reach over the top edge.</summary>
    public void FitToScreen()
    {
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleY;
        ScreenFit.MoveIntoWorkArea(this, (int)Math.Round(EdgeMargin * _scale * dpi));
    }

    /// <summary>Magnet: if the card is close to the top edge of the working area, it moves flush against it.</summary>
    private void SnapToTopEdge()
    {
        var margin = EdgeMargin * _scale;
        var work = CurrentWorkArea();
        if (Math.Abs(Top + margin - work.Top) <= SnapDistance * _scale)
        {
            Top = work.Top - margin;
        }
    }

    /// <summary>
    /// Quick log box: right edge on the right edge of the log button, just below it;
    /// above it when the screen has no room below.
    /// </summary>
    private static CustomPopupPlacement[] PlaceQuickLog(Size popup, Size target, Point offset)
    {
        var gap = target.Height / 8;
        var x = target.Width - popup.Width;
        return
        [
            new CustomPopupPlacement(new Point(x, target.Height + gap), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(x, -popup.Height - gap), PopupPrimaryAxis.Horizontal),
        ];
    }

    private void QuickLogPopup_Opened(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(() =>
        {
            QuickLogBox.Focus();
            Keyboard.Focus(QuickLogBox);
        }, System.Windows.Threading.DispatcherPriority.Input);

    private void QuickLogBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var vm = (MiniViewModel)DataContext;
        if (e.Key == Key.Enter)
        {
            vm.SubmitQuickLog();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            vm.QuickLogText = string.Empty;
            vm.IsQuickLogOpen = false;
            e.Handled = true;
        }
    }

    /// <summary>Raised when the user hides the window from its context menu.</summary>
    public event EventHandler? HideRequested;

    /// <summary>Raised after the user dragged the window to a new place.</summary>
    public event EventHandler? Moved;

    /// <summary>Raised after the user changed the width or the zoom.</summary>
    public event EventHandler? Resized;

    /// <summary>The width at 100 % zoom, in device-independent pixels.</summary>
    public double BaseWidth => _baseWidth;

    /// <summary>The zoom factor (1 = 100 %).</summary>
    public double Scale => _scale;

    /// <summary>Sets width and zoom without moving the window (used to restore saved values).</summary>
    public void ApplySize(double baseWidth, double scale)
    {
        _baseWidth = Math.Clamp(baseWidth, MinBaseWidth, MaxBaseWidth);
        _scale = Math.Clamp(Math.Round(scale, 2), MinScale, MaxScale);
        Zoom.ScaleX = Zoom.ScaleY = _scale;
        Width = _baseWidth * _scale;
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && IsInsideButton(source))
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ((MiniViewModel)DataContext).OpenMainCommand.Execute(null);
            return;
        }

        DragMove();
        SnapToTopEdge();
        FitToScreen();
        Moved?.Invoke(this, EventArgs.Empty);
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            ZoomBy(e.Delta > 0 ? ScaleStep : -ScaleStep);
            e.Handled = true;
        }
    }

    private void Larger_Click(object sender, RoutedEventArgs e) => ZoomBy(ScaleStep);

    private void Smaller_Click(object sender, RoutedEventArgs e) => ZoomBy(-ScaleStep);

    private void ResetSize_Click(object sender, RoutedEventArgs e) => ResizeKeepingAnchor(DefaultWidth, 1);

    private void ZoomBy(double step) => ResizeKeepingAnchor(_baseWidth, _scale + step);

    /// <summary>
    /// Changes width and zoom while the edges nearest to the screen border stay where they are, so a
    /// window parked in a corner grows away from it instead of off the screen.
    /// </summary>
    private void ResizeKeepingAnchor(double baseWidth, double scale)
    {
        var work = CurrentWorkArea();
        var right = Left + (ActualWidth / 2) > work.Left + (work.Width / 2);
        var bottom = Top + (ActualHeight / 2) > work.Top + (work.Height / 2);
        _anchor = (right, bottom, right ? Left + ActualWidth : Left, bottom ? Top + ActualHeight : Top);

        ApplySize(baseWidth, scale);
        UpdateLayout();
        KeepAnchor();
        _anchor = null;
        SnapToTopEdge();
        FitToScreen();
        Resized?.Invoke(this, EventArgs.Empty);
    }

    private void KeepAnchor()
    {
        if (_anchor is not { } a)
        {
            return;
        }

        if (a.Right)
        {
            Left = a.X - ActualWidth;
        }

        if (a.Bottom)
        {
            Top = a.Y - ActualHeight;
        }
    }

    /// <summary>Working area (without taskbar) of the monitor the window is on, in device-independent pixels.</summary>
    private Rect CurrentWorkArea()
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is null)
        {
            return SystemParameters.WorkArea;
        }

        var toDevice = source.CompositionTarget.TransformToDevice;
        var fromDevice = source.CompositionTarget.TransformFromDevice;
        var center = toDevice.Transform(new Point(Left + (ActualWidth / 2), Top + (ActualHeight / 2)));
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)center.X, (int)center.Y)).WorkingArea;
        var topLeft = fromDevice.Transform(new Point(area.Left, area.Top));
        var bottomRight = fromDevice.Transform(new Point(area.Right, area.Bottom));
        return new Rect(topLeft, bottomRight);
    }

    // Thumb deltas are in the zoomed content's coordinates, i.e. already at 100 % scale.
    private void RightGrip_DragDelta(object sender, DragDeltaEventArgs e)
        => ApplySize(_baseWidth + e.HorizontalChange, _scale);

    private void LeftGrip_DragDelta(object sender, DragDeltaEventArgs e)
    {
        var oldWidth = Width;
        ApplySize(_baseWidth - e.HorizontalChange, _scale);
        Left += oldWidth - Width;
    }

    private void Grip_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        FitToScreen();
        Resized?.Invoke(this, EventArgs.Empty);
    }

    private void Hide_Click(object sender, RoutedEventArgs e) => HideRequested?.Invoke(this, EventArgs.Empty);

    private static bool IsInsideButton(DependencyObject element)
    {
        for (var d = element; d is not null; d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is System.Windows.Controls.Primitives.ButtonBase)
            {
                return true;
            }

            if (d is Window)
            {
                return false;
            }
        }

        return false;
    }
}
