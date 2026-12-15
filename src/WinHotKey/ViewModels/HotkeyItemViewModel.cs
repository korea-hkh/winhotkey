using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using WinHotKey.Core;
using WinHotKey.Core.Config;
using WinHotKey.Core.Localization;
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
    public bool IsClickType => Model.IsClickType;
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
    [NotifyPropertyChangedFor(nameof(ShowItemSubtitle))]
    [NotifyPropertyChangedFor(nameof(ItemSubtitle))]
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

    // v1.3: 녹화 중 창 바깥 마우스 측면 버튼 시도 경고 (IsConflict와 분리해 ⚠/재시도 오노출 방지)
    [ObservableProperty]
    private bool _isOutsideMouseWarning;

    private DispatcherTimer? _outsideMouseWarningTimer;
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
    public bool ShowItemSubtitle => (IsUrlType || IsClickType) && !HasPathWarning;

    public string ItemSubtitle
    {
        get
        {
            if (IsUrlType)
                return TargetPath;
            if (IsClickType && ClickTargetSpec.TryParse(TargetPath, out var spec, out _))
                return spec.FormatSubtitle();
            return string.Empty;
        }
    }

    public string NameAreaTooltip => IsUrlType
        ? Strings.Format("Item.Tooltip.Url", TargetPath)
        : IsClickType
            ? Strings.Format("Item.Tooltip.Click", ItemSubtitle)
            : Strings.Format("Item.Tooltip.Launch", TargetPath);

    public string PathWarningText
    {
        get
        {
            if (!IsSupportedType)
                return Strings.Format("Item.Warning.Unsupported", Model.Type);
            if (IsPathMissing)
                return IsClickType
                    ? Strings.Get("Item.Warning.MissingClick")
                    : IsUrlType
                        ? Strings.Get("Item.Warning.MissingUrl")
                        : IsAppType ? Strings.Get("Item.Warning.MissingApp") : Strings.Get("Item.Warning.MissingFolder");
            if (IsPathOffline)
                return Strings.Get("Item.Warning.Offline");
            return string.Empty;
        }
    }

    public string FolderIconGlyph
    {
        get
        {
            if (IsPathMissing) return "\uE7BA";
            if (IsPathOffline) return "\uE753";
            if (IsClickType) return "\uE81D";
            if (IsUrlType) return "\uE774";
            return IsAppType ? "\uE74C" : "\uE8B7";
        }
    }

    public string ShortcutDisplayText
    {
        get
        {
            if (IsRecording)
                return string.IsNullOrWhiteSpace(RecordingPreviewText)
                    ? Strings.Get("Recorder.PressKeys")
                    : RecordingPreviewText;

            var combo = Model.ToKeyCombination();
            return combo is null
                ? Strings.Get("Recorder.NoHotkey")
                : KeyFormatter.Format(combo, Win32KeyboardLayoutProvider.Instance);
        }
    }

    public string ShortcutTooltip
    {
        get
        {
            if (!IsSupportedType)
                return Strings.Get("Recorder.Tooltip.Unsupported");
            if (IsConflict)
            {
                var isMouse = Model.ToKeyCombination()?.IsMouseButton == true;
                return Strings.Get(isMouse ? "Recorder.Tooltip.MouseConflict" : "Recorder.Tooltip.Conflict");
            }
            if (IsNoHotkey)
                return Strings.Get("Recorder.Tooltip.NoHotkey");
            return Strings.Get("Recorder.Tooltip.Assigned");
        }
    }

    public string AutomationItemName =>
        Strings.Format("Item.AutomationFormat", Name, ShortcutDisplayText) +
        (HasPathWarning ? $", {PathWarningText}" : string.Empty);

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
        OnPropertyChanged(nameof(ItemSubtitle));
        OnPropertyChanged(nameof(NameAreaTooltip));
        OnPropertyChanged(nameof(AutomationItemName));
    }

    public void ShowOutsideMouseWarning()
    {
        IsOutsideMouseWarning = true;
        if (_outsideMouseWarningTimer is null)
        {
            _outsideMouseWarningTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _outsideMouseWarningTimer.Tick += (_, _) => DismissOutsideMouseWarning();
        }
        _outsideMouseWarningTimer.Stop();
        _outsideMouseWarningTimer.Start();
    }

    public void DismissOutsideMouseWarning()
    {
        _outsideMouseWarningTimer?.Stop();
        if (IsOutsideMouseWarning)
            IsOutsideMouseWarning = false;
    }

    public void RefreshShortcutDisplay()
    {
        OnPropertyChanged(nameof(ShortcutDisplayText));
        OnPropertyChanged(nameof(ShortcutTooltip));
        OnPropertyChanged(nameof(AutomationItemName));
    }

    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(ItemSubtitle));
        OnPropertyChanged(nameof(NameAreaTooltip));
        OnPropertyChanged(nameof(PathWarningText));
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
