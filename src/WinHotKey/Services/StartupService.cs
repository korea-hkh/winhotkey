using Microsoft.Win32;
using WinHotKey.Core;

namespace WinHotKey.Services;

public sealed class StartupService : IStartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "WinHotKey";

    private readonly LoggingService? _logger;
    private readonly string _currentExePath;

    public bool IsStoreManaged => false;

    public StartupService(LoggingService? logger = null, string? overrideExePath = null)
    {
        _logger = logger;
        _currentExePath = overrideExePath
            ?? Environment.ProcessPath
            ?? Path.Combine(AppContext.BaseDirectory, "WinHotKey.exe");
    }

    public Task<StartupStatusSnapshot> ReconcileAsync(bool configStartAtLoginIntent, Action<bool>? syncConfigIntent = null) =>
        Task.Run(() => Reconcile(configStartAtLoginIntent, syncConfigIntent));

    public Task<StartupStatusSnapshot> RefreshStatusAsync() =>
        Task.Run(() =>
        {
            var disabledByTaskManager = IsDisabledByTaskManager();
            var registeredRaw = ReadRunValue();
            return new StartupStatusSnapshot(
                IsEnabledInOs: !string.IsNullOrWhiteSpace(registeredRaw),
                IsDisabledByTaskManager: disabledByTaskManager,
                ActionTaken: StartupReconcileAction.NoneChecked,
                MismatchedRegisteredPath: null,
                NoticeKind: disabledByTaskManager ? StartupNoticeKind.DisabledByTaskManager : StartupNoticeKind.None,
                ShowOpenSettingsButton: false,
                IsPolicyLocked: false);
        });

    public Task<StartupToggleResult> SetEnabledAsync(bool enabled) =>
        Task.Run(() =>
        {
            SetEnabled(enabled);
            var disabledByTaskManager = IsDisabledByTaskManager();
            return new StartupToggleResult(
                EffectiveEnabled: enabled,
                NoticeKind: disabledByTaskManager ? StartupNoticeKind.DisabledByTaskManager : StartupNoticeKind.None,
                ShowOpenSettingsButton: false,
                IsPolicyLocked: false,
                WasBlockedByUserOrPolicy: false);
        });

    public Task<bool> DisableIfOwnedByCurrentPathAsync() =>
        Task.Run(DisableIfOwnedByCurrentPath);

    public StartupStatusSnapshot Reconcile(bool configStartAtLoginIntent, Action<bool>? syncConfigIntent = null)
    {
        var registeredRaw = ReadRunValue();
        var registeredExe = StartupDecision.ParseExePathFromRunValue(registeredRaw);
        var registeredExists = !string.IsNullOrWhiteSpace(registeredExe) && File.Exists(registeredExe);

        var decision = StartupDecision.Decide(
            registeredPath: registeredExe,
            currentPath: _currentExePath,
            registeredFileExists: registeredExists,
            configStartAtLoginIntent: configStartAtLoginIntent);

        if (decision.Action == StartupReconcileAction.AutoUpdateToCurrentPath)
        {
            WriteRunValue(_currentExePath);
            _logger?.Info("startup.reconcile", $"action=auto_update old=\"{registeredExe}\" new=\"{_currentExePath}\"");
        }
        else if (decision.Action == StartupReconcileAction.NoneUncheckedSyncConfigFalse && configStartAtLoginIntent)
        {
            syncConfigIntent?.Invoke(false);
            _logger?.Info("startup.reconcile", "action=sync_config_false");
        }
        else if (decision.Action == StartupReconcileAction.ShowMismatchBanner)
        {
            _logger?.Info("startup.reconcile", $"action=mismatch_banner registered=\"{registeredExe}\"");
        }

        var disabledByTaskManager = IsDisabledByTaskManager();
        return new StartupStatusSnapshot(
            IsEnabledInOs: decision.IsCheckedInUi,
            IsDisabledByTaskManager: disabledByTaskManager,
            ActionTaken: decision.Action,
            MismatchedRegisteredPath: decision.MismatchedRegisteredPath,
            NoticeKind: disabledByTaskManager ? StartupNoticeKind.DisabledByTaskManager : StartupNoticeKind.None,
            ShowOpenSettingsButton: false,
            IsPolicyLocked: false);
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled)
            WriteRunValue(_currentExePath);
        else
            DeleteRunValue();

        _logger?.Info("startup.set", $"enabled={enabled} exe=\"{_currentExePath}\"");
    }

    public void UpdateToCurrentPath()
    {
        WriteRunValue(_currentExePath);
        _logger?.Info("startup.update_current", $"exe=\"{_currentExePath}\"");
    }

    /// <summary>
    /// F-20: Run\WinHotKey가 현재 실행 경로를 가리킬 때만 Run과 StartupApproved 값을 함께 삭제합니다.
    /// (파일 I/O 없이 순수 경로 비교만 수행하며, 타 경로 설치본/포터블본의 자동 실행을 보호합니다.)
    /// </summary>
    public bool DisableIfOwnedByCurrentPath()
    {
        var registeredRaw = ReadRunValue();
        if (!StartupDecision.IsOwnedByCurrentPath(registeredRaw, _currentExePath))
        {
            _logger?.Info("startup.reset_preserved", $"current=\"{_currentExePath}\"");
            return false;
        }

        DeleteRunValueStrict();
        DeleteStartupApprovedValueBestEffort();
        _logger?.Info("startup.reset_cleared", $"exe=\"{_currentExePath}\"");
        return true;
    }

    public bool IsDisabledByTaskManager()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupApprovedKeyPath, writable: false);
            var bytes = key?.GetValue(ValueName) as byte[];
            return StartupDecision.IsDisabledByTaskManager(bytes);
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadRunValue()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) as string;
        }
        catch
        {
            return null;
        }
    }

    private static void WriteRunValue(string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        key.SetValue(ValueName, $"\"{exePath}\" --minimized", RegistryValueKind.String);
    }

    private static void DeleteRunValue()
    {
        try
        {
            DeleteRunValueStrict();
        }
        catch
        {
            // Ignore missing key
        }
    }

    private static void DeleteRunValueStrict()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    private static void DeleteStartupApprovedValueBestEffort()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupApprovedKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch
        {
            // StartupApproved는 선택적 정리 대상이므로 권한·부재 오류를 무시
        }
    }
}
