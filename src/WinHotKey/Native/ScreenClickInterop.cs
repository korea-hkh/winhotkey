using System.Runtime.InteropServices;
using System.Text;
using WinHotKey.Core;
using WinForms = System.Windows.Forms;

namespace WinHotKey.Native;

internal static class ScreenClickInterop
{
    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;

    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

    private const uint KEYEVENTF_KEYUP = 0x0002;

    private const uint GA_ROOT = 2;

    private const ushort VK_MBUTTON = 0x04;
    private const ushort VK_XBUTTON1 = 0x05;
    private const ushort VK_XBUTTON2 = 0x06;
    private const ushort VK_LSHIFT = 0xA0;
    private const ushort VK_RSHIFT = 0xA1;
    private const ushort VK_LCONTROL = 0xA2;
    private const ushort VK_RCONTROL = 0xA3;
    private const ushort VK_LMENU = 0xA4;
    private const ushort VK_RMENU = 0xA5;

    private static readonly ushort[] ModifierVks =
    [
        VK_LCONTROL, VK_RCONTROL,
        VK_LMENU, VK_RMENU,
        VK_LSHIFT, VK_RSHIFT,
    ];

    private static readonly ushort[] MouseTriggerButtonVks =
    [
        VK_MBUTTON, VK_XBUTTON1, VK_XBUTTON2,
    ];

    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_SHOWWINDOW = 0x0040;
    public static readonly nint HWND_TOPMOST = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct INPUT
    {
        public uint type;
        public INPUTUNION U;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public nuint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nuint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, [In] INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(POINT pt);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint gaFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint hWnd, [Out] StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    public static PixelRect GetVirtualDesktopBounds() =>
        new(
            GetSystemMetrics(SM_XVIRTUALSCREEN),
            GetSystemMetrics(SM_YVIRTUALSCREEN),
            GetSystemMetrics(SM_CXVIRTUALSCREEN),
            GetSystemMetrics(SM_CYVIRTUALSCREEN));

    public static IReadOnlyList<PixelRect> GetAllMonitorPhysicalBounds()
    {
        var list = new List<PixelRect>();
        foreach (var screen in WinForms.Screen.AllScreens)
        {
            var b = screen.Bounds;
            list.Add(new PixelRect(b.Left, b.Top, b.Width, b.Height));
        }
        return list;
    }

    public static PixelRect? GetForegroundWindowPhysicalRect()
    {
        var fg = ExplorerInterop.GetForegroundWindow();
        if (fg == nint.Zero)
            return null;

        return TryGetWindowPhysicalRect(fg);
    }

    public static (PixelRect? WindowRect, string? WindowTitle) GetTopLevelWindowAtPoint(int absX, int absY)
    {
        var hwnd = WindowFromPoint(new POINT { X = absX, Y = absY });
        if (hwnd == nint.Zero)
            return (null, null);

        var root = GetAncestor(hwnd, GA_ROOT);
        if (root != nint.Zero)
            hwnd = root;

        var rect = TryGetWindowPhysicalRect(hwnd);
        var sb = new StringBuilder(256);
        var len = GetWindowTextW(hwnd, sb, sb.Capacity);
        var title = len > 0 ? sb.ToString(0, len).Trim() : null;
        return (rect, title);
    }

    private static PixelRect? TryGetWindowPhysicalRect(nint hwnd)
    {
        if (!GetWindowRect(hwnd, out var r))
            return null;

        var w = r.Right - r.Left;
        var h = r.Bottom - r.Top;
        return w > 0 && h > 0 ? new PixelRect(r.Left, r.Top, w, h) : null;
    }

    public static bool IsWithinCurrentScreens(ClickTargetSpec spec)
    {
        if (spec.Mode == ClickCoordinateMode.ActiveWindow)
            return spec.X >= 0 && spec.Y >= 0;

        return ClickTargetSpec.IsPointOnAnyMonitor(spec.X, spec.Y, GetAllMonitorPhysicalBounds());
    }

    /// <summary>
    /// 전역 단축키(Ctrl+Alt+키, v1.3 Ctrl+마우스 뒤로 등) 직후 수식 키 또는 마우스 측면 버튼이
    /// 눌려 있으면 대상 앱이 Ctrl+Click·드래그로 오인하는 현상을 막기 위해 최대 maxWaitMs 동안
    /// 물리 해제를 대기하고, 여전히 눌려 있는 키보드 수식 키에는 논리적 KEYUP을 주입합니다.
    /// (마우스 측면 버튼에는 가상 마우스 업 이벤트를 주입하지 않습니다.)
    /// </summary>
    public static void WaitOrReleaseModifiers(int maxWaitMs = 300)
    {
        var deadline = Environment.TickCount64 + maxWaitMs;
        while (Environment.TickCount64 < deadline)
        {
            if (!AnyModifierOrMouseSideButtonDown())
                return;
            Thread.Sleep(10);
        }

        var keyUps = new List<INPUT>();
        foreach (var vk in ModifierVks)
        {
            if ((GetAsyncKeyState(vk) & 0x8000) != 0)
            {
                keyUps.Add(new INPUT
                {
                    type = INPUT_KEYBOARD,
                    U = new INPUTUNION
                    {
                        ki = new KEYBDINPUT
                        {
                            wVk = vk,
                            dwFlags = KEYEVENTF_KEYUP,
                        },
                    },
                });
            }
        }

        if (keyUps.Count > 0)
        {
            SendInput((uint)keyUps.Count, keyUps.ToArray(), Marshal.SizeOf<INPUT>());
            Thread.Sleep(10);
        }
    }

    private static bool AnyModifierOrMouseSideButtonDown()
    {
        foreach (var vk in ModifierVks)
        {
            if ((GetAsyncKeyState(vk) & 0x8000) != 0)
                return true;
        }

        foreach (var vk in MouseTriggerButtonVks)
        {
            if ((GetAsyncKeyState(vk) & 0x8000) != 0)
                return true;
        }

        return false;
    }

    public static bool PerformClick(int absX, int absY, ClickMouseButton button, bool restoreCursor)
    {
        POINT savedCursor = default;
        var hadSavedCursor = restoreCursor && GetCursorPos(out savedCursor);
        var virtualDesktop = GetVirtualDesktopBounds();
        var (nx, ny) = ClickTargetSpec.NormalizeToVirtualDesktop(absX, absY, virtualDesktop);

        // SetCursorPos로 혼합 DPI 멀티 모니터에서도 정확한 물리 픽셀 이동을 선행 보장
        SetCursorPos(absX, absY);

        var cbSize = Marshal.SizeOf<INPUT>();
        var moveAndClick = BuildClickInputs(nx, ny, button);
        var sent = SendInput((uint)moveAndClick.Length, moveAndClick, cbSize);

        if (button == ClickMouseButton.DoubleLeft && sent > 0)
        {
            Thread.Sleep(35);
            var secondClick = BuildClickInputs(nx, ny, ClickMouseButton.Left);
            sent = SendInput((uint)secondClick.Length, secondClick, cbSize);
        }

        if (hadSavedCursor)
        {
            // 대상 창이 WM_LBUTTONUP을 목표 좌표에서 처리할 수 있도록 짧은 안정화 대기 후 복원
            Thread.Sleep(25);
            SetCursorPos(savedCursor.X, savedCursor.Y);
        }

        return sent > 0;
    }

    private static INPUT[] BuildClickInputs(int normalizedX, int normalizedY, ClickMouseButton button)
    {
        var downFlag = button == ClickMouseButton.Right ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_LEFTDOWN;
        var upFlag = button == ClickMouseButton.Right ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_LEFTUP;

        return
        [
            new INPUT
            {
                type = INPUT_MOUSE,
                U = new INPUTUNION
                {
                    mi = new MOUSEINPUT
                    {
                        dx = normalizedX,
                        dy = normalizedY,
                        dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
                    },
                },
            },
            new INPUT
            {
                type = INPUT_MOUSE,
                U = new INPUTUNION
                {
                    mi = new MOUSEINPUT
                    {
                        dx = normalizedX,
                        dy = normalizedY,
                        dwFlags = downFlag | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
                    },
                },
            },
            new INPUT
            {
                type = INPUT_MOUSE,
                U = new INPUTUNION
                {
                    mi = new MOUSEINPUT
                    {
                        dx = normalizedX,
                        dy = normalizedY,
                        dwFlags = upFlag | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
                    },
                },
            },
        ];
    }
}
