using WinHotKey.Core;
using WinHotKey.Core.Config;
using WinHotKey.Core.Localization;
using WinHotKey.Native;
using WinHotKey.Services;
using Xunit;

namespace WinHotKey.Tests;

[Collection("Localization")]
public sealed class MouseTriggerAndSchemaTests : IDisposable
{
    private readonly string _tempDir;

    public MouseTriggerAndSchemaTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"WinHotKeyV13Tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void KeyCaptureMapper_MapMouseButton_HandlesSideMiddleBareWinAndInvalid()
    {
        var ctrlBack = KeyCaptureMapper.MapMouseButton(KeyCombination.VkXButton1, ctrl: true, alt: false, shift: false, win: false);
        Assert.Equal(CaptureActionKind.Candidate, ctrlBack.Kind);
        Assert.Equal(new KeyCombination(HotkeyModifier.Control, KeyCombination.VkXButton1), ctrlBack.Combination);

        var ctrlMiddle = KeyCaptureMapper.MapMouseButton(KeyCombination.VkMButton, ctrl: true, alt: false, shift: false, win: false);
        Assert.Equal(CaptureActionKind.Candidate, ctrlMiddle.Kind);
        Assert.Equal(new KeyCombination(HotkeyModifier.Control, KeyCombination.VkMButton), ctrlMiddle.Combination);

        var bareBack = KeyCaptureMapper.MapMouseButton(KeyCombination.VkXButton1, ctrl: false, alt: false, shift: false, win: false);
        Assert.Equal(CaptureActionKind.Candidate, bareBack.Kind);
        Assert.Equal(new KeyCombination(HotkeyModifier.None, KeyCombination.VkXButton1), bareBack.Combination);

        var withWin = KeyCaptureMapper.MapMouseButton(KeyCombination.VkXButton2, ctrl: true, alt: false, shift: false, win: true);
        Assert.Equal(CaptureActionKind.WinKeyUnsupported, withWin.Kind);

        var leftClick = KeyCaptureMapper.MapMouseButton(KeyCombination.VkLButton, ctrl: true, alt: false, shift: false, win: false);
        Assert.Equal(CaptureActionKind.Ignore, leftClick.Kind);
    }

    [Theory]
    [InlineData(HotkeyModifier.None, KeyCombination.VkMButton, ValidationOutcome.Blocked)]
    [InlineData(HotkeyModifier.None, KeyCombination.VkXButton1, ValidationOutcome.Blocked)]
    [InlineData(HotkeyModifier.None, KeyCombination.VkXButton2, ValidationOutcome.Blocked)]
    [InlineData(HotkeyModifier.Control, KeyCombination.VkMButton, ValidationOutcome.Ok)]
    [InlineData(HotkeyModifier.Alt, KeyCombination.VkMButton, ValidationOutcome.Ok)]
    [InlineData(HotkeyModifier.Control, KeyCombination.VkXButton1, ValidationOutcome.Ok)]
    [InlineData(HotkeyModifier.Alt, KeyCombination.VkXButton2, ValidationOutcome.Ok)]
    [InlineData(HotkeyModifier.Shift, KeyCombination.VkXButton1, ValidationOutcome.Ok)]
    [InlineData(HotkeyModifier.Control | HotkeyModifier.Shift, KeyCombination.VkXButton2, ValidationOutcome.Ok)]
    [InlineData(HotkeyModifier.Control, KeyCombination.VkLButton, ValidationOutcome.Blocked)]
    [InlineData(HotkeyModifier.Control, KeyCombination.VkRButton, ValidationOutcome.Blocked)]
    [InlineData(HotkeyModifier.Control, 0x5B, ValidationOutcome.Blocked)]
    [InlineData(HotkeyModifier.Control, 0, ValidationOutcome.Blocked)]
    [InlineData(HotkeyModifier.Control, 0x100, ValidationOutcome.Blocked)]
    public void HotkeyValidator_ValidatesMouseSideAndMiddleButtonsAndBlocksLeftRight(
        HotkeyModifier modifiers,
        int vk,
        ValidationOutcome expected)
    {
        var result = HotkeyValidator.Validate(new KeyCombination(modifiers, vk), [], Guid.NewGuid());
        Assert.Equal(expected, result.Outcome);
    }

