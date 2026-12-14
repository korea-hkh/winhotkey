using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinHotKey.Core.Config;
using WinHotKey.Native;

namespace WinHotKey.Services;

public sealed record InstalledAppInfo(
    string Name,
    string AppUserModelId,
    ImageSource? Icon)
{
    public string TargetPath => HotkeyItemModel.AppsFolderPrefix + AppUserModelId;
}

public static class InstalledAppsFilter
{
    public static bool IsLikelyUninstaller(string name, string aumid)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(aumid))
            return true;

        var trimmedName = name.Trim();
        if (trimmedName.EndsWith("제거", StringComparison.OrdinalIgnoreCase) ||
            trimmedName.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase) ||
            trimmedName.EndsWith("Uninstall", StringComparison.OrdinalIgnoreCase) ||
            trimmedName.Contains("제거 프로그램", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (aumid.EndsWith(".UNINSTALL", StringComparison.OrdinalIgnoreCase) ||
            aumid.Contains("unins000", StringComparison.OrdinalIgnoreCase) ||
            aumid.Contains("uninstall.exe", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }
}

public sealed class InstalledAppsService
{
    private readonly LoggingService? _logger;
    private readonly object _gate = new();

    private Task<IReadOnlyList<InstalledAppInfo>>? _cachedTask;
    private ConcurrentDictionary<string, InstalledAppInfo> _byAumid = new(StringComparer.OrdinalIgnoreCase);

    public event Action? AppsCacheUpdated;

    public InstalledAppsService(LoggingService? logger = null)
    {
        _logger = logger;
    }

    public Task<IReadOnlyList<InstalledAppInfo>> GetInstalledAppsAsync(bool forceRefresh = false)
    {
        lock (_gate)
        {
            if (forceRefresh || _cachedTask is null)
            {
                _cachedTask = ScanOnStaThreadAsync();
            }
            return _cachedTask;
        }
    }

    public InstalledAppInfo? FindByTargetPath(string? targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
            return null;

        var aumid = targetPath.StartsWith(HotkeyItemModel.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase)
            ? targetPath[HotkeyItemModel.AppsFolderPrefix.Length..]
            : targetPath;

        return _byAumid.TryGetValue(aumid, out var info) ? info : null;
    }

    public static ImageSource? ExtractAssociatedFileIcon(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(filePath);
            if (icon is null)
                return null;

            var source = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
    }

    public bool IsCacheLoaded => !_byAumid.IsEmpty;

    private Task<IReadOnlyList<InstalledAppInfo>> ScanOnStaThreadAsync()
    {
        var tcs = new TaskCompletionSource<IReadOnlyList<InstalledAppInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);

        var thread = new Thread(() =>
        {
            try
            {
                var list = EnumerateAppsFolder();
                var map = new ConcurrentDictionary<string, InstalledAppInfo>(StringComparer.OrdinalIgnoreCase);
                foreach (var app in list)
                    map.TryAdd(app.AppUserModelId, app);

                _byAumid = map;
                _logger?.Info("apps.scanned", $"count={list.Count}");
                tcs.TrySetResult(list);
                AppsCacheUpdated?.Invoke();
            }
            catch (Exception ex)
            {
                _logger?.Warn("apps.scan_failed", $"ex=\"{ex.Message}\"");
                tcs.TrySetResult([]);
            }
        })
        {
            IsBackground = true,
            Name = "WinHotKey-AppsScan",
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    private static List<InstalledAppInfo> EnumerateAppsFolder()
    {
        var results = new List<InstalledAppInfo>();
        var seenAumids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var folderId = NativeMethods.FOLDERID_AppsFolder;
        var iidShellItem = NativeMethods.IID_IShellItem;
        var hr = NativeMethods.SHGetKnownFolderItem(ref folderId, 0, nint.Zero, ref iidShellItem, out var appsFolder);
        if (hr != 0 || appsFolder is null)
            return results;

        try
        {
            var bhidEnum = NativeMethods.BHID_EnumItems;
            var iidEnum = NativeMethods.IID_IEnumShellItems;
            hr = appsFolder.BindToHandler(nint.Zero, ref bhidEnum, ref iidEnum, out var enumItems);
            if (hr != 0 || enumItems is null)
                return results;

            try
            {
                while (enumItems.Next(1, out var item, out var fetched) == 0 && fetched == 1 && item is not null)
                {
                    try
                    {
                        var name = GetDisplayName(item, NativeMethods.SIGDN_NORMALDISPLAY);
                        var aumid = GetDisplayName(item, NativeMethods.SIGDN_PARENTRELATIVEPARSING);

                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(aumid))
                            continue;

                        if (InstalledAppsFilter.IsLikelyUninstaller(name, aumid))
                            continue;

                        if (!seenAumids.Add(aumid))
                            continue;

                        var icon = ExtractIcon(item, 32);
                        results.Add(new InstalledAppInfo(name.Trim(), aumid.Trim(), icon));
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(item);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(enumItems);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(appsFolder);
        }

        results.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return results;
    }

    private static string? GetDisplayName(NativeMethods.IShellItem item, uint sigdn)
    {
        if (item.GetDisplayName(sigdn, out var ptr) != 0 || ptr == nint.Zero)
            return null;

        try
        {
            return Marshal.PtrToStringUni(ptr);
        }
        finally
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }

    private static ImageSource? ExtractIcon(NativeMethods.IShellItem item, int sizePx)
    {
        if (item is not NativeMethods.IShellItemImageFactory factory)
            return null;

        var size = new NativeMethods.SIZE(sizePx, sizePx);
        var hr = factory.GetImage(size, NativeMethods.SIIGBF_ICONONLY | NativeMethods.SIIGBF_BIGGERSIZEOK, out var hBitmap);
        if (hr != 0 || hBitmap == nint.Zero)
            hr = factory.GetImage(size, NativeMethods.SIIGBF_RESIZETOFIT, out hBitmap);

        if (hr != 0 || hBitmap == nint.Zero)
            return null;

        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                nint.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            NativeMethods.DeleteObject(hBitmap);
        }
    }
}
