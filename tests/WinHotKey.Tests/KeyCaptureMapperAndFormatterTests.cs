using WinHotKey.Core;
using Xunit;

namespace WinHotKey.Tests;

public sealed class KeyCaptureMapperAndFormatterTests
{
    [Theory]
    [InlineData(0x10)] // Shift
    [InlineData(0x11)] // Control
    [InlineData(0x12)] // Alt
    [InlineData(0xA0)] // LShift
    [InlineData(0xA5)] // RAlt
    [InlineData(0x5B)] // LWin
    [InlineData(0x5C)] // RWin
    [InlineData(0x15)] // HangulMode
    [InlineData(0x19)] // HanjaMode
    [InlineData(0x5D)] // Apps
    [InlineData(0x2C)] // PrintScreen
    [InlineData(0x13)] // Pause
    [InlineData(0x14)] // CapsLock
    public void KeyCaptureMapper_IgnoresModifiersAndSpecialKoreanOrSystemKeys(int vk)
    {
        var action = KeyCaptureMapper.Map(vk, ctrl: false, alt: false, shift: false, win: false);
        Assert.Equal(CaptureActionKind.Ignore, action.Kind);
    }

    [Fact]
    public void KeyCaptureMapper_HandlesCancelClearAndWinUnsupported()
    {
        Assert.Equal(CaptureActionKind.Cancel, KeyCaptureMapper.Map(0x1B, false, false, false, false).Kind);
        Assert.Equal(CaptureActionKind.Clear, KeyCaptureMapper.Map(0x08, false, false, false, false).Kind);
        Assert.Equal(CaptureActionKind.Clear, KeyCaptureMapper.Map(0x2E, false, false, false, false).Kind);
        Assert.Equal(CaptureActionKind.WinKeyUnsupported, KeyCaptureMapper.Map('D', false, false, false, win: true).Kind);

        // Ctrl+Backspace는 Clear가 아니라 Candidate로 전달됨
        var ctrlBack = KeyCaptureMapper.Map(0x08, ctrl: true, alt: false, shift: false, win: false);
        Assert.Equal(CaptureActionKind.Candidate, ctrlBack.Kind);
    }

    [Fact]
    public void KeyCaptureMapper_ProducesCandidateWithNormalizedModifiers()
    {
        var action = KeyCaptureMapper.Map('1', ctrl: true, alt: true, shift: false, win: false);
        Assert.Equal(CaptureActionKind.Candidate, action.Kind);
        Assert.Equal(new KeyCombination(HotkeyModifier.Control | HotkeyModifier.Alt, '1'), action.Combination);
    }

    [Fact]
    public void KeyFormatter_FormatsStandardKeysAndModifierOrder()
    {
        Assert.Equal("Ctrl + Alt + 1",
            KeyFormatter.Format(new KeyCombination(HotkeyModifier.Control | HotkeyModifier.Alt, '1')));
        Assert.Equal("Ctrl + Alt + Shift + D",
            KeyFormatter.Format(new KeyCombination(HotkeyModifier.Shift | HotkeyModifier.Control | HotkeyModifier.Alt, 'D')));
        Assert.Equal("F5",
            KeyFormatter.Format(new KeyCombination(HotkeyModifier.None, 0x74)));
        Assert.Equal("Ctrl + Alt + Num 3",
            KeyFormatter.Format(new KeyCombination(HotkeyModifier.Control | HotkeyModifier.Alt, 0x63)));
        Assert.Equal("Ctrl + Alt + →",
            KeyFormatter.Format(new KeyCombination(HotkeyModifier.Control | HotkeyModifier.Alt, 0x27)));
    }

    [Fact]
    public void KeyFormatter_UsesLayoutProviderForOemAndExtendedFallback()
    {
        var fakeLayout = new FakeKeyboardLayoutProvider(charMap: new() { [0xBA] = ';' }, scanMap: new() { [(0xDF, false)] = "OEM8" });

        Assert.Equal("Ctrl + Alt + ;",
            KeyFormatter.Format(new KeyCombination(HotkeyModifier.Control | HotkeyModifier.Alt, 0xBA), fakeLayout));
        Assert.True(KeyFormatter.IsExtendedKey(0x27)); // Arrow Right
        Assert.True(KeyFormatter.IsExtendedKey(0x2E)); // Delete
        Assert.False(KeyFormatter.IsExtendedKey('A'));
    }

    private sealed class FakeKeyboardLayoutProvider(
        Dictionary<int, char>? charMap = null,
        Dictionary<(int Vk, bool Ext), string>? scanMap = null) : IKeyboardLayoutProvider
    {
        public char? MapVirtualKeyToChar(int virtualKey) =>
            charMap is not null && charMap.TryGetValue(virtualKey, out var ch) ? ch : null;

        public string? GetKeyNameFromScanCode(int virtualKey, bool isExtended) =>
            scanMap is not null && scanMap.TryGetValue((virtualKey, isExtended), out var name) ? name : null;
    }
}
