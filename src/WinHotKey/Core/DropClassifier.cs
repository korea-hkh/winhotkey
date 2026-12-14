using WinHotKey.Core.Config;

namespace WinHotKey.Core;

public interface IDropPathInspector
{
    bool IsDirectory(string path);
    string? ResolveShortcutTarget(string lnkPath);
}

public sealed record DropClassificationResult(
    IReadOnlyList<string> FoldersToAdd,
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
            var norm = PathNormalizer.Normalize(item.TargetPath);
            if (!string.IsNullOrEmpty(norm))
                existingByNorm.TryAdd(norm, item.Id);
        }

        var addedNorms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var foldersToAdd = new List<string>();
        var duplicateIds = new List<Guid>();
        var duplicateSet = new HashSet<Guid>();
        var unsupportedCount = 0;

        foreach (var raw in droppedPaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            string? resolvedFolder = null;

            if (inspector.IsDirectory(raw))
            {
                resolvedFolder = raw;
            }
            else if (raw.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                var target = inspector.ResolveShortcutTarget(raw);
                if (!string.IsNullOrWhiteSpace(target) && inspector.IsDirectory(target))
                    resolvedFolder = target;
            }

            if (resolvedFolder is null)
            {
                unsupportedCount++;
                continue;
            }

            var norm = PathNormalizer.Normalize(resolvedFolder);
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
                foldersToAdd.Add(norm);
            }
        }

        return new DropClassificationResult(foldersToAdd, duplicateIds, unsupportedCount);
    }
}