    [Fact]
    public void HotkeyValidator_MouseSideButton_DetectsSameAndDuplicate()
    {
        var item1 = new HotkeyItemModel { Id = Guid.NewGuid(), Name = "Item1", Enabled = false };
        var combo = new KeyCombination(HotkeyModifier.Control, KeyCombination.VkXButton1);
        item1.SetKeyCombination(combo);

        var same = HotkeyValidator.Validate(combo, [item1], item1.Id);
        Assert.Equal(ValidationOutcome.Unchanged, same.Outcome);

        var dup = HotkeyValidator.Validate(combo, [item1], Guid.NewGuid());
        Assert.Equal(ValidationOutcome.Duplicate, dup.Outcome);
        Assert.Equal(item1.Id, dup.ConflictItemId);
    }

    [Fact]
    public void KeyFormatter_FormatsMouseSideButtonsFriendlyInKoreanAndEnglish()
    {
        var original = Strings.Instance.CurrentLanguage;
        try
        {
            Strings.Instance.SetLanguage(AppLanguage.Korean);
            Assert.Equal("Ctrl + 마우스 휠 클릭", KeyFormatter.Format(new KeyCombination(HotkeyModifier.Control, KeyCombination.VkMButton)));
            Assert.Equal("Ctrl + 마우스 뒤로", KeyFormatter.Format(new KeyCombination(HotkeyModifier.Control, KeyCombination.VkXButton1)));
            Assert.Equal("Alt + 마우스 앞으로", KeyFormatter.Format(new KeyCombination(HotkeyModifier.Alt, KeyCombination.VkXButton2)));
            Assert.Equal("Ctrl + Shift + 마우스 뒤로", KeyFormatter.Format(new KeyCombination(HotkeyModifier.Control | HotkeyModifier.Shift, KeyCombination.VkXButton1)));

            Strings.Instance.SetLanguage(AppLanguage.English);
            Assert.Equal("Ctrl + Mouse Middle", KeyFormatter.Format(new KeyCombination(HotkeyModifier.Control, KeyCombination.VkMButton)));
            Assert.Equal("Ctrl + Mouse Back", KeyFormatter.Format(new KeyCombination(HotkeyModifier.Control, KeyCombination.VkXButton1)));
            Assert.Equal("Alt + Mouse Forward", KeyFormatter.Format(new KeyCombination(HotkeyModifier.Alt, KeyCombination.VkXButton2)));
            Assert.Equal("Ctrl + Shift + Mouse Back", KeyFormatter.Format(new KeyCombination(HotkeyModifier.Control | HotkeyModifier.Shift, KeyCombination.VkXButton1)));
        }
        finally
        {
            Strings.Instance.SetLanguage(original);
        }
    }

    [Fact]
    public void MouseTriggerMatcher_SwallowsDownAndUpPairEvenWhenModifierReleasedFirst()
    {
        var matcher = new MouseTriggerMatcher();
        var itemId = Guid.NewGuid();
        matcher.UpdateBindings(new Dictionary<Guid, KeyCombination>
        {
            [itemId] = new(HotkeyModifier.Control, KeyCombination.VkXButton1),
        });

        const uint x1Data = 1u << 16;
        const long freq = 1000;

        // 1. Ctrl + XButton1 Down -> 흡수 + 발동
        var down = matcher.ProcessEvent(MouseTriggerMatcher.WmXButtonDown, x1Data, 0, ctrlDown: true, altDown: false, shiftDown: false, winDown: false, nowTicks: 1000, ticksPerSecond: freq);
        Assert.True(down.Swallow);
        Assert.Equal(itemId, down.TriggerItemId);
        Assert.False(down.InjectAltMenuMask);

        // 2. 사용자가 Ctrl을 먼저 뗀 뒤 XButton1 Up -> 여전히 반드시 흡수 (브라우저 뒤로가기 누수 0%)
        var up = matcher.ProcessEvent(MouseTriggerMatcher.WmXButtonUp, x1Data, 0, ctrlDown: false, altDown: false, shiftDown: false, winDown: false, nowTicks: 1080, ticksPerSecond: freq);
        Assert.True(up.Swallow);
        Assert.Null(up.TriggerItemId);

        // 3. 이후 단독 XButton1 Down/Up -> 통과 (브라우저 뒤로가기 정상 동작)
        var bareDown = matcher.ProcessEvent(MouseTriggerMatcher.WmXButtonDown, x1Data, 0, ctrlDown: false, altDown: false, shiftDown: false, winDown: false, nowTicks: 1500, ticksPerSecond: freq);
        var bareUp = matcher.ProcessEvent(MouseTriggerMatcher.WmXButtonUp, x1Data, 0, ctrlDown: false, altDown: false, shiftDown: false, winDown: false, nowTicks: 1550, ticksPerSecond: freq);
        Assert.False(bareDown.Swallow);
        Assert.False(bareUp.Swallow);
    }

