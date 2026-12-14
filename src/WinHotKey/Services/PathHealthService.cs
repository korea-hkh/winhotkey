using System.Collections.Concurrent;
using System.Net.NetworkInformation;
using System.Windows.Threading;
using Microsoft.Win32;
using WinHotKey.Core;
using WinHotKey.Core.Config;
using WinHotKey.Native;

namespace WinHotKey.Services;

public sealed class PathHealthService : IDisposable
{
    private const int ProbeTimeoutMs = 1500;
    private const int WindowActivatedDebounceMs = 3000;
    private const int DeviceChangeDebounceMs = 500;
    private const int NetworkChangeDebounceMs = 2000;

    private readonly Dispatcher _dispatcher;
    private readonly LoggingService _logger;
    private readonly ConcurrentDictionary<string, Task<PathStatus>> _activeProbes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<IReadOnlyList<HotkeyItemModel>> _itemsProvider;
    private readonly InstalledAppsService? _installedAppsService;

    private long _lastWindowActivatedCheckTicks;
    private Timer? _deviceDebounceTimer;
    private Timer? _networkDebounceTimer;
    private bool _disposed;

    public event Action<string, PathStatus>? PathStatusUpdated;

    public PathHealthService(
        Dispatcher dispatcher,
        LoggingService logger,
        Func<IReadOnlyList<HotkeyItemModel>> itemsProvider,
        InstalledAppsService? installedAppsService = null)
    {
        _dispatcher = dispatcher;
        _logger = logger;
        _itemsProvider = itemsProvider;
        _installedAppsService = installedAppsService;

        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public void CheckAll(IEnumerable<HotkeyItemModel> items)
    {
        if (_disposed) return;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (!item.IsSupportedType || string.IsNullOrWhiteSpace(item.TargetPath))
                continue;

            if (item.IsUrlType)
            {
                var ok = UrlNormalizer.TryNormalize(item.TargetPath, out _, out _);
                NotifyStatus(item.TargetPath, ok ? PathStatus.Ok : PathStatus.Missing);
                continue;
            }

            if (item.IsClickType)
            {
                var ok = ClickTargetSpec.TryParse(item.TargetPath, out var spec, out _) &&
                         ScreenClickInterop.IsWithinCurrentScreens(spec);
                NotifyStatus(item.TargetPath, ok ? PathStatus.Ok : PathStatus.Missing);
                continue;
            }

            if (item.IsAppType)
            {
                if (seen.Add(item.TargetPath))
                    _ = CheckAppItemAsync(item);
                continue;
            }

            var norm = PathNormalizer.Normalize(item.TargetPath);
            if (!string.IsNullOrEmpty(norm) && seen.Add(norm))
            {
                _ = CheckPathInternalAsync(norm, PathNormalizer.Expand(item.TargetPath));
            }
        }
    }

    public void CheckAllOnWindowActivated(IEnumerable<HotkeyItemModel> items)
    {
        var now = Environment.TickCount64;
        var prev = Interlocked.Read(ref _lastWindowActivatedCheckTicks);
        if (now - prev < WindowActivatedDebounceMs)
            return;

        Interlocked.Exchange(ref _lastWindowActivatedCheckTicks, now);
        CheckAll(items);
    }

    public void Recheck(HotkeyItemModel item)
    {
        if (_disposed || !item.IsSupportedType || string.IsNullOrWhiteSpace(item.TargetPath))
            return;

        if (item.IsUrlType)
        {
            var ok = UrlNormalizer.TryNormalize(item.TargetPath, out _, out _);
            NotifyStatus(item.TargetPath, ok ? PathStatus.Ok : PathStatus.Missing);
            return;
        }

        if (item.IsClickType)
        {
            var ok = ClickTargetSpec.TryParse(item.TargetPath, out var spec, out _) &&
                     ScreenClickInterop.IsWithinCurrentScreens(spec);
            NotifyStatus(item.TargetPath, ok ? PathStatus.Ok : PathStatus.Missing);
            return;
        }

        if (item.IsAppType)
        {
            _ = CheckAppItemAsync(item);
            return;
        }

        var norm = PathNormalizer.Normalize(item.TargetPath);
        if (string.IsNullOrEmpty(norm))
            return;

        _ = CheckPathInternalAsync(norm, PathNormalizer.Expand(item.TargetPath));
    }

