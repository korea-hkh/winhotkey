namespace WinHotKey.Core;

public enum CaptureActionKind
{
    Ignore,
    Cancel,
    Clear,
    WinKeyUnsupported,
    Candidate,
}

public sealed record CaptureAction(CaptureActionKind Kind, KeyCombination? Combination = null)
{
    public static readonly CaptureAction Ignored = new(CaptureActionKind.Ignore);
    public static readonly CaptureAction Cancelled = new(CaptureActionKind.Cancel);
    public static readonly CaptureAction Cleared = new(CaptureActionKind.Clear);
    public static readonly CaptureAction WinUnsupported = new(CaptureActionKind.WinKeyUnsupported);
    public static CaptureAction FromCandidate(KeyCombination combo) => new(CaptureActionKind.Candidate, combo);
}

public static class KeyCaptureMapper
{
    private const int VkBack = 0x08;
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkPause = 0x13;
    private const int VkCapital = 0x14;
    private const int VkHangul = 0x15;
    private const int VkHanja = 0x19;
    private const int VkEscape = 0x1B;
    private const int VkSnapshot = 0x2C;
    private const int VkDelete = 0x2E;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;
    private const int VkApps = 0x5D;
    private const int VkNumLock = 0x90;
    private const int VkScroll = 0x91;
    private const int VkLShift = 0xA0;
    private const int VkRMenu = 0xA5;

    public static CaptureAction Map(int virtualKey, bool ctrl, bool alt, bool shift, bool win)
    {
        if (virtualKey <= 0)
            return CaptureAction.Ignored;

        if (virtualKey is VkLWin or VkRWin)
            return CaptureAction.Ignored;

        // 순수 수식 키 및 특수 무시 키
        if (virtualKey is VkShift or VkControl or VkMenu
            or (>= VkLShift and <= VkRMenu)
            or VkHangul or VkHanja or VkApps or VkSnapshot
            or VkPause or VkCapital or VkNumLock or VkScroll)
        {
            return CaptureAction.Ignored;
        }

        var modifiers = HotkeyModifier.None;
        if (ctrl) modifiers |= HotkeyModifier.Control;
        if (alt) modifiers |= HotkeyModifier.Alt;
        if (shift) modifiers |= HotkeyModifier.Shift;

        if (win)
            return CaptureAction.WinUnsupported;

        if (modifiers == HotkeyModifier.None && virtualKey == VkEscape)
            return CaptureAction.Cancelled;

        if (modifiers == HotkeyModifier.None && virtualKey is VkBack or VkDelete)
            return CaptureAction.Cleared;

        return CaptureAction.FromCandidate(new KeyCombination(modifiers, virtualKey));
    }

    public static CaptureAction MapMouseButton(int virtualKey, bool ctrl, bool alt, bool shift, bool win)
    {
        if (!KeyCombination.IsMouseButtonVk(virtualKey))
            return CaptureAction.Ignored;

        if (win)
            return CaptureAction.WinUnsupported;

        var modifiers = HotkeyModifier.None;
        if (ctrl) modifiers |= HotkeyModifier.Control;
        if (alt) modifiers |= HotkeyModifier.Alt;
        if (shift) modifiers |= HotkeyModifier.Shift;

        return CaptureAction.FromCandidate(new KeyCombination(modifiers, virtualKey));
    }
}
