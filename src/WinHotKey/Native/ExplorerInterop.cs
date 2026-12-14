using System.Runtime.InteropServices;
using System.Text;
using WinHotKey.Core;

namespace WinHotKey.Native;

internal static class ExplorerInterop
{
    public const int SW_SHOW = 5;
    public const int SW_MINIMIZE = 6;
    public const int SW_RESTORE = 9;
    public const uint GW_OWNER = 4;
    public const int GWL_EXSTYLE = -20;
    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private static readonly Guid CLSID_ShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    private static readonly Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private static readonly Guid IID_IOleWindow = new("00000114-0000-0000-C000-000000000046");

    public delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool BringWindowToTop(nint hWnd);

    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll")]
    public static extern nint GetWindow(nint hWnd, uint uCmd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static extern nint GetWindowLongPtr(nint hWnd, int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern nint FindWindowExW(nint hWndParent, nint hWndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseHandle(nint hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool QueryFullProcessImageNameW(nint hProcess, uint dwFlags, [Out] StringBuilder lpExeName, ref uint lpdwSize);

    /// <summary>
    /// IShellWindows COM을 통해 현재 열려 있는 파일 탐색기 창(및 Windows 11 탭) 목록을 조회합니다.
    /// 반드시 STA 스레드에서 호출해야 합니다.
    /// </summary>
    public static IReadOnlyList<ExplorerWindowCandidate> EnumerateOpenExplorerWindows()
    {
        var results = new List<ExplorerWindowCandidate>();
        var shellWindowsType = Type.GetTypeFromCLSID(CLSID_ShellWindows);
        if (shellWindowsType is null)
            return results;

        object? shellWindowsObj = null;
        try
        {
            shellWindowsObj = Activator.CreateInstance(shellWindowsType);
            if (shellWindowsObj is not IShellWindowsDisp shellWindows)
                return results;

            var count = shellWindows.Count;
            var activeTabCache = new Dictionary<nint, nint>();

            for (var i = 0; i < count; i++)
            {
                object? itemObj = null;
                try
                {
                    itemObj = shellWindows.Item(i);
                    if (itemObj is not IWebBrowserAppDisp browser)
                        continue;

                    var fullName = browser.FullName;
                    if (string.IsNullOrWhiteSpace(fullName) ||
                        !fullName.EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var locationUrl = browser.LocationURL;
                    if (string.IsNullOrWhiteSpace(locationUrl))
                        continue;

                    var topHwnd = (nint)browser.HWND;
                    if (topHwnd == nint.Zero || !IsWindow(topHwnd))
                        continue;

                    var isActiveTab = DetermineIsActiveTab(itemObj, topHwnd, activeTabCache);
                    results.Add(new ExplorerWindowCandidate(topHwnd, locationUrl, isActiveTab));
                }
                catch
                {
                    // 개별 탐색기 창이 닫히는 중일 수 있으므로 무시하고 계속 진행
                }
                finally
                {
                    if (itemObj is not null && Marshal.IsComObject(itemObj))
                        Marshal.ReleaseComObject(itemObj);
                }
            }
        }
        catch
        {
            // COM 조회 실패 시 빈 목록 반환 (새 창 열기 폴백)
        }
        finally
        {
            if (shellWindowsObj is not null && Marshal.IsComObject(shellWindowsObj))
                Marshal.ReleaseComObject(shellWindowsObj);
        }

        return results;
    }

    private static bool DetermineIsActiveTab(
        object browserObj,
        nint topHwnd,
        Dictionary<nint, nint> activeTabCache)
    {
        if (!activeTabCache.TryGetValue(topHwnd, out var activeTabHwnd))
        {
            activeTabHwnd = FindWindowExW(topHwnd, nint.Zero, "ShellTabWindowClass", null);
            activeTabCache[topHwnd] = activeTabHwnd;
        }

        // Windows 10 또는 단일 탭 구조(ShellTabWindowClass 없음)
        if (activeTabHwnd == nint.Zero)
            return true;

        if (browserObj is not IServiceProviderCom sp)
            return true;

        var sid = SID_STopLevelBrowser;
        var iid = IID_IOleWindow;
        if (sp.QueryService(ref sid, ref iid, out var oleWinObj) != 0 || oleWinObj is null)
            return true;

        try
        {
            if (oleWinObj is IOleWindowCom oleWin && oleWin.GetWindow(out var tabHwnd) == 0 && tabHwnd != nint.Zero)
                return tabHwnd == activeTabHwnd;
        }
        finally
        {
            if (Marshal.IsComObject(oleWinObj))
                Marshal.ReleaseComObject(oleWinObj);
        }

        return true;
    }

    public static string? TryGetProcessExecutablePath(uint processId)
    {
        var hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (hProc == nint.Zero)
            return null;

        try
        {
            var sb = new StringBuilder(1024);
            var size = (uint)sb.Capacity;
            return QueryFullProcessImageNameW(hProc, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally
        {
            CloseHandle(hProc);
        }
    }

    [ComImport]
    [Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85")]
    [InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    private interface IShellWindowsDisp
    {
        [DispId(1610743808)]
        int Count { get; }

        [DispId(0)]
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object? Item([In] object index);
    }

    [ComImport]
    [Guid("0002DF05-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    private interface IWebBrowserAppDisp
    {
        [DispId(211)]
        string LocationURL { get; }

        [DispId(-515)]
        long HWND { get; }

        [DispId(400)]
        string FullName { get; }
    }

    [ComImport]
    [Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProviderCom
    {
        [PreserveSig]
        int QueryService([In] ref Guid guidService, [In] ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppvObject);
    }

    [ComImport]
    [Guid("00000114-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOleWindowCom
    {
        [PreserveSig]
        int GetWindow(out nint phwnd);

        [PreserveSig]
        int ContextSensitiveHelp([MarshalAs(UnmanagedType.Bool)] bool fEnterMode);
    }
}
