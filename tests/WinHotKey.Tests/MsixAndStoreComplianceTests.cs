using System.Reflection;
using WinHotKey.Core;
using WinHotKey.Core.Localization;
using WinHotKey.Services;
using WinHotKey.ViewModels;
using Xunit;

namespace WinHotKey.Tests;

public sealed class MsixAndStoreComplianceTests
{
    [Theory]
    [InlineData(MsixStartupState.Enabled, true, StartupNoticeKind.None, false, false)]
    [InlineData(MsixStartupState.EnabledByPolicy, true, StartupNoticeKind.EnabledByPolicy, false, true)]
    [InlineData(MsixStartupState.Disabled, false, StartupNoticeKind.None, false, false)]
    [InlineData(MsixStartupState.DisabledByUser, false, StartupNoticeKind.DisabledByUserInSettings, true, false)]
    [InlineData(MsixStartupState.DisabledByPolicy, false, StartupNoticeKind.DisabledByPolicy, false, true)]
    public void StartupTaskMapper_MapsAllFiveStatesAccurately(
        MsixStartupState state,
        bool expectedChecked,
        StartupNoticeKind expectedNotice,
        bool expectedOpenSettingsBtn,
        bool expectedPolicyLocked)
    {
        var ui = StartupTaskMapper.Map(state);

        Assert.Equal(expectedChecked, ui.IsCheckedInUi);
        Assert.Equal(expectedNotice, ui.NoticeKind);
        Assert.Equal(expectedOpenSettingsBtn, ui.ShowOpenSettingsButton);
        Assert.Equal(expectedPolicyLocked, ui.IsPolicyLocked);
    }

    [Theory]
    [InlineData(true, MsixStartupState.Enabled, false)]
    [InlineData(true, MsixStartupState.EnabledByPolicy, false)]
    [InlineData(true, MsixStartupState.DisabledByUser, true)]
    [InlineData(true, MsixStartupState.DisabledByPolicy, true)]
    [InlineData(false, MsixStartupState.Disabled, false)]
    [InlineData(false, MsixStartupState.DisabledByUser, false)]
    [InlineData(false, MsixStartupState.EnabledByPolicy, true)]
    public void StartupTaskMapper_DetectsBlockedTransitions(
        bool requestedEnable,
        MsixStartupState resultingState,
        bool expectedBlocked)
    {
        Assert.Equal(expectedBlocked, StartupTaskMapper.WasBlockedByUserOrPolicy(requestedEnable, resultingState));
    }

    [Fact]
    public void ConfigService_StoreMode_IgnoresPortableFlagAndDisablesCloudSyncNotice()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"whk-store-cfg-{Guid.NewGuid():N}");
        var fakeBaseDir = Path.Combine(tempRoot, "My Drive", "FakeAppDir");
        var fakeStandardDir = Path.Combine(tempRoot, "AppDataRoaming", "WinHotKey");
        Directory.CreateDirectory(fakeBaseDir);
        File.WriteAllText(Path.Combine(fakeBaseDir, "portable.flag"), string.Empty);

        try
        {
            using var storeCfg = new ConfigService(
                overrideBaseDir: fakeBaseDir,
                overrideStandardDir: fakeStandardDir,
                overrideIsPackaged: true);

            var loadInfo = storeCfg.InitializeAndLoad();

            Assert.Equal(StorageMode.Store, loadInfo.Mode);
            Assert.Equal(Path.Combine(fakeStandardDir, "config.json"), loadInfo.ConfigPath);
            Assert.False(loadInfo.IsReadOnly);
            Assert.False(loadInfo.IsInCloudSyncFolder);

            // Non-packaged regression check: same folder with portable.flag still resolves to Portable
            using var portableCfg = new ConfigService(
                overrideBaseDir: fakeBaseDir,
                overrideStandardDir: fakeStandardDir,
                overrideIsPackaged: false);

            var portableInfo = portableCfg.InitializeAndLoad();
            Assert.Equal(StorageMode.Portable, portableInfo.Mode);
            Assert.Equal(Path.Combine(fakeBaseDir, "config.json"), portableInfo.ConfigPath);
            Assert.True(portableInfo.IsInCloudSyncFolder);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void LoggingService_StoreMode_IgnoresPortableLogsFlag()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"whk-store-log-{Guid.NewGuid():N}");
        var fakeBaseDir = Path.Combine(tempRoot, "AppDir");
        Directory.CreateDirectory(fakeBaseDir);
        File.WriteAllText(Path.Combine(fakeBaseDir, "portable-logs.flag"), string.Empty);

        try
        {
            var expectedLocalLogsDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WinHotKey",
                "logs");

            using (var storeLogger = new LoggingService(overrideBaseDir: fakeBaseDir, overrideIsPackaged: true))
            {
                Assert.Equal(expectedLocalLogsDir, storeLogger.LogDirectory);
                Assert.False(Directory.Exists(Path.Combine(fakeBaseDir, "logs")));
            }

            // Non-packaged regression check: respects portable-logs.flag
            using (var portableLogger = new LoggingService(overrideBaseDir: fakeBaseDir, overrideIsPackaged: false))
            {
                Assert.Equal(Path.Combine(fakeBaseDir, "logs"), portableLogger.LogDirectory);
            }
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void StoreCompliance_ContainsZeroSponsorStringsOrCommands()
    {
        foreach (var (key, value) in Strings.KoreanTable)
        {
            Assert.DoesNotContain("Sponsor", key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ko-fi.com", value, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var (key, value) in Strings.EnglishTable)
        {
            Assert.DoesNotContain("Sponsor", key, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ko-fi.com", value, StringComparison.OrdinalIgnoreCase);
        }

        var vmType = typeof(MainViewModel);
        Assert.Null(vmType.GetField("SponsorUrl", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance));
        Assert.Null(vmType.GetProperty("OpenSponsorPageCommand", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance));
        Assert.NotNull(vmType.GetProperty("OpenStartupSettingsCommand", BindingFlags.Public | BindingFlags.Instance));
    }

    [Fact]
    public void AppVersionInfo_ReflectsV134()
    {
        Assert.Equal("1.3.4", AppVersionInfo.Current);
    }

    [Fact]
    public void StoreStrings_ContainConciseNoticeTextsInBothLanguages()
    {
        var keys = new[]
        {
            "Storage.Store",
            "Startup.DisabledByUserInSettings",
            "Startup.DisabledByPolicy",
            "Startup.EnabledByPolicy",
            "Dialog.StartupSettings.Title",
            "Dialog.StartupSettings.Message",
            "Feedback.StartupDisabledByUser",
            "Feedback.StartupDisabledByPolicy",
            "Feedback.OpenStartupSettingsFailed",
        };

        foreach (var key in keys)
        {
            var ko = Strings.Get(key, AppLanguage.Korean);
            var en = Strings.Get(key, AppLanguage.English);
            Assert.NotEqual(key, ko);
            Assert.NotEqual(key, en);
            Assert.False(string.IsNullOrWhiteSpace(ko));
            Assert.False(string.IsNullOrWhiteSpace(en));
        }

        // Sidebar notice texts must remain concise (<= 3 lines at MinHeight=420)
        Assert.True(Strings.Get("Startup.DisabledByUserInSettings", AppLanguage.Korean).Length <= 45);
        Assert.True(Strings.Get("Startup.DisabledByUserInSettings", AppLanguage.English).Length <= 55);
    }

    [Fact]
    public void StartupTaskMapper_ExposesOfficialStartupAppsSettingsUri()
    {
        Assert.Equal("ms-settings:startupapps", StartupTaskMapper.StartupSettingsUri);
    }
}
