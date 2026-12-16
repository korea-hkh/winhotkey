namespace WinHotKey.Core;

/// <summary>
/// WinRT Windows.ApplicationModel.StartupTaskState를 순수 로직으로 미러링한 열거형(단위 테스트 가능).
/// </summary>
public enum MsixStartupState
{
    Disabled = 0,
    DisabledByUser = 1,
    Enabled = 2,
    DisabledByPolicy = 3,
    EnabledByPolicy = 4,
}

public enum StartupNoticeKind
{
    None = 0,
    DisabledByTaskManager = 1,    // 비패키지 StartupApproved 홀수 바이트
    DisabledByUserInSettings = 2, // MSIX StartupTaskState.DisabledByUser (+ [시작 앱 설정 열기] 버튼)
    DisabledByPolicy = 3,         // MSIX StartupTaskState.DisabledByPolicy (조직 정책 차단)
    EnabledByPolicy = 4,          // MSIX StartupTaskState.EnabledByPolicy (조직 정책 강제 활성)
}

public sealed record StartupTaskUiState(
    bool IsCheckedInUi,
    StartupNoticeKind NoticeKind,
    bool ShowOpenSettingsButton,
    bool IsPolicyLocked);

/// <summary>
/// MSIX StartupTask 5상태를 UI 체크박스·안내 문구·[시작 앱 설정 열기] 버튼 표시 여부로 변환하는 순수 매퍼.
/// </summary>
public static class StartupTaskMapper
{
    public static StartupTaskUiState Map(MsixStartupState state) => state switch
    {
        MsixStartupState.Enabled => new StartupTaskUiState(
            IsCheckedInUi: true,
            NoticeKind: StartupNoticeKind.None,
            ShowOpenSettingsButton: false,
            IsPolicyLocked: false),

        MsixStartupState.EnabledByPolicy => new StartupTaskUiState(
            IsCheckedInUi: true,
            NoticeKind: StartupNoticeKind.EnabledByPolicy,
            ShowOpenSettingsButton: false,
            IsPolicyLocked: true),

        MsixStartupState.Disabled => new StartupTaskUiState(
            IsCheckedInUi: false,
            NoticeKind: StartupNoticeKind.None,
            ShowOpenSettingsButton: false,
            IsPolicyLocked: false),

        MsixStartupState.DisabledByUser => new StartupTaskUiState(
            IsCheckedInUi: false,
            NoticeKind: StartupNoticeKind.DisabledByUserInSettings,
            ShowOpenSettingsButton: true,
            IsPolicyLocked: false),

        MsixStartupState.DisabledByPolicy => new StartupTaskUiState(
            IsCheckedInUi: false,
            NoticeKind: StartupNoticeKind.DisabledByPolicy,
            ShowOpenSettingsButton: false,
            IsPolicyLocked: true),

        _ => new StartupTaskUiState(
            IsCheckedInUi: false,
            NoticeKind: StartupNoticeKind.None,
            ShowOpenSettingsButton: false,
            IsPolicyLocked: false),
    };

    public static bool WasBlockedByUserOrPolicy(bool requestedEnable, MsixStartupState resultingState) =>
        (requestedEnable && resultingState is MsixStartupState.DisabledByUser or MsixStartupState.DisabledByPolicy)
        || (!requestedEnable && resultingState == MsixStartupState.EnabledByPolicy);

    /// <summary>
    /// Windows '시작 프로그램 > 시작 앱' 설정 페이지 공식 URI.
    /// (Windows 10/11 공통 지원 — 특정 앱 직접 포커스 파라미터는 OS 미지원)
    /// </summary>
    public const string StartupSettingsUri = "ms-settings:startupapps";
}