    private async Task CheckAppItemAsync(HotkeyItemModel item)
    {
        if (item.IsAppsFolderTarget)
        {
            if (_installedAppsService is not null)
            {
                await _installedAppsService.GetInstalledAppsAsync().ConfigureAwait(false);
                var exists = _installedAppsService.FindByTargetPath(item.TargetPath) is not null;
                NotifyStatus(item.TargetPath, exists ? PathStatus.Ok : PathStatus.Missing);
            }
            else
            {
                NotifyStatus(item.TargetPath, PathStatus.Ok);
            }
            return;
        }

        var expanded = PathNormalizer.Expand(item.TargetPath);
        var norm = PathNormalizer.Normalize(item.TargetPath);
        var fileExists = await Task.Run(() =>
        {
            try { return File.Exists(expanded); } catch { return false; }
        }).ConfigureAwait(false);
        NotifyStatus(norm, fileExists ? PathStatus.Ok : PathStatus.Missing);
    }

    public void NotifyVolumeDeviceChanged()
    {
        if (_disposed) return;
        _deviceDebounceTimer ??= new Timer(_ => DispatchCheckAll(), null, Timeout.Infinite, Timeout.Infinite);
        _deviceDebounceTimer.Change(DeviceChangeDebounceMs, Timeout.Infinite);
    }

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        if (_disposed) return;
        _networkDebounceTimer ??= new Timer(_ => DispatchCheckAll(), null, Timeout.Infinite, Timeout.Infinite);
        _networkDebounceTimer.Change(NetworkChangeDebounceMs, Timeout.Infinite);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_disposed) return;
        DispatchCheckAll();
    }

    private void DispatchCheckAll()
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            CheckAll(_itemsProvider());
        });
    }

    private async Task CheckPathInternalAsync(string normalizedPath, string expandedPath)
    {
        var probeTask = _activeProbes.GetOrAdd(normalizedPath, _ => RunDedicatedProbeAsync(normalizedPath, expandedPath));

        var completed = await Task.WhenAny(probeTask, Task.Delay(ProbeTimeoutMs)).ConfigureAwait(false);
        if (completed == probeTask)
        {
            var status = await probeTask.ConfigureAwait(false);
            NotifyStatus(normalizedPath, status);
        }
        else
        {
            // 1.5초 초과 -> 즉시 Offline 표시, 실제 완료 시 자연 복구 갱신
            NotifyStatus(normalizedPath, PathStatus.Offline);
            _ = probeTask.ContinueWith(
                t =>
                {
                    if (t.Status == TaskStatus.RanToCompletion)
                        NotifyStatus(normalizedPath, t.Result);
                },
                TaskScheduler.Default);
        }
    }

    private Task<PathStatus> RunDedicatedProbeAsync(string normalizedPath, string expandedPath)
    {
        var tcs = new TaskCompletionSource<PathStatus>(TaskCreationOptions.RunContinuationsAsynchronously);

        var thread = new Thread(() =>
        {
            try
            {
                var exists = Directory.Exists(expandedPath);
                tcs.TrySetResult(exists ? PathStatus.Ok : PathStatus.Missing);
            }
            catch
            {
                tcs.TrySetResult(PathStatus.Missing);
            }
            finally
            {
                _activeProbes.TryRemove(normalizedPath, out _);
            }
        })
        {
            IsBackground = true,
            Name = "WinHotKey-PathProbe",
        };

        thread.Start();
        return tcs.Task;
    }

    private void NotifyStatus(string normalizedPath, PathStatus status)
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            PathStatusUpdated?.Invoke(normalizedPath, status);
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _deviceDebounceTimer?.Dispose();
        _networkDebounceTimer?.Dispose();
    }
}

public sealed class WindowsDropPathInspector : IDropPathInspector
{
    private const int DirCheckTimeoutMs = 500;

    public bool IsDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var task = Task.Run(() =>
        {
            try
            {
                return Directory.Exists(path);
            }
            catch
            {
                return false;
            }
        });

        return task.Wait(DirCheckTimeoutMs) && task.Result;
    }

    public bool IsFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var task = Task.Run(() =>
        {
            try
            {
                return File.Exists(path);
            }
            catch
            {
                return false;
            }
        });

        return task.Wait(DirCheckTimeoutMs) && task.Result;
    }

    public string? ResolveShortcutTarget(string lnkPath)
    {
        return ShortcutResolver.ResolveLnkTarget(lnkPath);
    }

    public string? ResolveInternetShortcutUrl(string urlFilePath)
    {
        try
        {
            if (!File.Exists(urlFilePath))
                return null;
            var content = File.ReadAllText(urlFilePath);
            return UrlNormalizer.TryExtractUrlFromInternetShortcutContent(content);
        }
        catch
        {
            return null;
        }
    }
}
