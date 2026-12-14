using Microsoft.Win32;
using WinHotKey.Core;

namespace WinHotKey.Services;

public sealed record StartupStatusSnapshot(
    bool IsEnabledInRegistry,
    bool IsDisabledByTaskManager,
    StartupReconcileAction ActionTaken,
    string? MismatchedRegisteredPath);

public sealed class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "WinHotKey";

    private readonly LoggingService? _logger;
    private readonly string _currentExePath;

    public StartupService(LoggingService? logger = null, string? overrideExePath = null)
    {
        _logger = logger;
        _currentExePath = overrideExePath
            ?? Environment.ProcessPath
            ?? Path.Combine(AppContext.BaseDirectory, "WinHotKey.exe");
    }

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
            IsEnabledInRegistry: decision.IsCheckedInUi,
            IsDisabledByTaskManager: disabledByTaskManager,
            ActionTaken: decision.Action,
            MismatchedRegisteredPath: decision.MismatchedRegisteredPath);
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
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch
        {
            // Ignore missing key
        }
    }
}