    [Fact]
    public void MouseTriggerMatcher_HandlesMiddleClickDownAndUpPairAndBarePassThrough()
    {
        var matcher = new MouseTriggerMatcher();
        var itemId = Guid.NewGuid();
        matcher.UpdateBindings(new Dictionary<Guid, KeyCombination>
        {
            [itemId] = new(HotkeyModifier.Control, KeyCombination.VkMButton),
        });

        const long freq = 1000;

        // Ctrl + 휠 클릭 Down -> 흡수 + 발동
        var down = matcher.ProcessEvent(MouseTriggerMatcher.WmMButtonDown, 0, 0, ctrlDown: true, altDown: false, shiftDown: false, winDown: false, nowTicks: 1000, ticksPerSecond: freq);
        Assert.True(down.Swallow);
        Assert.Equal(itemId, down.TriggerItemId);

        // Ctrl을 먼저 뗀 뒤 휠 클릭 Up -> 여전히 반드시 흡수 (새 탭/자동 스크롤 누수 차단)
        var up = matcher.ProcessEvent(MouseTriggerMatcher.WmMButtonUp, 0, 0, ctrlDown: false, altDown: false, shiftDown: false, winDown: false, nowTicks: 1060, ticksPerSecond: freq);
        Assert.True(up.Swallow);
        Assert.Null(up.TriggerItemId);

        // 단독 휠 클릭 -> 통과 (브라우저 새 탭 열기/닫기 정상 유지)
        var bareDown = matcher.ProcessEvent(MouseTriggerMatcher.WmMButtonDown, 0, 0, ctrlDown: false, altDown: false, shiftDown: false, winDown: false, nowTicks: 1500, ticksPerSecond: freq);
        var bareUp = matcher.ProcessEvent(MouseTriggerMatcher.WmMButtonUp, 0, 0, ctrlDown: false, altDown: false, shiftDown: false, winDown: false, nowTicks: 1560, ticksPerSecond: freq);
        Assert.False(bareDown.Swallow);
        Assert.False(bareUp.Swallow);
    }

