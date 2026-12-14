using WinHotKey.Core;
using WinHotKey.Native;

namespace WinHotKey.Services;

public sealed class WindowFocusService
{
    /// <summary>
    /// 지정된 창을 안전하게 최상단으로 활성화합니다.
    /// 최소화(IsIconic)된 경우에만 SW_RESTORE를 호출하여 최대화 창이 축소되지 않도록 보존합니다.
    /// </summary>
    public bool FocusWindow(nint hwnd)
    {
        if (hwnd == nint.Zero || !ExplorerInterop.IsWindow(hwnd))
            return false;

        if (ExplorerInterop.IsIconic(hwnd))
            ExplorerInterop.ShowWindow(hwnd, ExplorerInterop.SW_RESTORE);

        if (ExplorerInterop.SetForegroundWindow(hwnd))
            return true;

        // 트레이 메뉴 등 포그라운드 잠금이 걸린 상황의 안전한 스레드 입력 연결 폴백
        var fgHwnd = ExplorerInterop.GetForegroundWindow();
        var currentThread = ExplorerInterop.GetCurrentThreadId();
        var fgThread = fgHwnd != nint.Zero ? ExplorerInterop.GetWindowThreadProcessId(fgHwnd, out _) : 0;
        var targetThread = ExplorerInterop.GetWindowThreadProcessId(hwnd, out _);

        var attachedFg = false;
        var attachedTarget = false;
        try
        {
            if (fgThread != 0 && fgThread != currentThread)
                attachedFg = ExplorerInterop.AttachThreadInput(currentThread, fgThread, true);
            if (targetThread != 0 && targetThread != currentThread && targetThread != fgThread)
                attachedTarget = ExplorerInterop.AttachThreadInput(currentThread, targetThread, true);

            ExplorerInterop.BringWindowToTop(hwnd);
            return ExplorerInterop.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attachedTarget)
                ExplorerInterop.AttachThreadInput(currentThread, targetThread, false);
            if (attachedFg)
                ExplorerInterop.AttachThreadInput(currentThread, fgThread, false);
        }
    }

    public bool MinimizeWindow(nint hwnd)
    {
        if (hwnd == nint.Zero || !ExplorerInterop.IsWindow(hwnd))
            return false;

        return ExplorerInterop.ShowWindow(hwnd, ExplorerInterop.SW_MINIMIZE);
    }

    /// <summary>
    /// 실행 파일(.exe) 경로와 일치하는 실행 중인 앱 창을 찾아 포커스하거나,
    /// 이미 최상단 활성 창이면 최소화(토글)합니다. 실행 중인 창이 없으면 null을 반환합니다.
    /// </summary>
    public LaunchActionKind? TryFocusOrToggleAppByExePath(string expandedExePath)
    {
        var targetNorm = PathNormalizer.Normalize(expandedExePath);
        if (string.IsNullOrEmpty(targetNorm))
            return null;

        var matchingHwnd = FindTopMostWindowForExecutable(targetNorm);
        if (matchingHwnd == nint.Zero)
            return null;

        var fgHwnd = ExplorerInterop.GetForegroundWindow();
        if (fgHwnd == matchingHwnd && !ExplorerInterop.IsIconic(matchingHwnd))
        {
            MinimizeWindow(matchingHwnd);
            return LaunchActionKind.Minimized;
        }

        FocusWindow(matchingHwnd);
        return LaunchActionKind.Focused;
    }

    private static nint FindTopMostWindowForExecutable(string normalizedExePath)
    {
        nint found = nint.Zero;
        var pidPathCache = new Dictionary<uint, string?>();

        ExplorerInterop.EnumWindows((hwnd, _) =>
        {
            if (!ExplorerInterop.IsWindowVisible(hwnd))
                return true;

            // 소유자가 있는 팝업/다이얼로그 창 및 ToolWindow 제외
            if (ExplorerInterop.GetWindow(hwnd, ExplorerInterop.GW_OWNER) != nint.Zero)
                return true;

            var exStyle = ExplorerInterop.GetWindowLongPtr(hwnd, ExplorerInterop.GWL_EXSTYLE);
            if ((exStyle.ToInt64() & NativeMethods.WS_EX_TOOLWINDOW) != 0)
                return true;

            ExplorerInterop.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0)
                return true;

            if (!pidPathCache.TryGetValue(pid, out var exePath))
            {
                exePath = ExplorerInterop.TryGetProcessExecutablePath(pid);
                pidPathCache[pid] = exePath;
            }

            if (!string.IsNullOrWhiteSpace(exePath) && PathNormalizer.AreEqual(exePath, normalizedExePath))
            {
                found = hwnd;
                return false; // Z-order 최상위 일치 창 발견 -> 열거 중단
            }

            return true;
        }, nint.Zero);

        return found;
    }
}
