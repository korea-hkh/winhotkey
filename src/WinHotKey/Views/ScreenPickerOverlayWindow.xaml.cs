using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WinHotKey.Core;
using WinHotKey.Core.Localization;
using WinHotKey.Native;

namespace WinHotKey.Views;

public partial class ScreenPickerOverlayWindow : Window
{
    private readonly PixelRect _monitorBounds;
    private (int X, int Y)? _capturedPoint;
    private bool _cancellingRightClick;

    public event Action<int, int>? PointPicked;
    public event Action? PickerCancelled;

    public ScreenPickerOverlayWindow(PixelRect monitorBounds)
    {
        InitializeComponent();
        _monitorBounds = monitorBounds;
        InstructionText.Text = Strings.Get("Picker.Instruction");
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyPhysicalBounds();
    }

    public void ApplyPhysicalBounds()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
        {
            ScreenClickInterop.SetWindowPos(
                hwnd,
                ScreenClickInterop.HWND_TOPMOST,
                _monitorBounds.Left,
                _monitorBounds.Top,
                _monitorBounds.Width,
                _monitorBounds.Height,
                ScreenClickInterop.SWP_SHOWWINDOW);
        }
    }

    public void UpdateCursorPosition(int absX, int absY)
    {
        if (_capturedPoint.HasValue)
            return;

        if (!_monitorBounds.Contains(absX, absY))
        {
            HorizontalLine.Visibility = Visibility.Collapsed;
            VerticalLine.Visibility = Visibility.Collapsed;
            TargetRing.Visibility = Visibility.Collapsed;
            HudBanner.Visibility = Visibility.Collapsed;
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        var localX = (absX - _monitorBounds.Left) / scaleX;
        var localY = (absY - _monitorBounds.Top) / scaleY;
        var widthDip = ActualWidth > 0 ? ActualWidth : _monitorBounds.Width / scaleX;
        var heightDip = ActualHeight > 0 ? ActualHeight : _monitorBounds.Height / scaleY;

        HorizontalLine.X1 = 0;
        HorizontalLine.X2 = widthDip;
        HorizontalLine.Y1 = localY;
        HorizontalLine.Y2 = localY;
        HorizontalLine.Visibility = Visibility.Visible;

        VerticalLine.X1 = localX;
        VerticalLine.X2 = localX;
        VerticalLine.Y1 = 0;
        VerticalLine.Y2 = heightDip;
        VerticalLine.Visibility = Visibility.Visible;

        Canvas.SetLeft(TargetRing, localX - (TargetRing.Width / 2.0));
        Canvas.SetTop(TargetRing, localY - (TargetRing.Height / 2.0));
        TargetRing.Visibility = Visibility.Visible;

        CoordText.Text = $"X: {absX}, Y: {absY}";
        HudBanner.VerticalAlignment = localY < 115 ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        HudBanner.Visibility = Visibility.Visible;
    }

    private void OnOverlayPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            PickerCancelled?.Invoke();
        }
    }

    private void OnOverlayMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (ScreenClickInterop.GetCursorPos(out var pt))
            _capturedPoint = (pt.X, pt.Y);
        CaptureMouse();
    }

    private void OnOverlayMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (IsMouseCaptured)
            ReleaseMouseCapture();

        if (_capturedPoint is { } picked)
        {
            _capturedPoint = null;
            PointPicked?.Invoke(picked.X, picked.Y);
        }
    }

    private void OnOverlayMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _cancellingRightClick = true;
        CaptureMouse();
    }

    private void OnOverlayMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (IsMouseCaptured)
            ReleaseMouseCapture();

        if (_cancellingRightClick)
        {
            _cancellingRightClick = false;
            PickerCancelled?.Invoke();
        }
    }
}
