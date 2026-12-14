using WinHotKey.Core;
using WinHotKey.Core.Config;
using Xunit;

namespace WinHotKey.Tests;

public sealed class ConfigImportExportTests
{
    [Fact]
    public void PlanImport_Merge_SkipsDuplicatesAndClearsCollidingHotkeys()
    {
        var current = new AppConfig();
        current.Settings.StartAtLogin = true;
        current.Settings.WindowBounds = new WindowBoundsDto(100, 100, 740, 490);
        var existingFolder = new HotkeyItemModel
        {
            Name = "Downloads",
            Type = HotkeyItemModel.TypeFolder,
            TargetPath = @"C:\Users\sample\Downloads",
        };
        existingFolder.SetKeyCombination(new KeyCombination(HotkeyModifier.Control | HotkeyModifier.Alt, '1'));
        current.Items.Add(existingFolder);

        var backup = new AppConfig();
        backup.Settings.StartAtLogin = false;
        var dupFolder = new HotkeyItemModel
        {
            Name = "Downloads Dup",
            Type = HotkeyItemModel.TypeFolder,
            TargetPath = @"c:\users\sample\downloads\",
        };
        dupFolder.SetKeyCombination(new KeyCombination(HotkeyModifier.Control | HotkeyModifier.Alt, '9'));

        var collidingUrl = new HotkeyItemModel
        {
            Name = "Docs",
            Type = HotkeyItemModel.TypeUrl,
            TargetPath = "https://docs.example.org/start",
        };
        // 기존 항목과 동일한 Ctrl+Alt+1 -> 항목은 추가하되 단축키만 해제되어야 함
        collidingUrl.SetKeyCombination(new KeyCombination(HotkeyModifier.Control | HotkeyModifier.Alt, '1'));

        var newApp = new HotkeyItemModel
        {
            Name = "SampleApp",
            Type = HotkeyItemModel.TypeApp,
            TargetPath = @"C:\Tools\SampleApp.exe",
        };
        newApp.SetKeyCombination(new KeyCombination(HotkeyModifier.Control | HotkeyModifier.Alt, '2'));

        backup.Items.AddRange([dupFolder, collidingUrl, newApp]);
        var json = ConfigSerializer.SerializeToString(backup);

        var plan = ConfigImportPlanner.PlanImport(current, json, ConfigImportMode.Merge);

        Assert.True(plan.Success);
        Assert.NotNull(plan.ResultingConfig);
        Assert.Equal(2, plan.AddedCount);
        Assert.Equal(1, plan.SkippedDuplicateCount);
        Assert.Equal(1, plan.ClearedHotkeyCount);
        Assert.Equal(3, plan.ResultingConfig!.Items.Count);
        // 현재 기기의 StartAtLogin 및 창 위치는 유지되어야 함
        Assert.True(plan.ResultingConfig.Settings.StartAtLogin);
        Assert.Equal(100, plan.ResultingConfig.Settings.WindowBounds!.Left);

        var importedUrl = Assert.Single(plan.ResultingConfig.Items, i => i.IsUrlType);
        Assert.Null(importedUrl.Hotkey);
        var importedApp = Assert.Single(plan.ResultingConfig.Items, i => i.IsAppType);
        Assert.NotNull(importedApp.Hotkey);
    }

    [Fact]
    public void PlanImport_Replace_UpdatesUiSettingsAndSanitizesUnsafePayloads()
    {
        var current = new AppConfig();
        current.Settings.StartAtLogin = true;
        current.Settings.DefaultLaunchMode = "focusExisting";
        current.Settings.ShowVisualFeedback = false;
        current.Items.Add(new HotkeyItemModel { Name = "Old", Type = HotkeyItemModel.TypeFolder, TargetPath = @"C:\Old" });

        const string craftedJson = """
        {
          "schemaVersion": 1,
          "settings": {
            "startAtLogin": false,
            "defaultLaunchMode": "newWindow",
            "showVisualFeedback": true
          },
          "items": [
            {
              "name": "Malicious JS",
              "type": "url",
              "targetPath": "javascript:alert(1)",
              "enabled": true
            },
            {
              "name": "Malicious File",
              "type": "url",
              "targetPath": "file:///C:/Windows/cmd.exe",
              "enabled": true
            },
            {
              "name": "Safe Folder With Blocked Ctrl+C",
              "type": "folder",
              "targetPath": "C:\\Work\\Safe",
              "hotkey": { "modifiers": ["Control"], "virtualKey": 67 },
              "enabled": true
            }
          ]
        }
        """;

        var plan = ConfigImportPlanner.PlanImport(current, craftedJson, ConfigImportMode.Replace);

        Assert.True(plan.Success);
        Assert.Equal(1, plan.AddedCount);
        Assert.Equal(2, plan.RejectedUnsafeCount);
        Assert.Equal(1, plan.ClearedHotkeyCount);
        Assert.Single(plan.ResultingConfig!.Items);
        Assert.Null(plan.ResultingConfig.Items[0].Hotkey);
        Assert.Equal("newWindow", plan.ResultingConfig.Settings.DefaultLaunchMode);
        Assert.True(plan.ResultingConfig.Settings.ShowVisualFeedback);
        // 기기 종속 설정(StartAtLogin)은 덮어쓰지 않음
        Assert.True(plan.ResultingConfig.Settings.StartAtLogin);
    }

    [Fact]
    public void PlanImport_RejectsMalformedJsonAndNewerSchemaVersion()
    {
        var current = new AppConfig();

        var broken = ConfigImportPlanner.PlanImport(current, "{ NOT JSON", ConfigImportMode.Replace);
        Assert.False(broken.Success);
        Assert.Null(broken.ResultingConfig);

        var newer = ConfigImportPlanner.PlanImport(current, """{"schemaVersion":99,"settings":{},"items":[]}""", ConfigImportMode.Replace);
        Assert.False(newer.Success);
        Assert.Null(newer.ResultingConfig);
    }
}
