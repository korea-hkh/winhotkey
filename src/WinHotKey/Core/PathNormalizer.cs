using WinHotKey.Core.Localization;

namespace WinHotKey.Core;

public static class PathNormalizer
{
    public static string Expand(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return string.Empty;
        return Environment.ExpandEnvironmentVariables(rawPath.Trim());
    }

    public static string Normalize(string rawPath)
    {
        var expanded = Expand(rawPath);
        if (string.IsNullOrEmpty(expanded))
            return string.Empty;

        string full;
        try
        {
            full = Path.GetFullPath(expanded);
        }
        catch
        {
            full = expanded;
        }

        var root = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(root) && string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            return full;

        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static bool AreEqual(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        return string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase);
    }

    public static string EnsureTrailingSeparator(string path)
    {
        if (string.IsNullOrEmpty(path))
            return path;

        return path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith(Path.AltDirectorySeparatorChar)
            ? path
            : path + Path.DirectorySeparatorChar;
    }

    public static string GetDefaultDisplayName(string rawPath)
    {
        var normalized = Normalize(rawPath);
        if (string.IsNullOrEmpty(normalized))
            return Strings.Get("Folder.DefaultName");

        var root = Path.GetPathRoot(normalized);
        if (!string.IsNullOrEmpty(root) && string.Equals(normalized, root, StringComparison.OrdinalIgnoreCase))
            return normalized;

        var name = Path.GetFileName(normalized);
        return string.IsNullOrWhiteSpace(name) ? normalized : name;
    }

    public static bool IsLikelyCloudSyncPath(
        string path,
        Func<string, string?>? getEnvVar = null,
        Func<string, string?>? getVolumeLabel = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var normalized = Normalize(path);
        var envLookup = getEnvVar ?? Environment.GetEnvironmentVariable;

        string[] oneDriveVars = ["OneDrive", "OneDriveConsumer", "OneDriveCommercial"];
        foreach (var envName in oneDriveVars)
        {
            var envVal = envLookup(envName);
            if (!string.IsNullOrWhiteSpace(envVal))
            {
                var normEnv = Normalize(envVal);
                if (normalized.Equals(normEnv, StringComparison.OrdinalIgnoreCase) ||
                    normalized.StartsWith(normEnv + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        string[] driveMarkers = ["\\내 드라이브", "\\My Drive", "\\공유 드라이브", "\\Shared drives"];
        foreach (var marker in driveMarkers)
        {
            if (normalized.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        var root = Path.GetPathRoot(normalized);
        if (!string.IsNullOrEmpty(root))
        {
            try
            {
                var label = getVolumeLabel is not null
                    ? getVolumeLabel(root)
                    : new DriveInfo(root).VolumeLabel;

                if (!string.IsNullOrWhiteSpace(label) &&
                    label.Contains("Google Drive", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch
            {
                // Ignore inaccessible drive metadata
            }
        }

        return false;
    }
}