    [Fact]
    public void MouseTriggerMatcher_HandlesAltMaskWinBlockInjectedIgnoreDebounceAndReset()
    {
        var matcher = new MouseTriggerMatcher();
        var itemId = Guid.NewGuid();
        matcher.UpdateBindings(new Dictionary<Guid, KeyCombination>
        {
            [itemId] = new(HotkeyModifier.Alt, KeyCombination.VkXButton2),
        });

        const uint x2Data = 2u << 16;
        const long freq = 1000;

        // 1. 마우스 이동·일반 클릭 즉시 통과
        var move = matcher.ProcessEvent(0x0200, 0, 0, true, true, false, false, 100, freq);
        Assert.False(move.Swallow);

        // 2. SendInput 가상 입력 무시 (LLMHF_INJECTED / LLMHF_LOWER_IL_INJECTED)
        var injected = matcher.ProcessEvent(MouseTriggerMatcher.WmXButtonDown, x2Data, MouseTriggerMatcher.LlmhfInjected, false, true, false, false, 200, freq);
        var lowerIl = matcher.ProcessEvent(MouseTriggerMatcher.WmXButtonDown, x2Data, MouseTriggerMatcher.LlmhfLowerIlInjected, false, true, false, false, 210, freq);
        Assert.False(injected.Swallow);
        Assert.False(lowerIl.Swallow);

        // 3. Win 키 혼입 무시
        var withWin = matcher.ProcessEvent(MouseTriggerMatcher.WmXButtonDown, x2Data, 0, false, true, false, true, 300, freq);
        Assert.False(withWin.Swallow);

        // 4. Alt + XButton2 매칭 -> Alt 메뉴 마스킹 지시 + 발동
        var first = matcher.ProcessEvent(MouseTriggerMatcher.WmXButtonDown, x2Data, 0, false, true, false, false, 1000, freq);
        Assert.True(first.Swallow);
        Assert.Equal(itemId, first.TriggerItemId);
        Assert.True(first.InjectAltMenuMask);

        // 5. 200ms 이내 재입력 -> 흡수는 유지하되 중복 발동 차단
        var rapid = matcher.ProcessEvent(MouseTriggerMatcher.WmXButtonDown, x2Data, 0, false, true, false, false, 1100, freq);
        Assert.True(rapid.Swallow);
        Assert.Null(rapid.TriggerItemId);

        // 6. ResetTransientState 호출 후 swallowedDown 고착 해제 확인
        matcher.ResetTransientState();
        var strayUp = matcher.ProcessEvent(MouseTriggerMatcher.WmXButtonUp, x2Data, 0, false, false, false, false, 1150, freq);
        Assert.False(strayUp.Swallow);

        // 7. Reset 후 즉시 재발동 가능
        var afterReset = matcher.ProcessEvent(MouseTriggerMatcher.WmXButtonDown, x2Data, 0, false, true, false, false, 1200, freq);
        Assert.True(afterReset.Swallow);
        Assert.Equal(itemId, afterReset.TriggerItemId);
    }

    [Fact]
    public void GlobalHotkeyService_LazyMouseHookLifecycleSuspendFailAndSelfHeal()
    {
        var fakeKb = new FakeNativeHotkeyApi();
        var fakeMouse = new FakeNativeMouseHookApi();
        using var service = new GlobalHotkeyService(fakeKb, null, fakeMouse);

        var kbId = Guid.NewGuid();
        var mouseId = Guid.NewGuid();

        // 1. 키보드 항목만 있을 때 -> 마우스 훅 바인딩 0건 (Zero-Overhead)
        var failed1 = service.ApplyAll(new Dictionary<Guid, KeyCombination>
        {
            [kbId] = new(HotkeyModifier.Control | HotkeyModifier.Alt, '1'),
        });
        Assert.Empty(failed1);
        Assert.Single(fakeKb.Registered);
        Assert.Empty(fakeMouse.ActiveBindings);
        Assert.False(fakeMouse.IsRunning);

        // 2. 마우스 항목 추가 -> 마우스 훅 활성화
        var failed2 = service.ApplyAll(new Dictionary<Guid, KeyCombination>
        {
            [kbId] = new(HotkeyModifier.Control | HotkeyModifier.Alt, '1'),
            [mouseId] = new(HotkeyModifier.Control, KeyCombination.VkXButton1),
        });
        Assert.Empty(failed2);
        Assert.Single(fakeKb.Registered);
        Assert.Single(fakeMouse.ActiveBindings);
        Assert.True(fakeMouse.IsRunning);

        // 3. 절전/잠금 복귀 알림 -> ReinstallIfActive 호출
        fakeKb.SimulateResumeOrUnlock();
        Assert.Equal(1, fakeMouse.ReinstallCount);

        // 4. 발동 전달
        Guid? triggered = null;
        service.HotkeyPressed += id => triggered = id;
        fakeMouse.SimulateTrigger(mouseId);
        Assert.Equal(mouseId, triggered);

        // 5. 중첩 Suspend(UserPause + Recording) -> Stop 호출, Resume(Recording) 후에도 계속 중지
        service.Suspend(SuspendReason.UserPause);
        Assert.False(fakeMouse.IsRunning);
        service.Suspend(SuspendReason.Recording);
        service.Resume(SuspendReason.Recording);
        Assert.False(fakeMouse.IsRunning);

        // 중지 중 절전 복귀 알림 -> 재설치 안 함
        fakeKb.SimulateResumeOrUnlock();
        Assert.Equal(1, fakeMouse.ReinstallCount);

        // 6. UserPause 해제 + 훅 설치 실패 시 failed 목록에 마우스 항목 반환
        fakeMouse.FailNextSync = true;
        var failed3 = service.Resume(SuspendReason.UserPause);
        Assert.Single(failed3);
        Assert.Equal(mouseId, failed3[0]);

        // 7. 녹화 가로채기 모드: 창 내부/외부 마우스 이벤트 전달 확인
        RecordedMouseButtonEvent? captured = null;
        service.RecordingMouseCaptured += ev => captured = ev;
        service.BeginRecordingMouseIntercept((nint)0x1234);
        Assert.Equal((nint)0x1234, fakeMouse.RecordingHwnd);
        fakeMouse.SimulateRecordingCapture(new RecordedMouseButtonEvent(KeyCombination.VkXButton1, false, false, false, false, IsInsideTargetWindow: false));
        Assert.NotNull(captured);
        Assert.False(captured!.Value.IsInsideTargetWindow);
        service.EndRecordingMouseIntercept();
        Assert.Equal(nint.Zero, fakeMouse.RecordingHwnd);
    }

