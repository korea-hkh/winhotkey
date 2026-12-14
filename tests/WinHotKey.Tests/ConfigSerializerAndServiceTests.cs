using System.Text.Json;
using System.Text.Json.Nodes;
using WinHotKey.Core;
using WinHotKey.Core.Config;
using WinHotKey.Services;
using Xunit;

namespace WinHotKey.Tests;

public sealed class ConfigSerializerAndServiceTests : IDisposable
{
    private readonly string _tempDir;

    public ConfigSerializerAndServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WinHotKeyTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void ConfigSerializer_PreservesKoreanUnescapedAndUnknownFieldsAndTypes()
    {
        const string inputJson = """
        {
          "schemaVersion": 1,
          "futureRootFlag": true,
          "settings": {
            "startAtLogin": true,
            "defaultLaunchMode": "focusExisting",
            "showVisualFeedback": false,
            "hasShownTrayHint": true,
            "futureSetting": "keep-me"
          },
          "items": [
            {
              "id": "550e8400-e29b-41d4-a716-446655440000",
              "name": "내 드라이브 프로젝트",
              "type": "app",
              "targetPath": "%USERPROFILE%\\내 드라이브\\04.project\\hotkey",
              "launchMode": "focusExisting",
              "hotkey": { "modifiers": ["Control", "Alt"], "virtualKey": 49 },
              "enabled": true,
              "futureItemField": 123
            }
          ]
        }
        """;

        var deserialized = ConfigSerializer.Deserialize(inputJson);
        Assert.False(deserialized.IsNewerUnsupportedSchema);
        Assert.Single(deserialized.Config.Items);
        Assert.False(deserialized.Config.Items[0].IsSupportedFolderType);
        Assert.Equal("app", deserialized.Config.Items[0].Type);
        Assert.Equal("focusExisting", deserialized.Config.Items[0].LaunchMode);

        var reserialized = ConfigSerializer.SerializeToString(deserialized.Config);
        Assert.Contains("내 드라이브 프로젝트", reserialized);
        Assert.Contains("futureRootFlag", reserialized);
        Assert.Contains("futureSetting", reserialized);
        Assert.Contains("futureItemField", reserialized);
        Assert.Contains("\"focusExisting\"", reserialized);
    }

    [Fact]
    public void ConfigSerializer_MarksNewerSchemaAsUnsupportedReadOnly()
    {
        const string futureJson = """
        {
          "schemaVersion": 99,
          "settings": {},
          "items": []
        }
        """;

        var result = ConfigSerializer.Deserialize(futureJson);
        Assert.True(result.IsNewerUnsupportedSchema);
        Assert.Equal(99, result.Config.SchemaVersion);
    }

    [Fact]
    public void ShellExecuteLaunchStrategy_RejectsMissingAndNonDirectoryFilesWithoutExecuting()
    {
        var strategy = new ShellExecuteLaunchStrategy();

        var missing = strategy.Launch(Path.Combine(_tempDir, "does-not-exist"));
        Assert.False(missing.Success);
        Assert.Equal(PathStatus.Missing, missing.ObservedStatus);

        // 삭제된 폴더 자리에 동명의 파일(.bat/.exe)이 있을 때 절대 실행하지 않고 차단
        var fakeFile = Path.Combine(_tempDir, "not-a-folder.bat");
        File.WriteAllText(fakeFile, "@echo should-never-run");
        var fileResult = strategy.Launch(fakeFile);
        Assert.False(fileResult.Success);
        Assert.Equal(PathStatus.Missing, fileResult.ObservedStatus);
    }

    [Fact]
    public void AtomicFileWriter_ReplacesAndRetriesOnSharingViolation()
    {
        var target = Path.Combine(_tempDir, "config.json");
        var writer = new AtomicFileWriter(backoffMs: [30, 60, 100, 150, 200]);

        writer.Write(target, "{\"v\":1}"u8.ToArray());
        Assert.Equal("{\"v\":1}", File.ReadAllText(target));

        // 일시적 파일 잠금 시뮬레이션 (80ms 후 해제)
        var lockStream = new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Task.Run(async () =>
        {
            await Task.Delay(80);
            lockStream.Dispose();
        });

        writer.Write(target, "{\"v\":2}"u8.ToArray());
        Assert.Equal("{\"v\":2}", File.ReadAllText(target));
        Assert.Equal("{\"v\":1}", File.ReadAllText(target + ".bak"));
        Assert.False(File.Exists(target + ".tmp"));
    }

    [Fact]
    public void ConfigService_PortableFlagDetection_AndBackupRecovery_AndCorruptQuarantine()
    {
        var portableDir = Path.Combine(_tempDir, "portable");
        var stdDir = Path.Combine(_tempDir, "standard");
        Directory.CreateDirectory(portableDir);
        File.WriteAllText(Path.Combine(portableDir, "portable.flag"), string.Empty);

        // 1. 본 파일 손상 -> .bak에서 복구
        var validCfg = new AppConfig();
        validCfg.Items.Add(new HotkeyItemModel { Name = "복구됨", TargetPath = @"C:\Temp" });
        File.WriteAllText(Path.Combine(portableDir, "config.json"), "{ BROKEN JSON");
        File.WriteAllBytes(Path.Combine(portableDir, "config.json.bak"), ConfigSerializer.SerializeToUtf8Bytes(validCfg));

        using (var svc1 = new ConfigService(overrideBaseDir: portableDir, overrideStandardDir: stdDir))
        {
            var loaded = svc1.InitializeAndLoad();
            Assert.Equal(StorageMode.Portable, loaded.Mode);
            Assert.Single(loaded.Config.Items);
            Assert.Equal("복구됨", loaded.Config.Items[0].Name);
            Assert.NotNull(loaded.RecoveryNotice);
        }

        // 2. 본 파일과 .bak 둘 다 손상 -> .corrupt 보존 후 초기 설정 기동
        File.WriteAllText(Path.Combine(portableDir, "config.json"), "{ BROKEN 1");
        File.WriteAllText(Path.Combine(portableDir, "config.json.bak"), "{ BROKEN 2");

        using (var svc2 = new ConfigService(overrideBaseDir: portableDir, overrideStandardDir: stdDir))
        {
            var loaded = svc2.InitializeAndLoad();
            Assert.Empty(loaded.Config.Items);
            Assert.NotNull(loaded.RecoveryNotice);
            Assert.NotEmpty(Directory.GetFiles(portableDir, "config.json.corrupt.*"));
        }

        // 3. portable.flag 없음 -> Standard 모드
        var cleanDir = Path.Combine(_tempDir, "clean");
        Directory.CreateDirectory(cleanDir);
        using (var svc3 = new ConfigService(overrideBaseDir: cleanDir, overrideStandardDir: stdDir))
        {
            var loaded = svc3.InitializeAndLoad();
            Assert.Equal(StorageMode.Standard, loaded.Mode);
            Assert.StartsWith(stdDir, loaded.ConfigPath, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }
}
