using WinHotKey.Core;
using WinHotKey.Core.Config;
using WinHotKey.Native;
using WinHotKey.Services;
using Xunit;

namespace WinHotKey.Tests;

public sealed class V11FeaturesTests
{
    [Theory]
    [InlineData("file:///C:/Users/Public/Documents/SampleApp/Output%20Files", @"C:\Users\Public\Documents\SampleApp\Output Files")]
    [InlineData("file:///C:/Users/sample/Desktop/한글폴더/SampleApp/bin", @"C:\Users\sample\Desktop\한글폴더\SampleApp\bin")]
    [InlineData("file:///C:/Users/sample/%EB%82%B4%20%EB%93%9C%EB%9D%BC%EC%9D%B4%EB%B8%8C/hotkey", @"C:\Users\sample\내 드라이브\hotkey")]
    [InlineData("file://fileserver/shared/Team%20Docs", @"\\fileserver\shared\Team Docs")]
    [InlineData("file:///C:/", @"C:\")]
    public void ExplorerPathMatcher_DecodesFileUrlsIncludingKoreanSpacesAndUnc(string url, string expectedPath)
    {
        var parsed = ExplorerPathMatcher.TryParseFileUrlToLocalPath(url);
        Assert.NotNull(parsed);
        Assert.True(PathNormalizer.AreEqual(parsed, expectedPath));
    }

    [Fact]
    public void ExplorerPathMatcher_PrefersActiveTabOverInactiveTab()
    {
        var candidates = new List<ExplorerWindowCandidate>
        {
            new((nint)1001, "file:///C:/Work/Projects", IsActiveTab: false),
            new((nint)2002, "file:///C:/Work/Projects/", IsActiveTab: true),
            new((nint)3003, "file:///C:/Downloads", IsActiveTab: true),
        };

        var matched = ExplorerPathMatcher.FindBestMatchingWindow(@"C:\work\projects", candidates);
        Assert.Equal((nint)2002, matched);

        // 활성 탭이 없으면 비활성 탭 창으로 폴백
        var fallbackOnly = new List<ExplorerWindowCandidate>
        {
            new((nint)1001, "file:///C:/Work/Projects", IsActiveTab: false),
        };
        Assert.Equal((nint)1001, ExplorerPathMatcher.FindBestMatchingWindow(@"C:\Work\Projects", fallbackOnly));

        // 일치 창 없음
        Assert.Null(ExplorerPathMatcher.FindBestMatchingWindow(@"C:\NoMatch", candidates));
    }

    [Fact]
    public void ExplorerInterop_EnumeratesLiveWindows11ExplorerWithoutThrowing()
    {
        IReadOnlyList<ExplorerWindowCandidate>? enumerated = null;
        Exception? error = null;

        var sta = new Thread(() =>
        {
            try
            {
                enumerated = ExplorerInterop.EnumerateOpenExplorerWindows();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        Assert.True(sta.Join(TimeSpan.FromSeconds(5)));

        Assert.Null(error);
        Assert.NotNull(enumerated);
        foreach (var item in enumerated!)
        {
            Assert.NotEqual(nint.Zero, item.TopLevelHwnd);
            Assert.False(string.IsNullOrWhiteSpace(item.LocationUrl));
        }
    }

    [Fact]
    public void FocusOrOpenFolderStrategy_FallsBackToNewWindowWhenNoExplorerMatches()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"WinHotKey_F11_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var fallbackCalled = false;
            var fallback = new FakeLaunchStrategy(_ =>
            {
                fallbackCalled = true;
                return new LaunchResult(true, PathStatus.Ok, ActionKind: LaunchActionKind.Opened);
            });

            var strategy = new FocusOrOpenFolderStrategy(
                fallback,
                new WindowFocusService(),
                windowEnumerator: () => []);

            var result = strategy.Launch(tempDir);
            Assert.True(result.Success);
            Assert.True(fallbackCalled);
            Assert.Equal(LaunchActionKind.Opened, result.ActionKind);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void WindowBoundsValidator_RestoresMultiMonitorAndFallsBackOnDisconnectedMonitor()
    {
        var monitors = new List<RectBounds>
        {
            new(0, 0, 1920, 1040),      // 주 모니터
            new(-1920, 0, 1920, 1040),  // 좌측 보조 모니터 (음수 X 좌표)
        };

        // 좌측 보조 모니터 위치는 정상 복원
        var onSecondary = WindowBoundsValidator.ValidateOrFallback(
            new WindowBoundsDto(-1400, 120, 740, 490),
            monitors);
        Assert.NotNull(onSecondary);
        Assert.Equal(-1400, onSecondary!.Left);

        // 분리된 우측 모니터(Left=2200) 위치는 null 반환 -> 주 모니터 중앙 안전 복귀
        var disconnected = WindowBoundsValidator.ValidateOrFallback(
            new WindowBoundsDto(2200, 120, 740, 490),
            monitors);
        Assert.Null(disconnected);

        // 모니터 작업 영역보다 큰 창은 작업 영역 크기로 보정
        var oversized = WindowBoundsValidator.ValidateOrFallback(
            new WindowBoundsDto(100, 100, 2500, 1400),
            [new RectBounds(0, 0, 1280, 720)]);
        Assert.NotNull(oversized);
        Assert.Equal(1280, oversized!.Width);
        Assert.Equal(720, oversized.Height);
    }

    [Fact]
    public void ConfigSerializer_OmitsComputedProperties_AndScrubsLegacyPollutedKeys()
    {
        var cfg = new AppConfig();
        cfg.Items.Add(new HotkeyItemModel
        {
            Name = "SampleApp",
            Type = HotkeyItemModel.TypeApp,
            TargetPath = @"C:\Tools\SampleApp.exe",
            LaunchMode = "focusExisting",
        });

        var json = ConfigSerializer.SerializeToString(cfg);
        Assert.DoesNotContain("isFolderType", json);
        Assert.DoesNotContain("isAppType", json);
        Assert.DoesNotContain("isSupportedType", json);
        Assert.DoesNotContain("isSupportedFolderType", json);
        Assert.DoesNotContain("isAppsFolderTarget", json);

        // 이전 v1.0 초기 빌드가 남긴 오염 키가 있어도 로드 시 자동 정리
        const string legacyPollutedJson = """
        {
          "schemaVersion": 1,
          "settings": { "defaultLaunchMode": "focusExisting" },
          "items": [
            {
              "id": "6ef4b02d-162e-4a56-9c9c-8008565f11f5",
              "name": "SampleApp",
              "type": "app",
              "targetPath": "C:\\Tools\\SampleApp.exe",
              "enabled": true,
              "isFolderType": false,
              "isAppType": true,
              "isSupportedType": true,
              "isSupportedFolderType": false,
              "isAppsFolderTarget": false,
              "futureCustomField": "preserved"
            }
          ]
        }
        """;

        var loaded = ConfigSerializer.Deserialize(legacyPollutedJson);
        var cleaned = ConfigSerializer.SerializeToString(loaded.Config);
        Assert.DoesNotContain("isFolderType", cleaned);
        Assert.DoesNotContain("isAppsFolderTarget", cleaned);
        Assert.Contains("futureCustomField", cleaned); // 정상적인 미래 필드는 여전히 보존!
    }

    private sealed class FakeLaunchStrategy(Func<string, LaunchResult> fn) : IFolderLaunchStrategy
    {
        public LaunchResult Launch(string expandedPath) => fn(expandedPath);
    }
}