    [Fact]
    public void ConfigSerializer_MigratesV1ToV2LosslesslyAndRoundTripsMouseHotkey()
    {
        const string v1Json = """
        {
          "schemaVersion": 1,
          "customRootExtra": "keep",
          "settings": {
            "startAtLogin": false,
            "defaultLaunchMode": "focusExisting",
            "showVisualFeedback": true,
            "language": "ko"
          },
          "items": [
            {
              "id": "550e8400-e29b-41d4-a716-446655440000",
              "name": "프로젝트 폴더",
              "type": "folder",
              "targetPath": "C:\\Work\\Project",
              "hotkey": { "modifiers": ["Control", "Alt"], "virtualKey": 49 },
              "enabled": true,
              "futureItemMeta": 42
            }
          ]
        }
        """;

        var migrated = ConfigSerializer.Deserialize(v1Json);
        Assert.False(migrated.IsNewerUnsupportedSchema);
        Assert.True(migrated.WasMigrated);
        Assert.Equal(AppConfig.CurrentSchemaVersion, migrated.Config.SchemaVersion);
        Assert.Equal(AppConfig.CurrentMinAppVersion, migrated.Config.MinAppVersion);
        Assert.Single(migrated.Config.Items);

        // 마우스 측면 버튼 항목 추가 후 직렬화/역직렬화 왕복 확인
        var mouseItem = new HotkeyItemModel
        {
            Name = "화면 클릭",
            Type = HotkeyItemModel.TypeClick,
            TargetPath = "click://screen/100,200?button=left&restore=1",
        };
        mouseItem.SetKeyCombination(new KeyCombination(HotkeyModifier.Control, KeyCombination.VkXButton1));
        migrated.Config.Items.Add(mouseItem);

        var serialized = ConfigSerializer.SerializeToString(migrated.Config);
        Assert.Contains("\"schemaVersion\": 2", serialized);
        Assert.Contains("\"minAppVersion\": \"1.3.0\"", serialized);
        Assert.Contains("customRootExtra", serialized);
        Assert.Contains("futureItemMeta", serialized);

        var reloaded = ConfigSerializer.Deserialize(serialized);
        Assert.False(reloaded.WasMigrated);
        Assert.Equal(2, reloaded.Config.Items.Count);
        var loadedMouse = reloaded.Config.Items[1].ToKeyCombination();
        Assert.Equal(new KeyCombination(HotkeyModifier.Control, KeyCombination.VkXButton1), loadedMouse);
    }

