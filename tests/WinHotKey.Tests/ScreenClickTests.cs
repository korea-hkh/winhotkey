using System.Runtime.InteropServices;
using WinHotKey.Core;
using WinHotKey.Core.Config;
using WinHotKey.Core.Localization;
using WinHotKey.Native;
using WinHotKey.Services;
using Xunit;

namespace WinHotKey.Tests;

public sealed class ScreenClickTests
{
    [Theory]
    [InlineData(ClickCoordinateMode.Screen, 1240, 680, ClickMouseButton.Left, true, "click://screen/1240,680?button=left&restore=1")]
    [InlineData(ClickCoordinateMode.Screen, -1280, 420, ClickMouseButton.DoubleLeft, false, "click://screen/-1280,420?button=doubleLeft&restore=0")]
    [InlineData(ClickCoordinateMode.ActiveWindow, 320, 140, ClickMouseButton.Right, true, "click://activeWindow/320,140?button=right&restore=1")]
    public void ClickTargetSpec_RoundTripsCleanly(
        ClickCoordinateMode mode,
        int x,
        int y,
        ClickMouseButton button,
        bool restore,
        string expectedString)
    {
        var spec = new ClickTargetSpec(mode, x, y, button, restore);
        var encoded = spec.ToTargetString();
        Assert.Equal(expectedString, encoded);

        Assert.True(ClickTargetSpec.TryParse(encoded, out var parsed, out var error));
        Assert.Null(error);
        Assert.Equal(spec, parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://example.com")]
    [InlineData("click://unknown/100,100")]
    [InlineData("click://screen/abc,100")]
    [InlineData("click://screen/99999,100")]
    [InlineData("click://activeWindow/-10,50")]
    [InlineData("click://screen/100,100?button=middle")]
    [InlineData("click://screen/100,100?restore=maybe")]
    public void ClickTargetSpec_RejectsInvalidSpecs(string raw)
    {
        Assert.False(ClickTargetSpec.TryParse(raw, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void ResolveAbsolutePoint_HandlesMultiMonitorAndDeadZones()
    {
        // 좌측 보조 모니터(-1920..0, 0..1080) + 우측 주 모니터(0..2560, 0..1440)
        IReadOnlyList<PixelRect> monitors =
        [
            new(-1920, 0, 1920, 1080),
            new(0, 0, 2560, 1440),
        ];

        var leftMonSpec = new ClickTargetSpec(ClickCoordinateMode.Screen, -500, 500);
        var leftRes = leftMonSpec.ResolveAbsolutePoint(monitors, null);
        Assert.True(leftRes.IsValid);
        Assert.Equal(-500, leftRes.AbsoluteX);
        Assert.Equal(500, leftRes.AbsoluteY);

        // L자형 배치 사각지대 (-500, 1200) -> 범위 밖 차단
        var deadZoneSpec = new ClickTargetSpec(ClickCoordinateMode.Screen, -500, 1200);
        var deadRes = deadZoneSpec.ResolveAbsolutePoint(monitors, null);
        Assert.False(deadRes.IsValid);
        Assert.Equal(ClickBoundsFailure.OutsideVirtualScreen, deadRes.Failure);

        // 모니터 분리 후 (3000, 500) -> 범위 밖 차단
        var disconnectedSpec = new ClickTargetSpec(ClickCoordinateMode.Screen, 3000, 500);
        var discRes = disconnectedSpec.ResolveAbsolutePoint(monitors, null);
        Assert.False(discRes.IsValid);
        Assert.Equal(ClickBoundsFailure.OutsideVirtualScreen, discRes.Failure);
    }

    [Fact]
    public void ResolveAbsolutePoint_ActiveWindowMode_ValidatesBounds()
    {
        IReadOnlyList<PixelRect> monitors = [new(0, 0, 1920, 1080)];
        var spec = new ClickTargetSpec(ClickCoordinateMode.ActiveWindow, 200, 150);

        // 활성 창 없음
        var noWin = spec.ResolveAbsolutePoint(monitors, null);
        Assert.False(noWin.IsValid);
        Assert.Equal(ClickBoundsFailure.NoActiveWindow, noWin.Failure);

        // 활성 창 내부 정상
        var valid = spec.ResolveAbsolutePoint(monitors, new PixelRect(100, 50, 800, 600));
        Assert.True(valid.IsValid);
        Assert.Equal(300, valid.AbsoluteX);
        Assert.Equal(200, valid.AbsoluteY);

        // 활성 창이 작아져서 좌표 초과
        var smallWin = spec.ResolveAbsolutePoint(monitors, new PixelRect(100, 50, 150, 100));
        Assert.False(smallWin.IsValid);
        Assert.Equal(ClickBoundsFailure.OutsideActiveWindow, smallWin.Failure);
    }

    [Theory]
    [InlineData(0, 0, 1920, 1080, 0, 0)]
    [InlineData(0, 0, 1920, 1080, 1919, 1079)]
    [InlineData(0, 0, 3840, 2160, 1240, 680)]
    [InlineData(-1920, 0, 4480, 1440, -1280, 720)]
    [InlineData(-1920, 0, 4480, 1440, 2559, 1439)]
    public void NormalizeToVirtualDesktop_InvertsToExactPhysicalPixel(
        int vLeft,
        int vTop,
        int vWidth,
        int vHeight,
        int absX,
        int absY)
    {
        var vDesk = new PixelRect(vLeft, vTop, vWidth, vHeight);
        var (nx, ny) = ClickTargetSpec.NormalizeToVirtualDesktop(absX, absY, vDesk);

        Assert.InRange(nx, 0, 65535);
        Assert.InRange(ny, 0, 65535);

        // Windows win32k 역변환 검증: virtualLeft + (nx * virtualWidth) / 65536
        var reconstructedX = vLeft + (int)((nx * (long)vWidth) / 65536);
        var reconstructedY = vTop + (int)((ny * (long)vHeight) / 65536);
        Assert.Equal(absX, reconstructedX);
        Assert.Equal(absY, reconstructedY);
    }

    [Fact]
    public void NativeInputStruct_HasCorrectSizeForWin32SendInput()
    {
        var expectedSize = Environment.Is64BitProcess ? 40 : 28;
        Assert.Equal(expectedSize, Marshal.SizeOf<ScreenClickInterop.INPUT>());
    }

    [Fact]
    public void ScreenClickLaunchStrategy_WaitsModifiersAndPerformsClick()
    {
        var events = new List<string>();
        var monitors = new PixelRect[] { new(0, 0, 1920, 1080) };

        var strategy = new ScreenClickLaunchStrategy(
            monitorsProvider: () => monitors,
            activeWindowProvider: () => null,
            waitOrReleaseModifiers: () => events.Add("wait_mods"),
            clickPerformer: (x, y, btn, restore) =>
            {
                events.Add($"click:{x},{y},{btn},{restore}");
                return true;
            });

        var spec = new ClickTargetSpec(ClickCoordinateMode.Screen, 640, 360, ClickMouseButton.Right, RestoreCursor: true);
        var result = strategy.Launch(spec.ToTargetString());

        Assert.True(result.Success);
        Assert.Equal(LaunchActionKind.Clicked, result.ActionKind);
        Assert.Equal(["wait_mods", "click:640,360,Right,True"], events);
    }

    [Fact]
    public void ScreenClickLaunchStrategy_BlocksOutOfBoundsWithoutClicking()
    {
        var clicked = false;
        var strategy = new ScreenClickLaunchStrategy(
            monitorsProvider: () => [new(0, 0, 1920, 1080)],
            activeWindowProvider: () => null,
            waitOrReleaseModifiers: () => { },
            clickPerformer: (_, _, _, _) =>
            {
                clicked = true;
                return true;
            });

        var result = strategy.Launch("click://screen/2500,500?button=left&restore=1");

        Assert.False(result.Success);
        Assert.False(clicked);
        Assert.Equal(PathStatus.Missing, result.ObservedStatus);
        Assert.Equal(LaunchActionKind.Failed, result.ActionKind);
    }

    [Fact]
    public void ConfigSerializerAndImportPlanner_HandleClickItemsSafely()
    {
        var config = new AppConfig();
        config.Items.Add(new HotkeyItemModel
        {
            Name = "Record Button",
            Type = HotkeyItemModel.TypeClick,
            TargetPath = new ClickTargetSpec(ClickCoordinateMode.Screen, 1200, 700, ClickMouseButton.Left, true).ToTargetString(),
            Hotkey = new KeyCombinationDto(["Control", "Alt"], '1'),
            Enabled = true,
        });

        var json = ConfigSerializer.SerializeToString(config);
        Assert.DoesNotContain("isClickType", json);

        var loaded = ConfigSerializer.Deserialize(json);
        Assert.Single(loaded.Config.Items);
        Assert.True(loaded.Config.Items[0].IsClickType);
        Assert.True(loaded.Config.Items[0].IsSupportedType);

        // 유효한 click 항목 + 손상된 click 항목 혼합 가져오기
        const string importJson = """
        {
          "schemaVersion": 1,
          "settings": {},
          "items": [
            { "name": "Valid Click", "type": "click", "targetPath": "click://screen/500,300?button=doubleLeft&restore=0", "enabled": true },
            { "name": "Bad Click", "type": "click", "targetPath": "click://bad/999999,abc", "enabled": true }
          ]
        }
        """;
        var plan = ConfigImportPlanner.PlanImport(new AppConfig(), importJson, ConfigImportMode.Replace);
        Assert.True(plan.Success);
        Assert.Equal(1, plan.AddedCount);
        Assert.Equal(1, plan.RejectedUnsafeCount);
        Assert.Equal("click://screen/500,300?button=doubleLeft&restore=0", plan.ResultingConfig!.Items[0].TargetPath);
    }

    [Fact]
    public void FormatSubtitleAndDefaultName_WorkInKoreanAndEnglish()
    {
        var screenSpec = new ClickTargetSpec(ClickCoordinateMode.Screen, 1240, 680, ClickMouseButton.Left, true);
        Assert.Equal("좌클릭 · (1240, 680)", screenSpec.FormatSubtitle(AppLanguage.Korean));
        Assert.Equal("Left click · (1240, 680)", screenSpec.FormatSubtitle(AppLanguage.English));
        Assert.Equal("화면 클릭 (1240, 680)", screenSpec.GetDefaultDisplayName(AppLanguage.Korean));
        Assert.Equal("Screen click (1240, 680)", screenSpec.GetDefaultDisplayName(AppLanguage.English));

        var winSpec = new ClickTargetSpec(ClickCoordinateMode.ActiveWindow, 320, 140, ClickMouseButton.Right, false);
        Assert.Equal("우클릭 · 활성 창 (320, 140)", winSpec.FormatSubtitle(AppLanguage.Korean));
        Assert.Equal("Right click · Active window (320, 140)", winSpec.FormatSubtitle(AppLanguage.English));
    }
}
