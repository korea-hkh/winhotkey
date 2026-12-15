namespace WinHotKey.Core;

public readonly record struct MouseTriggerDecision(
    bool Swallow,
    Guid? TriggerItemId = null,
    bool InjectAltMenuMask = false)
{
    public static readonly MouseTriggerDecision PassThrough = new(false);
}

/// <summary>
/// v1.3 마우스 버튼(휠 클릭·측면 뒤로/앞으로) 저수준 훅 매칭 상태 머신 (순수 로직).
/// - 바인딩 스냅샷은 불변 Dictionary 참조 교체(volatile)로 락 없이 갱신합니다.
/// - 다운/업 쌍 소비 상태와 200ms 디바운스 사전은 훅 스레드만 단독 소유합니다.
/// </summary>
public sealed class MouseTriggerMatcher
{
    public const int WmMButtonDown = 0x0207;
    public const int WmMButtonUp = 0x0208;
    public const int WmXButtonDown = 0x020B;
    public const int WmXButtonUp = 0x020C;
    public const uint LlmhfInjected = 0x00000001;
    public const uint LlmhfLowerIlInjected = 0x00000002;
    public const double DebounceMilliseconds = 200.0;

    private volatile IReadOnlyDictionary<(HotkeyModifier Modifiers, int VirtualKey), Guid> _bindings =
        new Dictionary<(HotkeyModifier, int), Guid>();

    // UI 스레드에서 Reset 요청 시 세대 카운터만 원자적 증가 -> 훅 스레드에서 안전하게 초기화
    private int _resetGeneration;
    private int _observedResetGeneration;

    // 훅 스레드 단독 소유 상태
    private bool _swallowedMButton;
    private bool _swallowedXButton1;
    private bool _swallowedXButton2;
    private readonly Dictionary<Guid, long> _lastTriggerTicks = new();

    public static bool IsSupportedMouseMessage(int message) =>
        message is WmMButtonDown or WmMButtonUp or WmXButtonDown or WmXButtonUp;

    public static bool TryExtractMouseButton(int message, uint mouseData, out int virtualKey, out bool isDown)
    {
        if (message == WmMButtonDown)
        {
            virtualKey = KeyCombination.VkMButton;
            isDown = true;
            return true;
        }

        if (message == WmMButtonUp)
        {
            virtualKey = KeyCombination.VkMButton;
            isDown = false;
            return true;
        }

        if (message == WmXButtonDown || message == WmXButtonUp)
        {
            var xButton = (int)((mouseData >> 16) & 0xFFFF);
            virtualKey = xButton switch
            {
                1 => KeyCombination.VkXButton1,
                2 => KeyCombination.VkXButton2,
                _ => 0,
            };
            isDown = message == WmXButtonDown;
            return virtualKey != 0;
        }

        virtualKey = 0;
        isDown = false;
        return false;
    }

    public void UpdateBindings(IReadOnlyDictionary<Guid, KeyCombination> mouseBindings)
    {
        var map = new Dictionary<(HotkeyModifier, int), Guid>(mouseBindings.Count);
        foreach (var (itemId, combo) in mouseBindings)
        {
            if (combo.IsMouseButton && combo.Modifiers != HotkeyModifier.None)
                map[(combo.Modifiers, combo.VirtualKey)] = itemId;
        }

        _bindings = map;
        ResetTransientState();
    }

    public void ResetTransientState()
    {
        Interlocked.Increment(ref _resetGeneration);
    }

    public MouseTriggerDecision ProcessEvent(
        int message,
        uint mouseData,
        uint flags,
        bool ctrlDown,
        bool altDown,
        bool shiftDown,
        bool winDown,
        long nowTicks,
        long ticksPerSecond)
    {
        // SendInput 등 가상 주입 입력 무시 (F-16 클릭 등 자기 재귀 차단)
        if ((flags & (LlmhfInjected | LlmhfLowerIlInjected)) != 0)
            return MouseTriggerDecision.PassThrough;

        if (!TryExtractMouseButton(message, mouseData, out var vk, out var isDown))
            return MouseTriggerDecision.PassThrough;

        ApplyPendingResetIfNeeded();

        if (!isDown)
        {
            if (ConsumeSwallowedFlag(vk))
                return new MouseTriggerDecision(Swallow: true);

            return MouseTriggerDecision.PassThrough;
        }

        // Button Down
        if (winDown)
            return MouseTriggerDecision.PassThrough;

        var modifiers = HotkeyModifier.None;
        if (ctrlDown) modifiers |= HotkeyModifier.Control;
        if (altDown) modifiers |= HotkeyModifier.Alt;
        if (shiftDown) modifiers |= HotkeyModifier.Shift;

        if (modifiers == HotkeyModifier.None)
            return MouseTriggerDecision.PassThrough;

        var bindings = _bindings;
        if (!bindings.TryGetValue((modifiers, vk), out var itemId))
            return MouseTriggerDecision.PassThrough;

        SetSwallowedFlag(vk);

        var injectAltMask = (modifiers & HotkeyModifier.Alt) != 0;

        if (_lastTriggerTicks.TryGetValue(itemId, out var prevTicks) && ticksPerSecond > 0)
        {
            var elapsedMs = (nowTicks - prevTicks) * 1000.0 / ticksPerSecond;
            if (elapsedMs < DebounceMilliseconds)
            {
                // 디바운스 구간이라도 브라우저 뒤로/앞으로·새 탭 누수 방지를 위해 Down+Up은 흡수
                return new MouseTriggerDecision(
                    Swallow: true,
                    TriggerItemId: null,
                    InjectAltMenuMask: injectAltMask);
            }
        }

        _lastTriggerTicks[itemId] = nowTicks;
        return new MouseTriggerDecision(
            Swallow: true,
            TriggerItemId: itemId,
            InjectAltMenuMask: injectAltMask);
    }

    private void SetSwallowedFlag(int vk)
    {
        if (vk == KeyCombination.VkMButton) _swallowedMButton = true;
        else if (vk == KeyCombination.VkXButton1) _swallowedXButton1 = true;
        else if (vk == KeyCombination.VkXButton2) _swallowedXButton2 = true;
    }

    private bool ConsumeSwallowedFlag(int vk)
    {
        if (vk == KeyCombination.VkMButton && _swallowedMButton)
        {
            _swallowedMButton = false;
            return true;
        }
        if (vk == KeyCombination.VkXButton1 && _swallowedXButton1)
        {
            _swallowedXButton1 = false;
            return true;
        }
        if (vk == KeyCombination.VkXButton2 && _swallowedXButton2)
        {
            _swallowedXButton2 = false;
            return true;
        }
        return false;
    }

    private void ApplyPendingResetIfNeeded()
    {
        var gen = Volatile.Read(ref _resetGeneration);
        if (gen == _observedResetGeneration)
            return;

        _observedResetGeneration = gen;
        _swallowedMButton = false;
        _swallowedXButton1 = false;
        _swallowedXButton2 = false;
        _lastTriggerTicks.Clear();
    }
}
