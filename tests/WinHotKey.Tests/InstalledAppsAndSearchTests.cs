using WinHotKey.Core;
using WinHotKey.Core.Config;
using WinHotKey.Services;
using Xunit;

namespace WinHotKey.Tests;

public sealed class InstalledAppsAndSearchTests
{
    [Theory]
    [InlineData("Google Chrome", "", true)]
    [InlineData("Google Chrome", "chrome", true)]
    [InlineData("Google Chrome", "googlechrome", true)]
    [InlineData("계산기", "계산", true)]
    [InlineData("계산기", "ㄱㅅㄱ", true)]
    [InlineData("카카오톡", "ㅋㅋ", true)]
    [InlineData("메모장", "ㅁㅁㅈ", true)]
    [InlineData("Visual Studio Code", "code", true)]
    [InlineData("계산기", "ㅁㅁ", false)]
    [InlineData("Google Chrome", "firefox", false)]
    public void AppSearchMatcher_SupportsSubstringSpaceInsensitiveAndKoreanChoseong(
        string appName,
        string query,
        bool expected)
    {
        Assert.Equal(expected, AppSearchMatcher.IsMatch(appName, query));
    }

    [Theory]
    [InlineData("AhnLab Safe Transaction 제거", "AHNLAB.SafeTransaction.UNINSTALL", true)]
    [InlineData("Uninstall App", "Some.App", true)]
    [InlineData("제거 프로그램", "Some.App", true)]
    [InlineData("Chrome", "Chrome", false)]
    [InlineData("계산기", "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", false)]
    public void InstalledAppsFilter_FiltersOutUninstallersOnly(
        string name,
        string aumid,
        bool expectedFiltered)
    {
        Assert.Equal(expectedFiltered, InstalledAppsFilter.IsLikelyUninstaller(name, aumid));
    }

    [Fact]
    public void AppLaunchStrategy_RejectsMissingExeAndEmptyAumid()
    {
        var strategy = new AppLaunchStrategy();

        var emptyAumid = strategy.Launch(@"shell:AppsFolder\   ");
        Assert.False(emptyAumid.Success);
        Assert.Equal(PathStatus.Missing, emptyAumid.ObservedStatus);

        var missingExe = strategy.Launch(@"C:\DoesNotExist\fake-app.exe");
        Assert.False(missingExe.Success);
        Assert.Equal(PathStatus.Missing, missingExe.ObservedStatus);
    }

    [Fact]
    public void HotkeyItemModel_IdentifiesAppAndFolderTypesProperly()
    {
        var appItem = new HotkeyItemModel
        {
            Name = "계산기",
            Type = HotkeyItemModel.TypeApp,
            TargetPath = @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",
        };
        Assert.True(appItem.IsAppType);
        Assert.True(appItem.IsSupportedType);
        Assert.True(appItem.IsAppsFolderTarget);
        Assert.Equal("Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", appItem.GetAppUserModelId());

        var urlItem = new HotkeyItemModel { Type = HotkeyItemModel.TypeUrl, TargetPath = "https://example.com" };
        Assert.True(urlItem.IsUrlType);
        Assert.True(urlItem.IsSupportedType);

        var unknownItem = new HotkeyItemModel { Type = "script", TargetPath = "echo hi" };
        Assert.False(unknownItem.IsSupportedType);
    }

    [Fact]
    public async Task InstalledAppsService_EnumeratesRealWindowsAppsWithIcons()
    {
        var service = new InstalledAppsService();
        var apps = await service.GetInstalledAppsAsync();

        Assert.NotEmpty(apps);
        Assert.Contains(apps, a => !string.IsNullOrWhiteSpace(a.Name) && !string.IsNullOrWhiteSpace(a.AppUserModelId));
        Assert.Contains(apps, a => a.Icon is not null);
        Assert.DoesNotContain(apps, a => a.Name.EndsWith("제거", StringComparison.OrdinalIgnoreCase));
    }
}
