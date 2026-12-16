namespace WinHotKey.Core;

public enum StartupReconcileAction
{
    NoneChecked,
    NoneUncheckedSyncConfigFalse,
    AutoUpdateToCurrentPath,
    ShowMismatchBanner,
}

public sealed record StartupDecisionResult(
    bool IsCheckedInUi,
    StartupReconcileAction Action,
    string? MismatchedRegisteredPath = null);

public static class StartupDecision
{
    /// <summary>
    /// TRD §8.2 5행 진리표에 따라 자동 실행 상태를 판단합니다.
    /// </summary>
    public static StartupDecisionResult Decide(
        string? registeredPath,
        string currentPath,
        bool registeredFileExists,
        bool configStartAtLoginIntent)
    {
        if (string.IsNullOrWhiteSpace(registeredPath))
        {
            return new StartupDecisionResult(
                IsCheckedInUi: false,
                Action: StartupReconcileAction.NoneUncheckedSyncConfigFalse);
        }

        if (PathNormalizer.AreEqual(registeredPath, currentPath))
        {
            return new StartupDecisionResult(
                IsCheckedInUi: true,
                Action: StartupReconcileAction.NoneChecked);
        }

        // 등록 경로 != 현재 경로
        if (!registeredFileExists)
        {
            if (configStartAtLoginIntent)
            {
                return new StartupDecisionResult(
                    IsCheckedInUi: true,
                    Action: StartupReconcileAction.AutoUpdateToCurrentPath);
            }

            return new StartupDecisionResult(
                IsCheckedInUi: true,
                Action: StartupReconcileAction.ShowMismatchBanner,
                MismatchedRegisteredPath: registeredPath);
        }

        // 기존 경로의 실행 파일이 여전히 살아 있음 -> 절대 자동 덮어쓰기 금지
        return new StartupDecisionResult(
            IsCheckedInUi: true,
            Action: StartupReconcileAction.ShowMismatchBanner,
            MismatchedRegisteredPath: registeredPath);
    }

    public static string? ParseExePathFromRunValue(string? runValue)
    {
        if (string.IsNullOrWhiteSpace(runValue))
            return null;

        var trimmed = runValue.Trim();
        if (trimmed.StartsWith('"'))
        {
            var endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
                return trimmed[1..endQuote];
            return trimmed.Trim('"');
        }

        var spaceIdx = trimmed.IndexOf(' ');
        return spaceIdx > 0 ? trimmed[..spaceIdx] : trimmed;
    }

    /// <summary>
    /// F-20: HKCU Run 값이 현재 실행 경로를 가리키고 있는지 파일 I/O 없이 순수 경로 비교로 판별합니다.
    /// </summary>
    public static bool IsOwnedByCurrentPath(string? runValue, string currentPath)
    {
        if (string.IsNullOrWhiteSpace(currentPath))
            return false;

        var registeredExe = ParseExePathFromRunValue(runValue);
        return !string.IsNullOrWhiteSpace(registeredExe) && PathNormalizer.AreEqual(registeredExe, currentPath);
    }

    /// <summary>
    /// StartupApproved REG_BINARY 첫 바이트가 홀수(0x03, 0x07 등)이면 작업 관리자에서 비활성화된 상태입니다.
    /// </summary>
    public static bool IsDisabledByTaskManager(byte[]? startupApprovedBytes)
    {
        if (startupApprovedBytes is null || startupApprovedBytes.Length == 0)
            return false;

        return (startupApprovedBytes[0] & 0x01) != 0;
    }
}
