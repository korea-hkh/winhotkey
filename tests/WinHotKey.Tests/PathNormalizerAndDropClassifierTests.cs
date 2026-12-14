using WinHotKey.Core;
using WinHotKey.Core.Config;
using Xunit;

namespace WinHotKey.Tests;

public sealed class PathNormalizerAndDropClassifierTests
{
    [Fact]
    public void PathNormalizer_NormalizesCaseTrailingSlashDriveRootAndEnvVars()
    {
        Assert.True(PathNormalizer.AreEqual(@"C:\Users\Test\Folder\", @"c:\users\test\folder"));
        Assert.Equal(@"C:\", PathNormalizer.Normalize(@"C:\"));
        Assert.Equal(@"C:\Users\Test\", PathNormalizer.EnsureTrailingSeparator(@"C:\Users\Test"));
        Assert.Equal(@"C:\Users\Test\", PathNormalizer.EnsureTrailingSeparator(@"C:\Users\Test\"));

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.True(PathNormalizer.AreEqual(@"%USERPROFILE%\Downloads", Path.Combine(userProfile, "Downloads")));
    }

    [Fact]
    public void PathNormalizer_DetectsCloudSyncPaths()
    {
        Assert.True(PathNormalizer.IsLikelyCloudSyncPath(@"C:\Users\user\내 드라이브\04.project\hotkey"));
        Assert.True(PathNormalizer.IsLikelyCloudSyncPath(@"G:\My Drive\Docs"));
        Assert.True(PathNormalizer.IsLikelyCloudSyncPath(
            @"C:\Users\user\OneDrive\Tools",
            getEnvVar: k => k == "OneDrive" ? @"C:\Users\user\OneDrive" : null));
        Assert.True(PathNormalizer.IsLikelyCloudSyncPath(
            @"G:\Projects",
            getVolumeLabel: _ => "Google Drive"));
        Assert.False(PathNormalizer.IsLikelyCloudSyncPath(
            @"C:\Tools\WinHotKey",
            getEnvVar: _ => null,
            getVolumeLabel: _ => "OS"));
    }

    [Fact]
    public void DropClassifier_ClassifiesFoldersLnkFilesAndDuplicates()
    {
        var existingId = Guid.NewGuid();
        var existing = new List<HotkeyItemModel>
        {
            new() { Id = existingId, Name = "Existing", TargetPath = @"C:\Work\Alpha\" },
        };

        var inspector = new FakeDropInspector(
            dirs: [@"C:\Work\Alpha", @"C:\Work\Beta", @"C:\Work\Gamma"],
            links: new()
            {
                [@"C:\Links\beta.lnk"] = @"C:\Work\Beta",
                [@"C:\Links\alpha-dup.lnk"] = @"C:\Work\Alpha",
                [@"C:\Links\file.lnk"] = @"C:\Work\readme.txt",
                [@"C:\Links\broken.lnk"] = null,
            });

        var result = DropClassifier.Classify(
            [
                @"C:\Work\Beta\",
                @"C:\Links\beta.lnk",      // 배치 내 중복 -> 1번만 추가
                @"C:\Work\Gamma",
                @"C:\Links\alpha-dup.lnk", // 기존 항목과 중복
                @"C:\Work\notes.txt",      // 일반 파일
                @"C:\Links\file.lnk",      // 파일 가리키는 lnk
                @"C:\Links\broken.lnk",    // 깨진 lnk
            ],
            existing,
            inspector);

        Assert.Equal(2, result.FoldersToAdd.Count);
        Assert.Contains(@"C:\Work\Beta", result.FoldersToAdd);
        Assert.Contains(@"C:\Work\Gamma", result.FoldersToAdd);
        Assert.Single(result.DuplicateItemIds);
        Assert.Equal(existingId, result.DuplicateItemIds[0]);
        Assert.Equal(3, result.UnsupportedCount);
    }

    private sealed class FakeDropInspector(
        IEnumerable<string> dirs,
        Dictionary<string, string?> links) : IDropPathInspector
    {
        private readonly HashSet<string> _dirs = new(dirs.Select(PathNormalizer.Normalize), StringComparer.OrdinalIgnoreCase);

        public bool IsDirectory(string path) => _dirs.Contains(PathNormalizer.Normalize(path));
        public string? ResolveShortcutTarget(string lnkPath) => links.TryGetValue(lnkPath, out var t) ? t : null;
    }
}
