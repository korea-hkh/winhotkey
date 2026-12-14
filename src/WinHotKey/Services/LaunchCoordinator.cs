using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows.Threading;
using WinHotKey.Core;
using WinHotKey.Core.Config;

namespace WinHotKey.Services;

public sealed class LaunchCoordinator : IDisposable
{
    private const int MaxConcurrentLaunches = 8;
    private const int SlowLaunchNotifyMs = 1500;

    private readonly IFolderLaunchStrategy _newWindowFolderStrategy;
    private readonly IFolderLaunchStrategy _focusFolderStrategy;
    private readonly IFolderLaunchStrategy _newWindowAppStrategy;
    private readonly IFolderLaunchStrategy _focusAppStrategy;
    private readonly IFolderLaunchStrategy _urlLaunchStrategy;
    private readonly IFolderLaunchStrategy _clickLaunchStrategy;
    private readonly Func<LaunchMode> _defaultLaunchModeProvider;
    private readonly Dispatcher _dispatcher;
    private readonly LoggingService _logger;
    private readonly ConcurrentDictionary<Guid, byte> _inFlight = new();
    private readonly SemaphoreSlim _concurrencyLimit = new(MaxConcurrentLaunches, MaxConcurrentLaunches);
    private bool _disposed;

    public event Action<Guid>? SlowLaunchDetected;
    public event Action<HotkeyItemModel, LaunchResult>? LaunchFailed;
    public event Action<HotkeyItemModel, LaunchActionKind>? LaunchSucceeded;

    public LaunchCoordinator(
        IFolderLaunchStrategy newWindowFolderStrategy,
        IFolderLaunchStrategy focusFolderStrategy,
        IFolderLaunchStrategy newWindowAppStrategy,
        IFolderLaunchStrategy focusAppStrategy,
        IFolderLaunchStrategy urlLaunchStrategy,
        IFolderLaunchStrategy clickLaunchStrategy,
        Func<LaunchMode> defaultLaunchModeProvider,
        Dispatcher dispatcher,
        LoggingService logger)
    {
        _newWindowFolderStrategy = newWindowFolderStrategy;
        _focusFolderStrategy = focusFolderStrategy;
        _newWindowAppStrategy = newWindowAppStrategy;
        _focusAppStrategy = focusAppStrategy;
        _urlLaunchStrategy = urlLaunchStrategy;
        _clickLaunchStrategy = clickLaunchStrategy;
        _defaultLaunchModeProvider = defaultLaunchModeProvider;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    /// <summary>
    /// UI 스레드에서 호출되어 즉시 반환합니다(≤ 50ms 목표).
    /// 항목별 단일 비행 + 격리 STA 백그라운드 스레드로 실행합니다.
    /// </summary>
    public void Launch(HotkeyItemModel item, long? triggerTimestamp = null)
    {
        if (_disposed) return;
        if (!item.IsSupportedType) return;
        if (!_inFlight.TryAdd(item.Id, 0)) return;

        if (!_concurrencyLimit.Wait(0))
        {
            _inFlight.TryRemove(item.Id, out _);
            _logger.Warn("launch.concurrency_limit", $"item={item.Id}");
            return;
        }

        var expandedPath = item.IsUrlType || item.IsClickType || item.IsAppsFolderTarget
            ? item.TargetPath.Trim()
            : PathNormalizer.Expand(item.TargetPath);
        var strategy = ResolveStrategy(item);

        var thread = new Thread(() =>
        {
            using var slowTimer = new Timer(
                _ => _dispatcher.BeginInvoke(() => SlowLaunchDetected?.Invoke(item.Id)),
                null,
                SlowLaunchNotifyMs,
                Timeout.Infinite);

            try
            {
                var result = strategy.Launch(expandedPath);
                slowTimer.Change(Timeout.Infinite, Timeout.Infinite);

                if (result.Success)
                {
                    _dispatcher.BeginInvoke(() => LaunchSucceeded?.Invoke(item, result.ActionKind));
                }
                else
                {
                    _logger.Warn(
                        "launch.failed",
                        $"item={item.Id} error={result.Win32ErrorCode?.ToString() ?? "none"} msg=\"{result.ErrorMessage}\" path=\"{item.TargetPath}\"");
                    _dispatcher.BeginInvoke(() => LaunchFailed?.Invoke(item, result));
                }
            }
            catch (Exception ex)
            {
                slowTimer.Change(Timeout.Infinite, Timeout.Infinite);
                _logger.Error("launch.exception", $"item={item.Id} ex=\"{ex.Message}\"");
                var fail = new LaunchResult(false, PathStatus.Missing, ErrorMessage: ex.Message);
                _dispatcher.BeginInvoke(() => LaunchFailed?.Invoke(item, fail));
            }
            finally
            {
                _inFlight.TryRemove(item.Id, out _);
                _concurrencyLimit.Release();
            }
        })
        {
            IsBackground = true,
            Name = $"WinHotKey-Launch-{item.Id:N}",
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        if (triggerTimestamp.HasValue)
        {
            var dispatchMs = (Stopwatch.GetTimestamp() - triggerTimestamp.Value) * 1000.0 / Stopwatch.Frequency;
            _logger.Debug("hotkey.dispatch_ms", $"item={item.Id} ms={dispatchMs:F2}");
        }
    }

    public LaunchMode GetEffectiveLaunchMode(HotkeyItemModel item)
    {
        var globalDefault = _defaultLaunchModeProvider();
        return string.IsNullOrWhiteSpace(item.LaunchMode)
            ? globalDefault
            : ExplorerPathMatcher.ParseLaunchMode(item.LaunchMode, globalDefault);
    }

    private IFolderLaunchStrategy ResolveStrategy(HotkeyItemModel item)
    {
        if (item.IsUrlType)
            return _urlLaunchStrategy;
        if (item.IsClickType)
            return _clickLaunchStrategy;

        var effectiveMode = GetEffectiveLaunchMode(item);

        if (item.IsAppType)
            return effectiveMode == LaunchMode.FocusExisting ? _focusAppStrategy : _newWindowAppStrategy;

        return effectiveMode == LaunchMode.FocusExisting ? _focusFolderStrategy : _newWindowFolderStrategy;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _concurrencyLimit.Dispose();
    }
}