    [Fact]
    public void ConfigService_NewerSchemaWithBreakingBody_OpensReadOnlyWithoutCorruptQuarantine()
    {
        var portableDir = Path.Combine(_tempDir, "future_portable");
        var stdDir = Path.Combine(_tempDir, "future_std");
        Directory.CreateDirectory(portableDir);
        File.WriteAllText(Path.Combine(portableDir, "portable.flag"), string.Empty);

        // 미래 스키마에서 items 구조가 완전히 바뀌어 역직렬화 JsonException이 나도 .corrupt 격리 금지
        const string breakingFutureJson = """
        {
          "schemaVersion": 99,
          "minAppVersion": "9.0.0",
          "settings": { "language": "ko" },
          "items": "future-incompatible-structure"
        }
        """;
        File.WriteAllText(Path.Combine(portableDir, "config.json"), breakingFutureJson);

        using var svc = new ConfigService(overrideBaseDir: portableDir, overrideStandardDir: stdDir);
        var loaded = svc.InitializeAndLoad();

        Assert.True(loaded.IsReadOnly);
        Assert.Equal(ReadOnlyReasonKind.NewerSchema, loaded.ReadOnlyKind);
        Assert.Equal("9.0.0", loaded.NewerSchemaMinAppVersion);
        Assert.Equal(99, loaded.NewerSchemaVersion);
        Assert.Equal("더 최신 버전 설정이라 읽기 전용으로 열렸습니다. v9.0.0 이상으로 업데이트해 주세요.", loaded.ReadOnlyReason);
        Assert.Empty(Directory.GetFiles(portableDir, "config.json.corrupt.*"));

        // 영어 포맷 및 minAppVersion 부재 시 일반 문구 확인
        var enBanner = ConfigService.FormatReadOnlyBannerText(ReadOnlyReasonKind.NewerSchema, null, "9.0.0", AppLanguage.English);
        Assert.Contains("v9.0.0", enBanner);
        Assert.DoesNotContain("Cannot save settings:", enBanner);

        var genericKo = ConfigService.FormatReadOnlyBannerText(ReadOnlyReasonKind.NewerSchema, null, null, AppLanguage.Korean);
        Assert.Equal("더 최신 버전 설정이라 읽기 전용으로 열렸습니다. 최신 버전으로 업데이트해 주세요.", genericKo);
    }

