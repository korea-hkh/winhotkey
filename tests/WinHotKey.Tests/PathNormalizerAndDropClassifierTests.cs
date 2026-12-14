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
        Assert.True(PathNormalizer.IsLikelyCloudSyncPath(@"C:\Users\sample\내 드라이브\projects\hotkey"));
        Assert.True(PathNormalizer.IsLikelyCloudSyncPath(@"G:\My Drive\Docs"));
        Assert.True(PathNormalizer.IsLikelyCloudSyncPath(
            @"C:\Users\sample\OneDrive\Tools",
            getEnvVar: k => k == "OneDrive" ? @"C:\Users\sample\OneDrive" : null));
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
            files: [@"C:\Tools\SampleApp.exe", @"C:\Work\notes.txt", @"C:\Work\readme.txt"],
            links: new()
            {
                [@"C:\Links\beta.lnk"] = @"C:\Work\Beta",
                [@"C:\Links\alpha-dup.lnk"] = @"C:\Work\Alpha",
                [@"C:\Links\sample-app.lnk"] = @"C:\Tools\SampleApp.exe",
                [@"C:\Links\file.lnk"] = @"C:\Work\readme.txt",
                [@"C:\Links\broken.lnk"] = null,
            });

        var result = DropClassifier.Classify(
            [
                @"C:\Work\Beta\",
                @"C:\Links\beta.lnk",      // 배치 내 중복 -> 1번만 추가
                @"C:\Work\Gamma",
                @"C:\Tools\SampleApp.exe",  // 독립 실행 파일(.exe) -> AppsToAdd
                @"C:\Links\sample-app.lnk", // .exe 가리키는 바로가기 -> AppsToAdd (.lnk 경로 유지)
                @"C:\Links\alpha-dup.lnk", // 기존 항목과 중복
                @"C:\Work\notes.txt",      // 일반 파일 -> 무시
                @"C:\Links\file.lnk",      // 일반 파일 가리키는 lnk -> 무시
                @"C:\Links\broken.lnk",    // 깨진 lnk -> 무시
            ],
            existing,
            inspector);

        Assert.Equal(2, result.FoldersToAdd.Count);
        Assert.Contains(@"C:\Work\Beta", result.FoldersToAdd);
        Assert.Contains(@"C:\Work\Gamma", result.FoldersToAdd);
        Assert.Equal(2, result.AppsToAdd.Count);
        Assert.Contains(@"C:\Tools\SampleApp.exe", result.AppsToAdd);
        Assert.Contains(@"C:\Links\sample-app.lnk", result.AppsToAdd);
        Assert.Single(result.DuplicateItemIds);
        Assert.Equal(existingId, result.DuplicateItemIds[0]);
        Assert.Equal(3, result.UnsupportedCount);
    }

    private sealed class FakeDropInspector(
        IEnumerable<string> dirs,
        IEnumerable<string> files,
        Dictionary<string, string?> links) : IDropPathInspector
    {
        private readonly HashSet<string> _dirs = new(dirs.Select(PathNormalizer.Normalize), StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _files = new(files.Select(PathNormalizer.Normalize), StringComparer.OrdinalIgnoreCase);

        public bool IsDirectory(string path) => _dirs.Contains(PathNormalizer.Normalize(path));
        public bool IsFile(string path) => _files.Contains(PathNormalizer.Normalize(path));
        public string? ResolveShortcutTarget(string lnkPath) => links.TryGetValue(lnkPath, out var t) ? t : null;
    }
}
