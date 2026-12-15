using WinHotKey.Core.Localization;

namespace WinHotKey.Core;

public interface IKeyboardLayoutProvider
{
    char? MapVirtualKeyToChar(int virtualKey);
    string? GetKeyNameFromScanCode(int virtualKey, bool isExtended);
}

public static class KeyFormatter
{
    private static readonly Dictionary<int, string> SpecialKeyNames = new()
    {
        [0x08] = "Backspace",
        [0x09] = "Tab",
        [0x0D] = "Enter",
        [0x1B] = "Esc",
        [0x20] = "Space",
        [0x21] = "PgUp",
        [0x22] = "PgDn",
        [0x23] = "End",
        [0x24] = "Home",
        [0x25] = "←",
        [0x26] = "↑",
        [0x27] = "→",
        [0x28] = "↓",
        [0x2D] = "Ins",
        [0x2E] = "Del",
        [0x6A] = "Num *",
        [0x6B] = "Num +",
        [0x6D] = "Num -",
        [0x6E] = "Num .",
        [0x6F] = "Num /",
    };

    private static readonly Dictionary<int, string> FallbackOemNames = new()
    {
        [0xBA] = ";",
        [0xBB] = "=",
        [0xBC] = ",",
        [0xBD] = "-",
        [0xBE] = ".",
        [0xBF] = "/",
        [0xC0] = "`",
        [0xDB] = "[",
        [0xDC] = "\\",
        [0xDD] = "]",
        [0xDE] = "'",
        [0xE2] = "\\",
    };

    public static bool IsExtendedKey(int vk) => vk is
        0x21 or 0x22 or 0x23 or 0x24 or
        0x25 or 0x26 or 0x27 or 0x28 or
        0x2D or 0x2E or 0x6F;

    public static string Format(KeyCombination combo, IKeyboardLayoutProvider? layout = null)
    {
        var parts = new List<string>(4);
        if (combo.HasControl) parts.Add("Ctrl");
        if (combo.HasAlt) parts.Add("Alt");
        if (combo.HasShift) parts.Add("Shift");
        parts.Add(FormatKeyName(combo.VirtualKey, layout));
        return string.Join(" + ", parts);
    }

    public static string FormatKeyName(int vk, IKeyboardLayoutProvider? layout = null)
    {
        if (vk == KeyCombination.VkMButton)
            return Strings.Get("Key.MouseMiddle");

        if (vk == KeyCombination.VkXButton1)
            return Strings.Get("Key.MouseBack");

        if (vk == KeyCombination.VkXButton2)
            return Strings.Get("Key.MouseForward");

        if (vk is >= 0x30 and <= 0x39)
            return ((char)vk).ToString();

        if (vk is >= 0x41 and <= 0x5A)
            return ((char)vk).ToString();

        if (vk is >= 0x70 and <= 0x7B)
            return $"F{vk - 0x6F}";

        if (vk is >= 0x60 and <= 0x69)
            return $"Num {vk - 0x60}";

        if (SpecialKeyNames.TryGetValue(vk, out var special))
            return special;

        if (layout is not null)
        {
            var mappedChar = layout.MapVirtualKeyToChar(vk);
            if (mappedChar.HasValue && !char.IsControl(mappedChar.Value) && !char.IsWhiteSpace(mappedChar.Value))
                return char.ToUpperInvariant(mappedChar.Value).ToString();
        }

        if (FallbackOemNames.TryGetValue(vk, out var oem))
            return oem;

        if (layout is not null)
        {
            var scanName = layout.GetKeyNameFromScanCode(vk, IsExtendedKey(vk));
            if (!string.IsNullOrWhiteSpace(scanName))
                return scanName.Trim();
        }

        return $"VK_0x{vk:X2}";
    }
}
