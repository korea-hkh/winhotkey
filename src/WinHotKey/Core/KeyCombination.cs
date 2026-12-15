namespace WinHotKey.Core;

[Flags]
public enum HotkeyModifier
{
    None = 0,
    Control = 1 << 0,
    Alt = 1 << 1,
    Shift = 1 << 2,
}

public sealed record KeyCombination(HotkeyModifier Modifiers, int VirtualKey)
{
    public const int VkLButton = 0x01;
    public const int VkRButton = 0x02;
    public const int VkMButton = 0x04;
    public const int VkXButton1 = 0x05;
    public const int VkXButton2 = 0x06;

    public bool HasControl => (Modifiers & HotkeyModifier.Control) != 0;
    public bool HasAlt => (Modifiers & HotkeyModifier.Alt) != 0;
    public bool HasShift => (Modifiers & HotkeyModifier.Shift) != 0;
    public bool IsMouseButton => IsMouseButtonVk(VirtualKey);

    public static bool IsMouseButtonVk(int virtualKey) =>
        virtualKey is VkMButton or VkXButton1 or VkXButton2;

    public string[] ToModifierNames()
    {
        var list = new List<string>(3);
        if (HasControl) list.Add("Control");
        if (HasAlt) list.Add("Alt");
        if (HasShift) list.Add("Shift");
        return list.ToArray();
    }

    public static HotkeyModifier ParseModifiers(IEnumerable<string>? names)
    {
        if (names is null) return HotkeyModifier.None;
        var result = HotkeyModifier.None;
        foreach (var name in names)
        {
            if (string.Equals(name, "Control", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "Ctrl", StringComparison.OrdinalIgnoreCase))
                result |= HotkeyModifier.Control;
            else if (string.Equals(name, "Alt", StringComparison.OrdinalIgnoreCase))
                result |= HotkeyModifier.Alt;
            else if (string.Equals(name, "Shift", StringComparison.OrdinalIgnoreCase))
                result |= HotkeyModifier.Shift;
        }
        return result;
    }

    public static bool ContainsUnsupportedWinModifier(IEnumerable<string>? names)
    {
        if (names is null) return false;
        foreach (var name in names)
        {
            if (string.Equals(name, "Windows", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "Win", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
