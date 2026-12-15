using System.Text.Json;
using System.Text.Json.Serialization;
using WinHotKey.Core.Localization;

namespace WinHotKey.Core.Config;

public sealed class AppConfig
{
    public const int CurrentSchemaVersion = 2;
    public const string CurrentMinAppVersion = "1.3.0";

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string? MinAppVersion { get; set; } = CurrentMinAppVersion;
    public AppSettings Settings { get; set; } = new();
    public List<HotkeyItemModel> Items { get; set; } = [];

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class AppSettings
{
    public bool StartAtLogin { get; set; }
    public string DefaultLaunchMode { get; set; } = "focusExisting";
    public bool ShowVisualFeedback { get; set; }
    public bool HasShownTrayHint { get; set; }
    public string Language { get; set; } = Strings.CodeKorean;
    public WindowBoundsDto? WindowBounds { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed record WindowBoundsDto(
    double Left,
    double Top,
    double Width,
    double Height);

public sealed class HotkeyItemModel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = "folder";
    public string TargetPath { get; set; } = string.Empty;
    public string? LaunchMode { get; set; }
    public KeyCombinationDto? Hotkey { get; set; }
    public bool Enabled { get; set; } = true;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public const string TypeFolder = "folder";
    public const string TypeApp = "app";
    public const string TypeUrl = "url";
    public const string TypeClick = "click";
    public const string AppsFolderPrefix = @"shell:AppsFolder\";

    [JsonIgnore]
    public bool IsFolderType =>
        string.Equals(Type, TypeFolder, StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsAppType =>
        string.Equals(Type, TypeApp, StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsUrlType =>
        string.Equals(Type, TypeUrl, StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsClickType =>
        string.Equals(Type, TypeClick, StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsSupportedType => IsFolderType || IsAppType || IsUrlType || IsClickType;

    [JsonIgnore]
    public bool IsSupportedFolderType => IsFolderType;

    [JsonIgnore]
    public bool IsAppsFolderTarget =>
        IsAppType && TargetPath.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase);

    public string? GetAppUserModelId() =>
        IsAppsFolderTarget ? TargetPath[AppsFolderPrefix.Length..] : null;

    public KeyCombination? ToKeyCombination()
    {
        if (Hotkey is null || Hotkey.VirtualKey <= 0)
            return null;

        if (KeyCombination.ContainsUnsupportedWinModifier(Hotkey.Modifiers))
            return null;

        var mods = KeyCombination.ParseModifiers(Hotkey.Modifiers);
        return new KeyCombination(mods, Hotkey.VirtualKey);
    }

    public void SetKeyCombination(KeyCombination? combo)
    {
        Hotkey = combo is null
            ? null
            : new KeyCombinationDto(combo.ToModifierNames(), combo.VirtualKey);
    }
}

public sealed record KeyCombinationDto(
    string[] Modifiers,
    int VirtualKey);
