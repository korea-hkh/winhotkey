using WinHotKey.Core.Config;
using WinHotKey.Core.Localization;
using Xunit;

namespace WinHotKey.Tests;

[Collection("Localization")]
public sealed class LocalizationTests
{
    [Fact]
    public void KoreanAndEnglishTables_HaveExactSameKeysAndNonEmptyValues()
    {
        var koKeys = Strings.KoreanTable.Keys.ToHashSet(StringComparer.Ordinal);
        var enKeys = Strings.EnglishTable.Keys.ToHashSet(StringComparer.Ordinal);

        var missingInEn = koKeys.Except(enKeys).ToList();
        var extraInEn = enKeys.Except(koKeys).ToList();

        Assert.Empty(missingInEn);
        Assert.Empty(extraInEn);

        foreach (var (key, value) in Strings.KoreanTable)
            Assert.False(string.IsNullOrWhiteSpace(value), $"Korean value empty for key '{key}'");

        foreach (var (key, value) in Strings.EnglishTable)
            Assert.False(string.IsNullOrWhiteSpace(value), $"English value empty for key '{key}'");
    }

    [Theory]
    [InlineData("en", AppLanguage.English, "en")]
    [InlineData("EN", AppLanguage.English, "en")]
    [InlineData("en-US", AppLanguage.English, "en")]
    [InlineData("English", AppLanguage.English, "en")]
    [InlineData("ko", AppLanguage.Korean, "ko")]
    [InlineData("ko-KR", AppLanguage.Korean, "ko")]
    [InlineData("", AppLanguage.Korean, "ko")]
    [InlineData(null, AppLanguage.Korean, "ko")]
    [InlineData("unknown", AppLanguage.Korean, "ko")]
    public void ParseAndNormalizeLanguageCode_Works(string? input, AppLanguage expectedLang, string expectedCode)
    {
        Assert.Equal(expectedLang, Strings.ParseLanguageCode(input));
        Assert.Equal(expectedCode, Strings.NormalizeLanguageCode(input));
    }

    [Fact]
    public void Format_WithZeroLiteralArgument_DoesNotThrowFormatException()
    {
        Assert.Equal("0개 활성 중", Strings.FormatFor(AppLanguage.Korean, "Summary.Active", 0));
        Assert.Equal("0 active", Strings.FormatFor(AppLanguage.English, "Summary.Active", 0));

        var formatted = Strings.Format("Summary.Active", 0);
        Assert.Contains("0", formatted);
    }

    [Fact]
    public void Get_ReturnsLocalizedTextForBothLanguages()
    {
        Assert.Equal("설정", Strings.Get("SettingsPopup.Title", AppLanguage.Korean));
        Assert.Equal("Settings", Strings.Get("SettingsPopup.Title", AppLanguage.English));
        Assert.Equal("로그인 시 자동 실행", Strings.Get("Option.StartAtLogin", AppLanguage.Korean));
        Assert.Equal("Start at login", Strings.Get("Option.StartAtLogin", AppLanguage.English));
        Assert.Equal("개발자를 응원해주세요!", Strings.Get("SettingsPopup.Sponsor", AppLanguage.Korean));
        Assert.Equal("Support the developer!", Strings.Get("SettingsPopup.Sponsor", AppLanguage.English));
        Assert.Contains("Ko-fi", Strings.Get("SettingsPopup.Sponsor.Tooltip", AppLanguage.Korean));
        Assert.Contains("Ko-fi", Strings.Get("SettingsPopup.Sponsor.Tooltip", AppLanguage.English));
        Assert.Equal("설정 초기화...", Strings.Get("SettingsPopup.Reset", AppLanguage.Korean));
        Assert.Equal("Reset settings...", Strings.Get("SettingsPopup.Reset", AppLanguage.English));
        Assert.Equal("https://ko-fi.com/hankh855", WinHotKey.ViewModels.MainViewModel.SponsorUrl);
    }

    [Fact]
    public void SetLanguage_RaisesPropertyChangedAndLanguageChanged()
    {
        var original = Strings.Instance.CurrentLanguage;
        var changedProps = new List<string?>();
        AppLanguage? eventLang = null;

        void OnPropChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => changedProps.Add(e.PropertyName);
        void OnLangChanged(AppLanguage lang) => eventLang = lang;

        Strings.Instance.PropertyChanged += OnPropChanged;
        Strings.Instance.LanguageChanged += OnLangChanged;
        try
        {
            Strings.Instance.SetLanguage(AppLanguage.Korean);
            changedProps.Clear();
            eventLang = null;

            Strings.Instance.SetLanguage(AppLanguage.English);

            Assert.Equal(AppLanguage.English, Strings.Instance.CurrentLanguage);
            Assert.True(Strings.Instance.IsEnglish);
            Assert.False(Strings.Instance.IsKorean);
            Assert.Equal("Settings", Strings.Instance["SettingsPopup.Title"]);
            Assert.Equal(AppLanguage.English, eventLang);
            Assert.Contains("Item[]", changedProps);
            Assert.Contains(nameof(Strings.IsEnglish), changedProps);
        }
        finally
        {
            Strings.Instance.PropertyChanged -= OnPropChanged;
            Strings.Instance.LanguageChanged -= OnLangChanged;
            Strings.Instance.SetLanguage(original);
        }
    }

    [Fact]
    public void ConfigSerializer_PersistsLanguageAndDefaultsLegacyToKorean()
    {
        var config = new AppConfig();
        config.Settings.Language = Strings.CodeEnglish;

        var json = ConfigSerializer.SerializeToString(config);
        Assert.Contains("\"language\": \"en\"", json);

        var loaded = ConfigSerializer.Deserialize(json);
        Assert.Equal("en", loaded.Config.Settings.Language);

        // Legacy v1.0 config without "language" field defaults cleanly to "ko"
        const string legacyJson = """
        {
          "schemaVersion": 1,
          "settings": { "startAtLogin": false },
          "items": []
        }
        """;
        var legacyLoaded = ConfigSerializer.Deserialize(legacyJson);
        Assert.Equal("ko", legacyLoaded.Config.Settings.Language);
    }

    [Fact]
    public void ConfigImportPlanner_RespectsLanguagePolicyForMergeAndReplace()
    {
        var current = new AppConfig();
        current.Settings.Language = "ko";

        var backup = new AppConfig();
        backup.Settings.Language = "en";
        var backupJson = ConfigSerializer.SerializeToString(backup);

        var mergePlan = ConfigImportPlanner.PlanImport(current, backupJson, ConfigImportMode.Merge);
        Assert.True(mergePlan.Success);
        Assert.Equal("ko", mergePlan.ResultingConfig!.Settings.Language);

        var replacePlan = ConfigImportPlanner.PlanImport(current, backupJson, ConfigImportMode.Replace);
        Assert.True(replacePlan.Success);
        Assert.Equal("en", replacePlan.ResultingConfig!.Settings.Language);
    }
}
