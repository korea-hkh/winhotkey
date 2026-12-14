using WinHotKey.Core;
using WinHotKey.Core.Localization;
using WinHotKey.Native;

namespace WinHotKey.Services;

/// <summary>
/// F-11: 이미 해당 폴더가 파일 탐색기에 열려 있으면 새 창 대신 기존 창을 앞으로 가져오고,
/// 열려 있지 않으면 새 탐색기 창을 여는 전략 (v1.1 핵심).
/// </summary>
public sealed class FocusOrOpenFolderStrategy : IFolderLaunchStrategy
{
    private readonly IFolderLaunchStrategy _newWindowFallback;
    private readonly WindowFocusService _focusService;
    private readonly Func<IReadOnlyList<ExplorerWindowCandidate>> _windowEnumerator;

    public FocusOrOpenFolderStrategy(
        IFolderLaunchStrategy newWindowFallback,
        WindowFocusService focusService,
        Func<IReadOnlyList<ExplorerWindowCandidate>>? windowEnumerator = null)
    {
        _newWindowFallback = newWindowFallback;
        _focusService = focusService;
        _windowEnumerator = windowEnumerator ?? ExplorerInterop.EnumerateOpenExplorerWindows;
    }

    public LaunchResult Launch(string expandedPath)
    {
        if (string.IsNullOrWhiteSpace(expandedPath))
            return new LaunchResult(false, PathStatus.Missing, ErrorMessage: Strings.Get("Launch.EmptyPath"), ActionKind: LaunchActionKind.Failed);

        // 먼저 폴더 존재 여부를 STA 워커 내부에서 확인 (삭제된 경로에 대한 오동작 방지)
        if (!Directory.Exists(expandedPath))
        {
            return new LaunchResult(
                false,
                PathStatus.Missing,
                Win32ErrorCode: 2,
                ErrorMessage: Strings.Get("Launch.FolderNotFound"),
                ActionKind: LaunchActionKind.Failed);
        }

        // 열린 탐색기 창 중 동일 경로 탐색 (Windows 11 활성 탭 우선)
        var candidates = _windowEnumerator();
        var matchingHwnd = ExplorerPathMatcher.FindBestMatchingWindow(expandedPath, candidates);
        if (matchingHwnd.HasValue && _focusService.FocusWindow(matchingHwnd.Value))
        {
            return new LaunchResult(true, PathStatus.Ok, ActionKind: LaunchActionKind.Focused);
        }

        // 일치하는 탐색기 창이 없으면 새 창으로 열기
        return _newWindowFallback.Launch(expandedPath);
    }
}

/// <summary>
/// F-14 잔여: 독립 실행 파일(.exe) 앱이 이미 실행 중이면 포커스 ↔ 최소화 토글하고,
/// 실행 중이 아니면 새로 실행하는 전략.
/// </summary>
public sealed class FocusOrToggleAppStrategy : IFolderLaunchStrategy
{
    private readonly IFolderLaunchStrategy _appLaunchFallback;
    private readonly WindowFocusService _focusService;

    public FocusOrToggleAppStrategy(
        IFolderLaunchStrategy appLaunchFallback,
        WindowFocusService focusService)
    {
        _appLaunchFallback = appLaunchFallback;
        _focusService = focusService;
    }

    public LaunchResult Launch(string expandedPath)
    {
        if (string.IsNullOrWhiteSpace(expandedPath))
            return _appLaunchFallback.Launch(expandedPath);

        // .exe 직접 경로인 경우 실행 중 창 포커스 ↔ 최소화 토글 시도
        if (expandedPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(expandedPath))
        {
            var action = _focusService.TryFocusOrToggleAppByExePath(expandedPath);
            if (action.HasValue)
                return new LaunchResult(true, PathStatus.Ok, ActionKind: action.Value);
        }

        // 실행 중이 아니거나 shell:AppsFolder / .lnk인 경우 기본 실행 전략 위임
        return _appLaunchFallback.Launch(expandedPath);
    }
}
