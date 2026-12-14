using System.Runtime.InteropServices;
using WinHotKey.Core;
using WinForms = System.Windows.Forms;

namespace WinHotKey.Native;

internal static class MonitorInterop
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int MDT_EFFECTIVE_DPI = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    public static IReadOnlyList<RectBounds> GetAllMonitorWorkAreasInDips()
    {
        var list = new List<RectBounds>();
        foreach (var screen in WinForms.Screen.AllScreens)
        {
            list.Add(ToDipRect(screen.WorkingArea));
        }
        return list;
    }

    public static RectBounds GetActiveMonitorWorkAreaInDips()
    {
        var fgHwnd = ExplorerInterop.GetForegroundWindow();
        var screen = fgHwnd != nint.Zero
            ? WinForms.Screen.FromHandle(fgHwnd)
            : WinForms.Screen.FromPoint(WinForms.Cursor.Position);

        return ToDipRect(screen.WorkingArea);
    }

    private static RectBounds ToDipRect(System.Drawing.Rectangle pxRect)
    {
        var (scaleX, scaleY) = GetMonitorScale(pxRect);
        return new RectBounds(
            pxRect.Left / scaleX,
            pxRect.Top / scaleY,
            pxRect.Width / scaleX,
            pxRect.Height / scaleY);
    }

    private static (double ScaleX, double ScaleY) GetMonitorScale(System.Drawing.Rectangle pxRect)
    {
        try
        {
            var pt = new POINT { X = pxRect.Left + (pxRect.Width / 2), Y = pxRect.Top + (pxRect.Height / 2) };
            var hMon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
            if (hMon != nint.Zero && GetDpiForMonitor(hMon, MDT_EFFECTIVE_DPI, out var dpiX, out var dpiY) == 0 && dpiX > 0 && dpiY > 0)
            {
                return (dpiX / 96.0, dpiY / 96.0);
            }
        }
        catch
        {
            // Fallback to 96 DPI (1.0 scale)
        }
        return (1.0, 1.0);
    }
}
