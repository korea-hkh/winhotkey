using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using WinHotKey.Core;
using WinHotKey.Core.Config;
using WinHotKey.Native;

namespace WinHotKey.ViewModels;

public sealed partial class HotkeyItemViewModel : ObservableObject
{
    private readonly Action<HotkeyItemViewModel> _onEnabledChanged;

    public HotkeyItemModel Model { get; }

    public Guid Id => Model.Id;
    public bool IsFolderType => Model.IsFolderType;
    public bool IsAppType => Model.IsAppType;
    public bool IsUrlType => Model.IsUrlType;
    public bool IsSupportedType => Model.IsSupportedType;
    public bool IsSupportedFolderType => Model.IsSupportedFolderType;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private string _targetPath;

    [ObservableProperty]
    private bool _enabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConflict))]
    [NotifyPropertyChangedFor(nameof(IsNoHotkey))]
    [NotifyPropertyChangedFor(nameof(RowOpacity))]
    [NotifyPropertyChangedFor(nameof(ShortcutTooltip))]
    private HotkeyStatus _hotkeyStatus;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAppIcon))]
    [NotifyPropertyChangedFor(nameof(ShowGlyphIcon))]
    private ImageSource? _appIcon;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPathMissing))]
    [NotifyPropertyChangedFor(nameof(IsPathOffline))]
    [NotifyPropertyChangedFor(nameof(HasPathWarning))]
    [NotifyPropertyChangedFor(nameof(ShowUrlSubtitle))]
    [NotifyPropertyChangedFor(nameof(PathWarningText))]
    [NotifyPropertyChangedFor(nameof(FolderIconGlyph))]
    [NotifyPropertyChangedFor(nameof(ShowGlyphIcon))]
    private PathStatus _pathStatus = PathStatus.Checking;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShortcutDisplayText))]
    private bool _isRecording;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShortcutDisplayText))]
    private string? _recordingPreviewText;

    private bool _suppressEnabledCallback;

    public HotkeyItemViewModel(
        HotkeyItemModel model,
        Action<HotkeyItemViewModel> onEnabledChanged)
    {
        Model = model;
        _onEnabledChanged = onEnabledChanged;
        _name = string.IsNullOrWhiteSpace(model.Name)
            ? PathNormalizer.GetDefaultDisplayName(model.TargetPath)
            : model.Name;
        _targetPath = model.TargetPath;
        _enabled = model.Enabled;

        UpdateInitialHotkeyStatus();
    }

    public bool IsConflict => HotkeyStatus == HotkeyStatus.Conflict;
    public bool IsNoHotkey => HotkeyStatus == HotkeyStatus.NoHotkey;
    public double RowOpacity => !IsSupportedType || HotkeyStatus == HotkeyStatus.Disabled ? 0.52 : 1.0;

    public bool HasAppIcon => AppIcon is not null && !IsPathMissing;
    public bool ShowGlyphIcon => !HasAppIcon;

    public bool IsPathMissing => PathStatus == PathStatus.Missing;
    public bool IsPathOffline => PathStatus == PathStatus.Offline;
    public bool HasPathWarning => !IsSupportedType || IsPathMissing || IsPathOffline;
    public bool ShowUrlSubtitle => IsUrlType && !HasPathWarning;
    public string NameAreaTooltip => IsUrlType
        ? $"{TargetPath}\n(더블클릭하여 주소 수정)"
        : $"{TargetPath}\n(더블클릭하여 바로 실행)";

    public string PathWarningText
    {
        get
        {
            if (!IsSupportedType)
                return $"지원하지 않는 항목 형식입니다 ({Model.Type})";
            if (IsPathMissing)
                return IsUrlType ? "올바르지 않은 URL 주소" : IsAppType ? "응용프로그램을 찾을 수 없음" : "폴더를 찾을 수 없음";
            if (IsPathOffline)
                return "드라이브 연결 대기 중";
            return string.Empty;
        }
    }

    public string FolderIconGlyph
    {
        get
        {
            if (IsPathMissing) return "\uE7BA";
            if (IsPathOffline) return "\uE753";
            if (IsUrlType) return "\uE774";
            return IsAppType ? "\uE74C" : "\uE8B7";
        }
    }

    public string ShortcutDisplayText
    {
        get
        {
            if (IsRecording)
                return string.IsNullOrWhiteSpace(RecordingPreviewText) ? "키 입력 중..." : RecordingPreviewText;

            var combo = Model.ToKeyCombination();
            return combo is null
                ? "단축키 없음"
                : KeyFormatter.Format(combo, Win32KeyboardLayoutProvider.Instance);
        }
    }

    public string ShortcutTooltip
    {
        get
        {
            if (!IsSupportedType)
                return "지원하지 않는 형식입니다.";
            if (IsConflict)
                return "Windows 또는 다른 앱에서 이미 사용 중인 단축키입니다. 재시도하거나 다른 키를 지정해 주세요.";
            if (IsNoHotkey)
                return "클릭하여 단축키를 지정하세요.";
            return "클릭하여 단축키를 변경하거나 Backspace/Delete로 해제하세요.";
        }
    }

    public string AutomationItemName =>
        $"{Name}, 단축키 {ShortcutDisplayText}{(HasPathWarning ? $", {PathWarningText}" : string.Empty)}";

    partial void OnEnabledChanged(bool value)
    {
        Model.Enabled = value;
        if (!_suppressEnabledCallback)
            _onEnabledChanged(this);
    }

    public void SetEnabledSilent(bool value)
    {
        _suppressEnabledCallback = true;
        try
        {
            Enabled = value;
        }
        finally
        {
            _suppressEnabledCallback = false;
        }
    }

    public void UpdateNameAndPath(string newName, string newPath)
    {
        Model.Name = newName;
        Model.TargetPath = newPath;
        Name = newName;
        TargetPath = newPath;
        PathStatus = PathStatus.Checking;
        OnPropertyChanged(nameof(NameAreaTooltip));
        OnPropertyChanged(nameof(AutomationItemName));
    }

    public void RefreshShortcutDisplay()
    {
        OnPropertyChanged(nameof(ShortcutDisplayText));
        OnPropertyChanged(nameof(ShortcutTooltip));
        OnPropertyChanged(nameof(AutomationItemName));
    }

    private void UpdateInitialHotkeyStatus()
    {
        var combo = Model.ToKeyCombination();
        if (!IsSupportedType || !Enabled)
            HotkeyStatus = HotkeyStatus.Disabled;
        else if (combo is null)
            HotkeyStatus = HotkeyStatus.NoHotkey;
        else
            HotkeyStatus = HotkeyStatus.Active;
    }
}
