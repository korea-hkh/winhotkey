using WinHotKey.Core.Config;

namespace WinHotKey.Core;

public interface IDropPathInspector
{
    bool IsDirectory(string path);
    bool IsFile(string path);
    string? ResolveShortcutTarget(string lnkPath);
}

public sealed record DropClassificationResult(
    IReadOnlyList<string> FoldersToAdd,
    IReadOnlyList<string> AppsToAdd,
    IReadOnlyList<Guid> DuplicateItemIds,
    int UnsupportedCount);

public static class DropClassifier
{
    public static DropClassificationResult Classify(
        IEnumerable<string> droppedPaths,
        IEnumerable<HotkeyItemModel> existingItems,
        IDropPathInspector inspector)
    {
        var existingByNorm = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in existingItems)
        {
            var norm = item.IsAppsFolderTarget
                ? item.TargetPath.Trim()
                : PathNormalizer.Normalize(item.TargetPath);
            if (!string.IsNullOrEmpty(norm))
                existingByNorm.TryAdd(norm, item.Id);
        }

        var addedNorms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var foldersToAdd = new List<string>();
        var appsToAdd = new List<string>();
        var duplicateIds = new List<Guid>();
        var duplicateSet = new HashSet<Guid>();
        var unsupportedCount = 0;

        foreach (var raw in droppedPaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            string? resolvedFolder = null;
            string? resolvedApp = null;

            if (inspector.IsDirectory(raw))
            {
                resolvedFolder = raw;
            }
            else if (raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && inspector.IsFile(raw))
            {
                resolvedApp = raw;
            }
            else if (raw.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                var target = inspector.ResolveShortcutTarget(raw);
                if (!string.IsNullOrWhiteSpace(target))
                {
                    if (inspector.IsDirectory(target))
                        resolvedFolder = target;
                    else if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && inspector.IsFile(target))
                        resolvedApp = raw; // 바로가기 인자/작업디렉터리 보존을 위해 .lnk 경로 유지
                }
            }

            var resolved = resolvedFolder ?? resolvedApp;
            if (resolved is null)
            {
                unsupportedCount++;
                continue;
            }

            var norm = PathNormalizer.Normalize(resolved);
            if (string.IsNullOrEmpty(norm))
            {
                unsupportedCount++;
                continue;
            }

            if (existingByNorm.TryGetValue(norm, out var existingId))
            {
                if (duplicateSet.Add(existingId))
                    duplicateIds.Add(existingId);
                continue;
            }

            if (addedNorms.Add(norm))
            {
                if (resolvedFolder is not null)
                    foldersToAdd.Add(norm);
                else
                    appsToAdd.Add(norm);
            }
        }

        return new DropClassificationResult(foldersToAdd, appsToAdd, duplicateIds, unsupportedCount);
    }
}
