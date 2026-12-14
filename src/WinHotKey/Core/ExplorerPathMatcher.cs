namespace WinHotKey.Core;

public sealed record ExplorerWindowCandidate(
    nint TopLevelHwnd,
    string LocationUrl,
    bool IsActiveTab = true);

public static class ExplorerPathMatcher
{
    /// <summary>
    /// IShellWindows의 LocationURL("file:///C:/Users/...")을 로컬/UNC 경로로 디코딩합니다.
    /// </summary>
    public static string? TryParseFileUrlToLocalPath(string? locationUrl)
    {
        if (string.IsNullOrWhiteSpace(locationUrl))
            return null;

        var trimmed = locationUrl.Trim();
        if (!trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            return null;

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || !uri.IsFile)
            return null;

        var localPath = uri.LocalPath;
        return string.IsNullOrWhiteSpace(localPath) ? null : localPath;
    }

    /// <summary>
    /// 대상 폴더와 일치하는 열린 파일 탐색기 창 중 가장 적합한 HWND를 선택합니다.
    /// Windows 11 다중 탭 환경에서는 활성 탭(IsActiveTab == true)으로 열려 있는 창을 우선합니다.
    /// </summary>
    public static nint? FindBestMatchingWindow(
        string targetFolderPath,
        IEnumerable<ExplorerWindowCandidate> candidates)
    {
        var normalizedTarget = PathNormalizer.Normalize(targetFolderPath);
        if (string.IsNullOrEmpty(normalizedTarget))
            return null;

        nint? inactiveTabFallback = null;

        foreach (var candidate in candidates)
        {
            if (candidate.TopLevelHwnd == nint.Zero)
                continue;

            var localPath = TryParseFileUrlToLocalPath(candidate.LocationUrl);
            if (localPath is null)
                continue;

            if (!PathNormalizer.AreEqual(localPath, normalizedTarget))
                continue;

            if (candidate.IsActiveTab)
                return candidate.TopLevelHwnd;

            inactiveTabFallback ??= candidate.TopLevelHwnd;
        }

        return inactiveTabFallback;
    }

    public static LaunchMode ParseLaunchMode(string? modeText, LaunchMode fallback = LaunchMode.FocusExisting)
    {
        if (string.Equals(modeText, "focusExisting", StringComparison.OrdinalIgnoreCase))
            return LaunchMode.FocusExisting;
        if (string.Equals(modeText, "newWindow", StringComparison.OrdinalIgnoreCase))
            return LaunchMode.NewWindow;
        return fallback;
    }

    public static string ToConfigString(LaunchMode mode) =>
        mode == LaunchMode.FocusExisting ? "focusExisting" : "newWindow";
}
