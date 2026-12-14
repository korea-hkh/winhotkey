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

    private readonly IFolderLaunchStrategy _newWindowStrategy;
    private readonly IFolderLaunchStrategy _appLaunchStrategy;
    private readonly Dispatcher _dispatcher;
    private readonly LoggingService _logger;
    private readonly ConcurrentDictionary<Guid, byte> _inFlight = new();
    private readonly SemaphoreSlim _concurrencyLimit = new(MaxConcurrentLaunches, MaxConcurrentLaunches);
    private bool _disposed;

    public event Action<Guid>? SlowLaunchDetected;
    public event Action<HotkeyItemModel, LaunchResult>? LaunchFailed;
    public event Action<Guid>? LaunchSucceeded;

    public LaunchCoordinator(
        IFolderLaunchStrategy newWindowStrategy,
        IFolderLaunchStrategy appLaunchStrategy,
        Dispatcher dispatcher,
        LoggingService logger)
    {
        _newWindowStrategy = newWindowStrategy;
        _appLaunchStrategy = appLaunchStrategy;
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

        var expandedPath = item.IsAppsFolderTarget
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
                    _dispatcher.BeginInvoke(() => LaunchSucceeded?.Invoke(item.Id));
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

    private IFolderLaunchStrategy ResolveStrategy(HotkeyItemModel item)
    {
        if (item.IsAppType)
            return _appLaunchStrategy;

        // 폴더는 v1.0에서 newWindow 전략 사용 (v1.1에서 FocusExisting 분기 추가)
        return _newWindowStrategy;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _concurrencyLimit.Dispose();
    }
}
