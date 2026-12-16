#if MSIX_PACKAGED
using Windows.ApplicationModel;
using WinHotKey.Core;

namespace WinHotKey.Services;

/// <summary>
/// Microsoft Store (MSIX) 환경 전용 Windows 공식 StartupTask 자동 실행 서비스.
/// </summary>
public sealed class MsixStartupService : IStartupService
{
    public const string DefaultTaskId = "WinHotKeyStartupTask";

    private readonly string _taskId;
    private readonly LoggingService? _logger;

    public bool IsStoreManaged => true;

    public MsixStartupService(string taskId = DefaultTaskId, LoggingService? logger = null)
    {
        _taskId = string.IsNullOrWhiteSpace(taskId) ? DefaultTaskId : taskId;
        _logger = logger;
    }

    public async Task<StartupStatusSnapshot> ReconcileAsync(
        bool configStartAtLoginIntent,
        Action<bool>? syncConfigIntent = null)
    {
        var task = await StartupTask.GetAsync(_taskId).AsTask().ConfigureAwait(false);
        var state = ConvertState(task.State);
        var ui = StartupTaskMapper.Map(state);

        if (ui.IsCheckedInUi != configStartAtLoginIntent)
        {
            syncConfigIntent?.Invoke(ui.IsCheckedInUi);
        }

        _logger?.Info("startup.msix.reconcile", $"task={_taskId} state={state} checked={ui.IsCheckedInUi}");
        return ToSnapshot(ui);
    }

    public async Task<StartupStatusSnapshot> RefreshStatusAsync()
    {
        var task = await StartupTask.GetAsync(_taskId).AsTask().ConfigureAwait(false);
        var state = ConvertState(task.State);
        var ui = StartupTaskMapper.Map(state);
        return ToSnapshot(ui);
    }

    public async Task<StartupToggleResult> SetEnabledAsync(bool enabled)
    {
        var task = await StartupTask.GetAsync(_taskId).AsTask().ConfigureAwait(false);
        MsixStartupState resultingState;

        if (enabled)
        {
            var newState = await task.RequestEnableAsync().AsTask().ConfigureAwait(false);
            resultingState = ConvertState(newState);
        }
        else
        {
            if (task.State == StartupTaskState.Enabled)
            {
                task.Disable();
            }

            // Disable() 이후 실제 OS 상태를 다시 조회(EnabledByPolicy 등 반영)
            var refreshed = await StartupTask.GetAsync(_taskId).AsTask().ConfigureAwait(false);
            resultingState = ConvertState(refreshed.State);
        }

        var ui = StartupTaskMapper.Map(resultingState);
        var blocked = StartupTaskMapper.WasBlockedByUserOrPolicy(enabled, resultingState);

        _logger?.Info("startup.msix.set", $"task={_taskId} requested={enabled} state={resultingState} blocked={blocked}");

        return new StartupToggleResult(
            EffectiveEnabled: ui.IsCheckedInUi,
            NoticeKind: ui.NoticeKind,
            ShowOpenSettingsButton: ui.ShowOpenSettingsButton,
            IsPolicyLocked: ui.IsPolicyLocked,
            WasBlockedByUserOrPolicy: blocked);
    }

    public void UpdateToCurrentPath()
    {
        // MSIX 패키지 설치 경로는 WindowsApps로 고정이므로 경로 갱신 불필요
    }

    public async Task<bool> DisableIfOwnedByCurrentPathAsync()
    {
        var task = await StartupTask.GetAsync(_taskId).AsTask().ConfigureAwait(false);
        if (task.State != StartupTaskState.Enabled)
        {
            _logger?.Info("startup.msix.reset_noop", $"task={_taskId} state={task.State}");
            return false;
        }

        task.Disable();
        _logger?.Info("startup.msix.reset_cleared", $"task={_taskId}");
        return true;
    }

    private static MsixStartupState ConvertState(StartupTaskState state) => state switch
    {
        StartupTaskState.Disabled => MsixStartupState.Disabled,
        StartupTaskState.DisabledByUser => MsixStartupState.DisabledByUser,
        StartupTaskState.Enabled => MsixStartupState.Enabled,
        StartupTaskState.DisabledByPolicy => MsixStartupState.DisabledByPolicy,
        StartupTaskState.EnabledByPolicy => MsixStartupState.EnabledByPolicy,
        _ => MsixStartupState.Disabled,
    };

    private static StartupStatusSnapshot ToSnapshot(StartupTaskUiState ui) => new(
        IsEnabledInOs: ui.IsCheckedInUi,
        IsDisabledByTaskManager: ui.NoticeKind != StartupNoticeKind.None,
        ActionTaken: StartupReconcileAction.NoneChecked,
        MismatchedRegisteredPath: null,
        NoticeKind: ui.NoticeKind,
        ShowOpenSettingsButton: ui.ShowOpenSettingsButton,
        IsPolicyLocked: ui.IsPolicyLocked);
}
#endif
