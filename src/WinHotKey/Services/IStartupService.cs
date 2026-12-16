using WinHotKey.Core;

namespace WinHotKey.Services;

public sealed record StartupStatusSnapshot(
    bool IsEnabledInOs,
    bool IsDisabledByTaskManager,
    StartupReconcileAction ActionTaken,
    string? MismatchedRegisteredPath,
    StartupNoticeKind NoticeKind = StartupNoticeKind.None,
    bool ShowOpenSettingsButton = false,
    bool IsPolicyLocked = false);

public sealed record StartupToggleResult(
    bool EffectiveEnabled,
    StartupNoticeKind NoticeKind,
    bool ShowOpenSettingsButton,
    bool IsPolicyLocked,
    bool WasBlockedByUserOrPolicy);

public interface IStartupService
{
    bool IsStoreManaged { get; }
    Task<StartupStatusSnapshot> ReconcileAsync(bool configStartAtLoginIntent, Action<bool>? syncConfigIntent = null);
    Task<StartupStatusSnapshot> RefreshStatusAsync();
    Task<StartupToggleResult> SetEnabledAsync(bool enabled);
    void UpdateToCurrentPath();
    Task<bool> DisableIfOwnedByCurrentPathAsync();
}
