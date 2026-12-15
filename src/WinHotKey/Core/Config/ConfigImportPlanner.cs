using WinHotKey.Core.Localization;

namespace WinHotKey.Core.Config;

public enum ConfigImportMode
{
    Merge,
    Replace,
}

public sealed record ConfigImportPlan(
    bool Success,
    string? ErrorMessage,
    AppConfig? ResultingConfig,
    int AddedCount = 0,
    int SkippedDuplicateCount = 0,
    int ClearedHotkeyCount = 0,
    int RejectedUnsafeCount = 0);

public static class ConfigImportPlanner
{
    public static ConfigImportPlan PlanImport(
        AppConfig currentConfig,
        string importedJson,
        ConfigImportMode mode,
        IEnumerable<IConfigMigration>? migrations = null)
    {
        ConfigDeserializeResult parsed;
        try
        {
            parsed = ConfigSerializer.Deserialize(importedJson, migrations);
        }
        catch (Exception ex)
        {
            return new ConfigImportPlan(false, Strings.Format("Config.ImportInvalidFormat", ex.Message), null);
        }

        if (parsed.IsNewerUnsupportedSchema)
        {
            var msg = !string.IsNullOrWhiteSpace(parsed.DetectedMinAppVersion)
                ? Strings.Format("Config.ImportNewerSchemaWithVersion", parsed.DetectedMinAppVersion)
                : Strings.Get("Config.ImportNewerSchemaGeneric");
            return new ConfigImportPlan(false, msg, null);
        }

        var imported = parsed.Config;
        var result = new AppConfig
        {
            SchemaVersion = AppConfig.CurrentSchemaVersion,
            MinAppVersion = AppConfig.CurrentMinAppVersion,
            Settings = new AppSettings
            {
                // 자동 실행 레지스트리 상태·최초 힌트·현재 PC 창 위치는 현재 기기 상태 유지
                StartAtLogin = currentConfig.Settings.StartAtLogin,
                HasShownTrayHint = currentConfig.Settings.HasShownTrayHint,
                WindowBounds = currentConfig.Settings.WindowBounds,
                DefaultLaunchMode = mode == ConfigImportMode.Replace
                    ? imported.Settings.DefaultLaunchMode
                    : currentConfig.Settings.DefaultLaunchMode,
                ShowVisualFeedback = mode == ConfigImportMode.Replace
                    ? imported.Settings.ShowVisualFeedback
                    : currentConfig.Settings.ShowVisualFeedback,
                Language = mode == ConfigImportMode.Replace
                    ? Strings.NormalizeLanguageCode(imported.Settings.Language)
                    : Strings.NormalizeLanguageCode(currentConfig.Settings.Language),
            },
            Items = [],
        };

        var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var usedHotkeys = new HashSet<KeyCombination>();

        if (mode == ConfigImportMode.Merge)
        {
            foreach (var existing in currentConfig.Items)
            {
                result.Items.Add(existing);
                var targetKey = GetCanonicalTargetKey(existing);
                if (!string.IsNullOrEmpty(targetKey))
                    seenTargets.Add(targetKey);
                var existingCombo = existing.ToKeyCombination();
                if (existingCombo is not null)
                    usedHotkeys.Add(existingCombo);
            }
        }

        var added = 0;
        var skippedDup = 0;
        var clearedHotkey = 0;
        var rejectedUnsafe = 0;

        foreach (var rawItem in imported.Items)
        {
            if (string.IsNullOrWhiteSpace(rawItem.TargetPath))
            {
                rejectedUnsafe++;
                continue;
            }

            // 보안 검증: URL 항목은 반드시 http:// 또는 https://만 허용, click 항목은 유효한 스펙만 허용
            var cleanTarget = rawItem.TargetPath.Trim();
            if (rawItem.IsUrlType)
            {
                if (!UrlNormalizer.TryNormalize(cleanTarget, out var safeUrl, out _))
                {
                    rejectedUnsafe++;
                    continue;
                }
                cleanTarget = safeUrl;
            }
            else if (rawItem.IsClickType)
            {
                if (!ClickTargetSpec.TryParse(cleanTarget, out var parsedClick, out _))
                {
                    rejectedUnsafe++;
                    continue;
                }
                cleanTarget = parsedClick.ToTargetString();
            }

            var clone = new HotkeyItemModel
            {
                Id = Guid.NewGuid(),
                Name = string.IsNullOrWhiteSpace(rawItem.Name)
                    ? (rawItem.IsUrlType
                        ? UrlNormalizer.GetDefaultDisplayName(cleanTarget)
                        : rawItem.IsClickType && ClickTargetSpec.TryParse(cleanTarget, out var defaultClick, out _)
                            ? defaultClick.GetDefaultDisplayName()
                            : PathNormalizer.GetDefaultDisplayName(cleanTarget))
                    : rawItem.Name.Trim(),
                Type = rawItem.Type,
                TargetPath = cleanTarget,
                LaunchMode = rawItem.LaunchMode,
                Enabled = rawItem.Enabled,
                Extra = rawItem.Extra is null ? null : new Dictionary<string, System.Text.Json.JsonElement>(rawItem.Extra),
            };

            var targetKey = GetCanonicalTargetKey(clone);
            if (!string.IsNullOrEmpty(targetKey) && !seenTargets.Add(targetKey))
            {
                skippedDup++;
                continue;
            }

            // 단축키 안전 검증: 차단 키(Ctrl+C, Shift+A 등) 또는 중복 키는 안전하게 해제하여 가져옴
            var combo = rawItem.ToKeyCombination();
            if (combo is not null)
            {
                var validation = HotkeyValidator.Validate(combo, [], clone.Id);
                if (validation.Outcome == ValidationOutcome.Blocked || !usedHotkeys.Add(combo))
                {
                    clone.SetKeyCombination(null);
                    clearedHotkey++;
                }
                else
                {
                    clone.SetKeyCombination(combo);
                }
            }

            result.Items.Add(clone);
            added++;
        }

        return new ConfigImportPlan(
            Success: true,
            ErrorMessage: null,
            ResultingConfig: result,
            AddedCount: added,
            SkippedDuplicateCount: skippedDup,
            ClearedHotkeyCount: clearedHotkey,
            RejectedUnsafeCount: rejectedUnsafe);
    }

    private static string GetCanonicalTargetKey(HotkeyItemModel item)
    {
        if (item.IsUrlType)
            return "url:" + UrlNormalizer.NormalizeForComparison(item.TargetPath);
        if (item.IsClickType && ClickTargetSpec.TryParse(item.TargetPath, out var clickSpec, out _))
            return "click:" + clickSpec.ToTargetString();
        if (item.IsAppsFolderTarget)
            return "aumid:" + item.TargetPath.Trim();
        return "path:" + PathNormalizer.Normalize(item.TargetPath);
    }
}
