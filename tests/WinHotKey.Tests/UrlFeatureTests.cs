using WinHotKey.Core;
using WinHotKey.Core.Config;
using WinHotKey.Services;
using Xunit;

namespace WinHotKey.Tests;

public sealed class UrlFeatureTests
{
    [Theory]
    [InlineData("https://naver.com", "https://naver.com/")]
    [InlineData("http://example.org/docs?q=1", "http://example.org/docs?q=1")]
    [InlineData("github.com/sample/repo", "https://github.com/sample/repo")]
    [InlineData("localhost:3000", "http://localhost:3000/")]
    [InlineData("127.0.0.1:8080/api", "http://127.0.0.1:8080/api")]
    public void UrlNormalizer_AcceptsAndNormalizesValidHttpAndHttpsUrls(string raw, string expected)
    {
        var ok = UrlNormalizer.TryNormalize(raw, out var normalized, out var error);
        Assert.True(ok, error);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a url")]
    [InlineData("onlyword")]
    [InlineData("https://")]
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("cmd://calc")]
    [InlineData("ms-msdt:/id")]
    [InlineData("mailto:sample@example.com")]
    [InlineData("ftp://example.com/file.zip")]
    public void UrlNormalizer_BlocksUnsafeSchemesAndMalformedInputs(string raw)
    {
        var ok = UrlNormalizer.TryNormalize(raw, out _, out var error);
        Assert.False(ok);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void UrlNormalizer_ComparesAndFormatsDisplayNames()
    {
        Assert.True(UrlNormalizer.AreEqual("https://NAVER.COM/", "https://naver.com"));
        Assert.True(UrlNormalizer.AreEqual("https://example.com:443/", "https://example.com"));
        Assert.False(UrlNormalizer.AreEqual("https://example.com/a", "https://example.com/b"));

        Assert.Equal("naver.com", UrlNormalizer.GetDefaultDisplayName("https://www.naver.com"));
        Assert.Equal("localhost:3000/app", UrlNormalizer.GetDefaultDisplayName("localhost:3000/app"));
        Assert.Equal("github.com/sample/winhotkey", UrlNormalizer.GetDefaultDisplayName("https://github.com/sample/winhotkey?tab=readme"));
    }

    [Fact]
    public void UrlNormalizer_ExtractsSafeUrlFromInternetShortcutAndRejectsUnsafeSchemes()
    {
        const string validIni = """
        [InternetShortcut]
        URL=https://example.com/dashboard
        """;
        Assert.Equal("https://example.com/dashboard", UrlNormalizer.TryExtractUrlFromInternetShortcutContent(validIni));

        const string unsafeIni = """
        [InternetShortcut]
        URL=file:///C:/Windows/notepad.exe
        """;
        Assert.Null(UrlNormalizer.TryExtractUrlFromInternetShortcutContent(unsafeIni));
    }

    [Fact]
    public void UrlLaunchStrategy_RejectsNonHttpSchemesWithoutExecuting()
    {
        var strategy = new UrlLaunchStrategy();

        var jsResult = strategy.Launch("javascript:alert(1)");
        Assert.False(jsResult.Success);
        Assert.Equal(LaunchActionKind.Failed, jsResult.ActionKind);

        var fileResult = strategy.Launch("file:///C:/Windows/notepad.exe");
        Assert.False(fileResult.Success);
        Assert.Equal(LaunchActionKind.Failed, fileResult.ActionKind);
    }

    [Fact]
    public void DropClassifier_HandlesInternetShortcutFilesAndDuplicateUrls()
    {
        var existingId = Guid.NewGuid();
        var existing = new List<HotkeyItemModel>
        {
            new() { Id = existingId, Name = "Example", Type = HotkeyItemModel.TypeUrl, TargetPath = "https://example.com/" },
        };

        var inspector = new FakeUrlDropInspector(new()
        {
            [@"C:\Links\docs.url"] = "https://docs.example.org/guide",
            [@"C:\Links\dup.url"] = "https://EXAMPLE.COM",
            [@"C:\Links\evil.url"] = "file:///C:/Windows/cmd.exe",
        });

        var result = DropClassifier.Classify(
            [@"C:\Links\docs.url", @"C:\Links\dup.url", @"C:\Links\evil.url"],
            existing,
            inspector);

        Assert.Single(result.UrlsToAdd);
        Assert.Equal("https://docs.example.org/guide", result.UrlsToAdd[0]);
        Assert.Single(result.DuplicateItemIds);
        Assert.Equal(existingId, result.DuplicateItemIds[0]);
        Assert.Equal(1, result.UnsupportedCount);
    }

    private sealed class FakeUrlDropInspector(Dictionary<string, string?> urlFiles) : IDropPathInspector
    {
        public bool IsDirectory(string path) => false;
        public bool IsFile(string path) => urlFiles.ContainsKey(path);
        public string? ResolveShortcutTarget(string lnkPath) => null;
        public string? ResolveInternetShortcutUrl(string urlFilePath) =>
            urlFiles.TryGetValue(urlFilePath, out var u) ? u : null;
    }
}