    [Fact]
    public void ConfigImportPlanner_HandlesMouseHotkeysAndNewerSchemaMinAppVersion()
    {
        var current = new AppConfig();

        const string importJson = """
        {
          "schemaVersion": 2,
          "minAppVersion": "1.3.0",
          "settings": { "language": "ko" },
          "items": [
            {
              "name": "Valid Mouse",
              "type": "folder",
              "targetPath": "C:\\Work\\Valid",
              "hotkey": { "modifiers": ["Control"], "virtualKey": 5 },
              "enabled": true
            },
            {
              "name": "Valid Middle",
              "type": "folder",
              "targetPath": "C:\\Work\\Middle",
              "hotkey": { "modifiers": ["Control"], "virtualKey": 4 },
              "enabled": true
            },
            {
              "name": "Bare Mouse Blocked",
              "type": "folder",
              "targetPath": "C:\\Work\\Bare",
              "hotkey": { "modifiers": [], "virtualKey": 5 },
              "enabled": true
            },
            {
              "name": "Bare Middle Blocked",
              "type": "folder",
              "targetPath": "C:\\Work\\BareMiddle",
              "hotkey": { "modifiers": [], "virtualKey": 4 },
              "enabled": true
            },
            {
              "name": "Left Click Blocked",
              "type": "folder",
              "targetPath": "C:\\Work\\Left",
              "hotkey": { "modifiers": ["Control"], "virtualKey": 1 },
              "enabled": true
            }
          ]
        }
        """;

        var plan = ConfigImportPlanner.PlanImport(current, importJson, ConfigImportMode.Replace);
        Assert.True(plan.Success);
        Assert.Equal(5, plan.AddedCount);
        Assert.Equal(3, plan.ClearedHotkeyCount);
        Assert.Equal(AppConfig.CurrentSchemaVersion, plan.ResultingConfig!.SchemaVersion);
        Assert.Equal(AppConfig.CurrentMinAppVersion, plan.ResultingConfig.MinAppVersion);
        Assert.NotNull(plan.ResultingConfig.Items[0].Hotkey);
        Assert.NotNull(plan.ResultingConfig.Items[1].Hotkey);
        Assert.Null(plan.ResultingConfig.Items[2].Hotkey);
        Assert.Null(plan.ResultingConfig.Items[3].Hotkey);
        Assert.Null(plan.ResultingConfig.Items[4].Hotkey);

        // 상위 스키마 거부 시 minAppVersion 안내 포함 확인
        var originalLang = Strings.Instance.CurrentLanguage;
        try
        {
            Strings.Instance.SetLanguage(AppLanguage.Korean);
            var newerPlan = ConfigImportPlanner.PlanImport(
                current,
                """{"schemaVersion":99,"minAppVersion":"2.5.0","settings":{},"items":[]}""",
                ConfigImportMode.Replace);
            Assert.False(newerPlan.Success);
            Assert.Contains("v2.5.0", newerPlan.ErrorMessage);
        }
        finally
        {
            Strings.Instance.SetLanguage(originalLang);
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private sealed class FakeNativeHotkeyApi : INativeHotkeyApi
    {
        public Dictionary<int, (uint Mods, uint Vk)> Registered { get; } = new();
#pragma warning disable CS0067
        public event Action<int>? HotkeyMessageReceived;
        public event Action? VolumeDeviceChanged;
#pragma warning restore CS0067
        public event Action? SystemResumedOrUnlocked;

        public bool RegisterHotKey(int id, uint fsModifiers, uint vk, out int win32Error)
        {
            Registered[id] = (fsModifiers, vk);
            win32Error = 0;
            return true;
        }

        public bool UnregisterHotKey(int id) => Registered.Remove(id);
        public void SimulateResumeOrUnlock() => SystemResumedOrUnlocked?.Invoke();
        public void Dispose() => Registered.Clear();
    }

    private sealed class FakeNativeMouseHookApi : INativeMouseHookApi
    {
        public Dictionary<Guid, KeyCombination> ActiveBindings { get; private set; } = new();
        public bool IsRunning { get; private set; }
        public bool FailNextSync { get; set; }
        public int ReinstallCount { get; private set; }
        public nint RecordingHwnd { get; private set; }

        public event Action<Guid>? MouseHotkeyTriggered;
        public event Action<RecordedMouseButtonEvent>? RecordingMouseButtonCaptured;

        public bool SyncBindings(IReadOnlyDictionary<Guid, KeyCombination> mouseBindings)
        {
            ActiveBindings = new Dictionary<Guid, KeyCombination>(mouseBindings);
            if (mouseBindings.Count == 0)
            {
                IsRunning = false;
                return true;
            }

            if (FailNextSync)
            {
                FailNextSync = false;
                IsRunning = false;
                return false;
            }

            IsRunning = true;
            return true;
        }

        public void Stop()
        {
            IsRunning = false;
        }

        public void ReinstallIfActive()
        {
            if (IsRunning && ActiveBindings.Count > 0)
                ReinstallCount++;
        }

        public void StartRecordingIntercept(nint targetWindowHwnd) => RecordingHwnd = targetWindowHwnd;
        public void StopRecordingIntercept() => RecordingHwnd = nint.Zero;

        public void SimulateTrigger(Guid itemId) => MouseHotkeyTriggered?.Invoke(itemId);
        public void SimulateRecordingCapture(RecordedMouseButtonEvent ev) => RecordingMouseButtonCaptured?.Invoke(ev);

        public void Dispose()
        {
            IsRunning = false;
            RecordingHwnd = nint.Zero;
            ActiveBindings.Clear();
        }
    }
}
