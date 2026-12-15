using WinHotKey.Core;

namespace WinHotKey.Native;

public interface INativeHotkeyApi : IDisposable
{
    event Action<int>? HotkeyMessageReceived;
    event Action? VolumeDeviceChanged;
    event Action? SystemResumedOrUnlocked;

    bool RegisterHotKey(int id, uint fsModifiers, uint vk, out int win32Error);
    bool UnregisterHotKey(int id);
}

public sealed class Win32KeyboardLayoutProvider : IKeyboardLayoutProvider
{
    public static readonly Win32KeyboardLayoutProvider Instance = new();

    public char? MapVirtualKeyToChar(int virtualKey)
    {
        var layout = NativeMethods.GetKeyboardLayout(0);
        var mapped = NativeMethods.MapVirtualKeyExW((uint)virtualKey, NativeMethods.MAPVK_VK_TO_CHAR, layout);
        var ch = (char)(mapped & 0xFFFF);
        return ch == '\0' ? null : ch;
    }

    public string? GetKeyNameFromScanCode(int virtualKey, bool isExtended)
    {
        var layout = NativeMethods.GetKeyboardLayout(0);
        var scanCode = NativeMethods.MapVirtualKeyExW((uint)virtualKey, NativeMethods.MAPVK_VK_TO_VSC, layout);
        if (scanCode == 0)
            return null;

        var lParam = (int)(scanCode << 16);
        if (isExtended)
            lParam |= 0x01000000;

        var buf = new char[64];
        var len = NativeMethods.GetKeyNameTextW(lParam, buf, buf.Length);
        return len > 0 ? new string(buf, 0, len) : null;
    }
}
