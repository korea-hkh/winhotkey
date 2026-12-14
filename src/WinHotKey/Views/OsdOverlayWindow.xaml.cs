using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WinHotKey.Core;
using WinHotKey.Core.Localization;
using WinHotKey.Native;

namespace WinHotKey.Views;

public partial class OsdOverlayWindow : Window
{
    private const int WS_EX_TRANSPARENT = 0x00000020;

    private readonly DispatcherTimer _hideTimer;

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    public OsdOverlayWindow()
    {
        InitializeComponent();
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        _hideTimer.Tick += OnHideTimerTick;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
        {
            var exStyle = ExplorerInterop.GetWindowLongPtr(hwnd, ExplorerInterop.GWL_EXSTYLE).ToInt64();
            exStyle |= WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
            SetWindowLongPtr(hwnd, ExplorerInterop.GWL_EXSTYLE, (nint)exStyle);
        }
    }

    public void ShowFeedback(string title, string itemType, ImageSource? icon, LaunchActionKind actionKind)
    {
        _hideTimer.Stop();
        BeginAnimation(OpacityProperty, null);

        var isApp = string.Equals(itemType, Core.Config.HotkeyItemModel.TypeApp, StringComparison.OrdinalIgnoreCase);
        var isUrl = string.Equals(itemType, Core.Config.HotkeyItemModel.TypeUrl, StringComparison.OrdinalIgnoreCase);
        var isClick = string.Equals(itemType, Core.Config.HotkeyItemModel.TypeClick, StringComparison.OrdinalIgnoreCase);

        TitleText.Text = title;
        ActionBadgeText.Text = actionKind switch
        {
            LaunchActionKind.Focused => Strings.Get("Osd.Focused"),
            LaunchActionKind.Minimized => Strings.Get("Osd.Minimized"),
            LaunchActionKind.Clicked => Strings.Get("Osd.Clicked"),
            _ => isClick
                ? Strings.Get("Osd.Clicked")
                : isUrl
                    ? Strings.Get("Osd.OpenUrl")
                    : isApp ? Strings.Get("Osd.LaunchApp") : Strings.Get("Osd.OpenFolder"),
        };

        if (icon is not null)
        {
            IconImage.Source = icon;
            IconImage.Visibility = Visibility.Visible;
            GlyphText.Visibility = Visibility.Collapsed;
        }
        else
        {
            IconImage.Visibility = Visibility.Collapsed;
            GlyphText.Text = isClick ? "\uE81D" : isUrl ? "\uE774" : isApp ? "\uE74C" : "\uE8B7";
            GlyphText.Foreground = isClick
                ? new SolidColorBrush(Color.FromRgb(0xB4, 0x8C, 0xFF))
                : isUrl
                    ? new SolidColorBrush(Color.FromRgb(0x3C, 0xC8, 0x7A))
                    : isApp
                        ? new SolidColorBrush(Color.FromRgb(0x4C, 0xA8, 0xFF))
                        : new SolidColorBrush(Color.FromRgb(0xF0, 0xB4, 0x46));
            GlyphText.Visibility = Visibility.Visible;
        }

        Opacity = 0;
        if (!IsVisible)
            Show();

        UpdateLayout();
        PositionOnActiveMonitor();

        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(90));
        BeginAnimation(OpacityProperty, fadeIn);
        _hideTimer.Start();
    }

    private void PositionOnActiveMonitor()
    {
        // 활성 모니터 상단 중앙(약 76 DIP 아래)에 배너 배치
        var workDip = MonitorInterop.GetActiveMonitorWorkAreaInDips();
        Left = workDip.Left + (workDip.Width - ActualWidth) / 2.0;
        Top = workDip.Top + 76.0;
    }

    private void OnHideTimerTick(object? sender, EventArgs e)
    {
        _hideTimer.Stop();
        var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180));
        fadeOut.Completed += (_, _) =>
        {
            if (!_hideTimer.IsEnabled)
                Hide();
        };
        BeginAnimation(OpacityProperty, fadeOut);
    }

    public void ShutdownClose()
    {
        _hideTimer.Stop();
        _hideTimer.Tick -= OnHideTimerTick;
        Close();
    }
}
