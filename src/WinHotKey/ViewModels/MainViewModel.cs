using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinHotKey.Core;
using WinHotKey.Core.Config;
using WinHotKey.Core.Localization;
using WinHotKey.Native;
using WinHotKey.Services;

namespace WinHotKey.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private const int RecordingTimeoutSeconds = 15;

    private readonly AppConfig _config;
    private readonly IGlobalHotkeyService _hotkeyService;
    private readonly LaunchCoordinator _launchCoordinator;
    private readonly PathHealthService _pathHealthService;
    private readonly ConfigService _configService;
    private readonly IStartupService _startupService;
    private readonly TrayIconService _trayService;
    private readonly InstalledAppsService _installedAppsService;
    private readonly OsdFeedbackService _osdService;
    private readonly IDropPathInspector _dropInspector;
    private readonly LoggingService _logger;
    private readonly RecordingSession _recordingSession = new();
    private readonly DispatcherTimer _recordingTimer;

    private readonly StorageMode _storageMode;
    private readonly ReadOnlyReasonKind _readOnlyKind;
    private readonly string? _readOnlyDetail;
    private readonly string? _newerSchemaMinAppVersion;
    private IReadOnlyList<InstalledAppInfo> _allInstalledApps = [];
    private readonly List<HotkeyItemViewModel> _selectedItems = [];
    private bool _suppressStartAtLoginCallback;
    private bool _suppressSettingCallbacks;
    private bool _isResettingSettings;
    private int _startupRefreshInFlight;
    private long _lastStartupRefreshTicks;
    private StartupNoticeKind _startupNoticeKind;
    private bool _hasStartupStatusInlineFeedback;
    private bool _disposed;

    public ObservableCollection<HotkeyItemViewModel> Items { get; } = [];
    public ObservableCollection<InstalledAppInfo> FilteredInstalledApps { get; } = [];

    [ObservableProperty]
    private string _appSearchQuery = string.Empty;

    [ObservableProperty]
    private bool _isLoadingInstalledApps;

    [ObservableProperty]
    private string _installedAppsStatusText = Strings.Get("AddPopup.StatusLoading");

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCommand))]
    private HotkeyItemViewModel? _selectedItem;

    [ObservableProperty]
    private bool _isUserPaused;

    [ObservableProperty]
    private bool _isRecordingBannerVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyPropertyChangedFor(nameof(CanToggleStartAtLogin))]
    [NotifyCanExecuteChangedFor(nameof(AddFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddAppFileCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddUrlCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportConfigCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixStartupMismatchCommand))]
    [NotifyCanExecuteChangedFor(nameof(ResetAllSettingsCommand))]
    private bool _isReadOnly;

    [ObservableProperty]
    private string? _readOnlyReason;

    [ObservableProperty]
    private string? _readOnlyBannerText;

    [ObservableProperty]
    private bool _isSaveFailing;

    [ObservableProperty]
    private string? _saveFailureMessage;

    [ObservableProperty]
    private bool _startAtLogin;

    [ObservableProperty]
    private bool _showVisualFeedback;

    [ObservableProperty]
    private bool _isStartupDisabledByTaskManager;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggleStartAtLogin))]
    private bool _isUpdatingStartAtLogin;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggleStartAtLogin))]
    private bool _isStartupPolicyLocked;

    [ObservableProperty]
    private string? _startupNoticeText;

    [ObservableProperty]
    private bool _hasStartupNotice;

    [ObservableProperty]
    private bool _showOpenStartupSettingsButton;

    [ObservableProperty]
    private bool _hasStartupPathMismatch;

    [ObservableProperty]
    private string? _startupMismatchPath;

    [ObservableProperty]
    private bool _showCloudSyncNotice;

    [ObservableProperty]
    private string? _inlineFeedback;

    [ObservableProperty]
    private bool _isInlineFeedbackError;

    [ObservableProperty]
    private string _storageModeBadge;

    [ObservableProperty]
    private string _activeCountSummary = Strings.Format("Summary.Active", 0);

    public bool CanEdit => !IsReadOnly;
    public bool CanToggleStartAtLogin => CanEdit && !IsUpdatingStartAtLogin && !IsStartupPolicyLocked;
    public bool IsRecordingActive => _recordingSession.State == RecordingState.Recording;
    public bool IsKorean => Strings.Instance.IsKorean;
    public bool IsEnglish => Strings.Instance.IsEnglish;
    public string AppVersionText => $"WinHotKey {AppVersionInfo.Current}";
    public LaunchMode EffectiveDefaultLaunchMode => LaunchMode.FocusExisting;

    public Func<string?>? BrowseFolderDialogHandler { get; set; }
    public Func<string?>? BrowseAppFileDialogHandler { get; set; }
    public Func<IEnumerable<HotkeyItemModel>, (string Name, string Url)?>? AddUrlDialogHandler { get; set; }
    public Func<string, string, string, string?, IEnumerable<HotkeyItemModel>, Guid, bool, (string Name, string Path, string? LaunchMode)?>? EditItemDialogHandler { get; set; }
    public Func<Task<PickedScreenPoint?>>? PickScreenPointHandler { get; set; }
    public Func<string, ClickTargetSpec, PickedScreenPoint?, bool, (string Name, ClickTargetSpec Spec)?>? EditClickItemDialogHandler { get; set; }
    public Func<string?>? ExportConfigDialogHandler { get; set; }
    public Func<string?>? ImportConfigDialogHandler { get; set; }
    public Func<ConfigImportMode?>? ChooseImportModeHandler { get; set; }
    public Func<string, bool>? ConfirmWarningDialogHandler { get; set; }
    public Func<IReadOnlyList<string>, bool>? ConfirmBatchDeleteHandler { get; set; }
    public Func<bool>? ConfirmResetSettingsHandler { get; set; }
    public Func<bool>? ConfirmOpenStartupSettingsHandler { get; set; }
    public Action? ResetWindowBoundsHandler { get; set; }
    public Action<IReadOnlyList<HotkeyItemViewModel>, HotkeyItemViewModel?>? SyncSelectionAfterReorderHandler { get; set; }
    public Action<HotkeyItemViewModel>? ScrollToItemHandler { get; set; }
    public Action<bool>? RecordingCaptureChangedHandler { get; set; }

    public MainViewModel(
        ConfigLoadInfo loadInfo,
        IGlobalHotkeyService hotkeyService,
        LaunchCoordinator launchCoordinator,
        PathHealthService pathHealthService,
        ConfigService configService,
        IStartupService startupService,
        TrayIconService trayService,
        InstalledAppsService installedAppsService,
        OsdFeedbackService osdService,
        IDropPathInspector dropInspector,
        LoggingService logger)
    {
        _config = loadInfo.Config;
        _hotkeyService = hotkeyService;
        _launchCoordinator = launchCoordinator;
        _pathHealthService = pathHealthService;
        _configService = configService;
        _startupService = startupService;
        _trayService = trayService;
        _installedAppsService = installedAppsService;
        _osdService = osdService;
        _dropInspector = dropInspector;
        _logger = logger;

        _storageMode = loadInfo.Mode;
        _readOnlyKind = loadInfo.ReadOnlyKind;
        _readOnlyDetail = loadInfo.ReadOnlyDetail;
        _newerSchemaMinAppVersion = loadInfo.NewerSchemaMinAppVersion;
        IsReadOnly = loadInfo.IsReadOnly;
        ReadOnlyReason = loadInfo.ReadOnlyReason;
        ReadOnlyBannerText = BuildReadOnlyBannerText();
        StorageModeBadge = GetStorageModeBadgeText();
        ShowCloudSyncNotice = loadInfo.IsInCloudSyncFolder;

        _suppressSettingCallbacks = true;
        try
        {
            ShowVisualFeedback = _config.Settings.ShowVisualFeedback;
        }
        finally
        {
            _suppressSettingCallbacks = false;
        }

        if (!string.IsNullOrWhiteSpace(loadInfo.RecoveryNotice))
            SetInlineFeedback(loadInfo.RecoveryNotice, isError: true);

        foreach (var model in _config.Items)
        {
            var vm = new HotkeyItemViewModel(model, OnItemEnabledToggled);
            Items.Add(vm);
            if (vm.IsAppType && !model.IsAppsFolderTarget)
                LoadFileIconAsync(vm);
        }

        _recordingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(RecordingTimeoutSeconds) };
        _recordingTimer.Tick += OnRecordingTimerTick;

        _pathHealthService.PathStatusUpdated += OnPathStatusUpdated;
        _configService.SaveStateChanged += OnConfigSaveStateChanged;
        _launchCoordinator.SlowLaunchDetected += OnSlowLaunchDetected;
        _launchCoordinator.LaunchSucceeded += OnLaunchSucceeded;
        _launchCoordinator.LaunchFailed += OnLaunchFailed;
        _installedAppsService.AppsCacheUpdated += OnInstalledAppsCacheUpdated;
        _hotkeyService.RecordingMouseCaptured += OnRecordingMouseCaptured;
        Strings.Instance.LanguageChanged += OnAppLanguageChanged;

        UpdateActiveCountSummary();
    }

    [RelayCommand]
    private void SetLanguage(string? languageCode)
    {
        var target = Strings.ParseLanguageCode(languageCode);
        var normalizedCode = Strings.ToCode(target);
        var changed = Strings.Instance.CurrentLanguage != target;

        if (changed)
            Strings.Instance.SetLanguage(target);

        if (!IsReadOnly)
        {
            _config.Settings.Language = normalizedCode;
            _configService.RequestSave(_config);
        }

        SetInlineFeedback(Strings.Get("Feedback.LanguageChanged"), isError: false);
    }

    private void OnAppLanguageChanged(AppLanguage _)
    {
        OnPropertyChanged(nameof(IsKorean));
        OnPropertyChanged(nameof(IsEnglish));
        StorageModeBadge = GetStorageModeBadgeText();
        ReadOnlyBannerText = BuildReadOnlyBannerText();
        ReadOnlyReason = ReadOnlyBannerText;
        UpdateStartupNoticeText();
        UpdateActiveCountSummary();
        RebuildFilteredInstalledApps();
        _trayService.RefreshLocalization();

        foreach (var item in Items)
            item.RefreshLocalization();
    }

    private string? BuildReadOnlyBannerText()
    {
        if (!IsReadOnly)
            return null;

        if (_readOnlyKind != ReadOnlyReasonKind.None)
        {
            return ConfigService.FormatReadOnlyBannerText(
                _readOnlyKind,
                _readOnlyDetail,
                _newerSchemaMinAppVersion,
                Strings.Instance.CurrentLanguage);
        }

        return ReadOnlyReason;
    }

    private string GetStorageModeBadgeText() => _storageMode switch
    {
        StorageMode.Portable => Strings.Get("Storage.Portable"),
        StorageMode.Store => Strings.Get("Storage.Store"),
        _ => Strings.Get("Storage.Standard"),
    };

    partial void OnAppSearchQueryChanged(string value)
    {
        RebuildFilteredInstalledApps();
    }

    public async Task LoadInstalledAppsAsync(bool forceRefresh = false)
    {
        var wasAlreadyLoading = IsLoadingInstalledApps;
        if (!wasAlreadyLoading)
        {
            IsLoadingInstalledApps = true;
            InstalledAppsStatusText = Strings.Get("AddPopup.Searching");
        }

        try
        {
            var apps = await _installedAppsService.GetInstalledAppsAsync(forceRefresh);
            _allInstalledApps = apps;
            RebuildFilteredInstalledApps();
            HydrateRegisteredAppIcons();
        }
        finally
        {
            if (!wasAlreadyLoading)
                IsLoadingInstalledApps = false;
        }
    }

    [RelayCommand]
    private async Task RefreshInstalledAppsAsync()
    {
        await LoadInstalledAppsAsync(forceRefresh: true);
    }

    public void AddInstalledApp(InstalledAppInfo app)
    {
        if (IsReadOnly) return;

        CancelActiveRecordingIfAny();

        var existing = Items.FirstOrDefault(x =>
            x.IsAppType && string.Equals(x.TargetPath, app.TargetPath, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            SelectedItem = existing;
            ScrollToItemHandler?.Invoke(existing);
            SetInlineFeedback(Strings.Format("Feedback.AppDuplicate", existing.Name), isError: true);
            return;
        }

        var model = new HotkeyItemModel
        {
            Id = Guid.NewGuid(),
            Name = app.Name,
            Type = HotkeyItemModel.TypeApp,
            TargetPath = app.TargetPath,
            Enabled = true,
        };
        _config.Items.Add(model);

        var vm = new HotkeyItemViewModel(model, OnItemEnabledToggled)
        {
            AppIcon = app.Icon,
            PathStatus = PathStatus.Ok,
        };
        Items.Add(vm);
        SelectedItem = vm;
        ScrollToItemHandler?.Invoke(vm);

        _configService.RequestSave(_config);
        UpdateActiveCountSummary();
        SetInlineFeedback(Strings.Format("Feedback.AppAdded", vm.Name), isError: false);
    }

    private void RebuildFilteredInstalledApps()
    {
        FilteredInstalledApps.Clear();
        foreach (var app in _allInstalledApps)
        {
            if (AppSearchMatcher.IsMatch(app.Name, AppSearchQuery))
                FilteredInstalledApps.Add(app);
        }

        if (_allInstalledApps.Count == 0)
        {
            InstalledAppsStatusText = Strings.Get("AddPopup.StatusNone");
        }
        else if (string.IsNullOrWhiteSpace(AppSearchQuery))
        {
            InstalledAppsStatusText = Strings.Format("AddPopup.StatusTotal", _allInstalledApps.Count);
        }
        else
        {
            InstalledAppsStatusText = Strings.Format("AddPopup.StatusFiltered", FilteredInstalledApps.Count, _allInstalledApps.Count);
        }
    }

    private void HydrateRegisteredAppIcons()
    {
        foreach (var item in Items)
        {
            if (!item.IsAppType) continue;
            if (item.Model.IsAppsFolderTarget)
            {
                var info = _installedAppsService.FindByTargetPath(item.TargetPath);
                if (info?.Icon is not null)
                    item.AppIcon = info.Icon;
            }
            else if (item.AppIcon is null)
            {
                LoadFileIconAsync(item);
            }
        }
    }

    private void LoadFileIconAsync(HotkeyItemViewModel item)
    {
        var expanded = PathNormalizer.Expand(item.TargetPath);
        _ = Task.Run(() => InstalledAppsService.ExtractAssociatedFileIcon(expanded))
            .ContinueWith(
                t =>
                {
                    if (t.Status == TaskStatus.RanToCompletion && t.Result is not null)
                        Application.Current?.Dispatcher.BeginInvoke(() => item.AppIcon = t.Result);
                },
                TaskScheduler.Default);
    }

    private void OnInstalledAppsCacheUpdated()
    {
        Application.Current?.Dispatcher.BeginInvoke(HydrateRegisteredAppIcons);
    }

    public IReadOnlyList<HotkeyItemModel> GetModelSnapshot() => _config.Items.ToList();

    public void ApplyAllHotkeysAndUpdateStatus()
    {
        var desired = BuildDesiredMap();
        var failed = _hotkeyService.ApplyAll(desired);
        UpdateItemStatusesAfterApply(failed);
    }

    public void ApplyStartupReconciliation(StartupStatusSnapshot snapshot)
    {
        _suppressStartAtLoginCallback = true;
        try
        {
            StartAtLogin = snapshot.IsEnabledInOs;
        }
        finally
        {
            _suppressStartAtLoginCallback = false;
        }

        ApplyStartupNoticeFields(
            snapshot.IsDisabledByTaskManager,
            snapshot.NoticeKind,
            snapshot.ShowOpenSettingsButton,
            snapshot.IsPolicyLocked);

        if (_startupService.IsStoreManaged)
        {
            HasStartupPathMismatch = false;
            StartupMismatchPath = null;
        }
        else
        {
            HasStartupPathMismatch = snapshot.ActionTaken == StartupReconcileAction.ShowMismatchBanner;
            StartupMismatchPath = snapshot.MismatchedRegisteredPath;
        }
    }

    public Task RefreshStartupStateAsync(bool force = false)
    {
        if (_disposed || IsUpdatingStartAtLogin || _isResettingSettings)
            return Task.CompletedTask;

        var now = Environment.TickCount64;
        if (!force && (now - _lastStartupRefreshTicks) < 500)
            return Task.CompletedTask;

        if (Interlocked.CompareExchange(ref _startupRefreshInFlight, 1, 0) != 0)
            return Task.CompletedTask;

        _lastStartupRefreshTicks = now;
        var dispatcher = Application.Current?.Dispatcher;

        return Task.Run(async () =>
        {
            try
            {
                var snapshot = await _startupService.RefreshStatusAsync().ConfigureAwait(false);
                void ApplyOnUi()
                {
                    if (_disposed || IsUpdatingStartAtLogin || _isResettingSettings)
                        return;

                    if (_startupService.IsStoreManaged)
                    {
                        ApplyStartupReconciliation(snapshot);
                        if (!IsReadOnly && _config.Settings.StartAtLogin != snapshot.IsEnabledInOs)
                        {
                            _config.Settings.StartAtLogin = snapshot.IsEnabledInOs;
                            _configService.RequestSave(_config);
                        }
                    }
                    else
                    {
                        ApplyStartupNoticeFields(
                            snapshot.IsDisabledByTaskManager,
                            snapshot.NoticeKind,
                            snapshot.ShowOpenSettingsButton,
                            snapshot.IsPolicyLocked);
                    }
                }

                if (dispatcher is not null)
                    _ = dispatcher.BeginInvoke(ApplyOnUi);
                else
                    ApplyOnUi();
            }
            catch (Exception ex)
            {
                _logger.Warn("startup.refresh_failed", $"ex=\"{ex.Message}\"");
            }
            finally
            {
                Interlocked.Exchange(ref _startupRefreshInFlight, 0);
            }
        });
    }

    public void OnWindowActivated()
    {
        _ = RefreshStartupStateAsync();
        _pathHealthService.CheckAllOnWindowActivated(_config.Items);
    }

    private void ApplyStartupNoticeFields(
        bool isDisabledByTaskManager,
        StartupNoticeKind noticeKind,
        bool showOpenSettingsButton,
        bool isPolicyLocked)
    {
        IsStartupDisabledByTaskManager = isDisabledByTaskManager;
        _startupNoticeKind = noticeKind;
        ShowOpenStartupSettingsButton = showOpenSettingsButton;
        IsStartupPolicyLocked = isPolicyLocked;
        UpdateStartupNoticeText();

        if (noticeKind == StartupNoticeKind.None && _hasStartupStatusInlineFeedback)
        {
            ClearInlineFeedback();
        }
    }

    private void UpdateStartupNoticeText()
    {
        StartupNoticeText = _startupNoticeKind switch
        {
            StartupNoticeKind.DisabledByTaskManager => Strings.Get("Startup.DisabledByTaskManager"),
            StartupNoticeKind.DisabledByUserInSettings => Strings.Get("Startup.DisabledByUserInSettings"),
            StartupNoticeKind.DisabledByPolicy => Strings.Get("Startup.DisabledByPolicy"),
            StartupNoticeKind.EnabledByPolicy => Strings.Get("Startup.EnabledByPolicy"),
            _ => null,
        };
        HasStartupNotice = !string.IsNullOrWhiteSpace(StartupNoticeText);
    }

    public void TogglePause()
    {
        if (IsUserPaused)
        {
            IsUserPaused = false;
            _trayService.SetPaused(false);
            var failed = _hotkeyService.Resume(SuspendReason.UserPause);
            UpdateItemStatusesAfterApply(failed);

            if (failed.Count > 0)
            {
                _trayService.ShowBalloon(
                    "WinHotKey",
                    Strings.Format("Tray.Balloon.ResumeConflicts", failed.Count),
                    isWarning: true);
            }
        }
        else
        {
            IsUserPaused = true;
            _hotkeyService.Suspend(SuspendReason.UserPause);
            _trayService.SetPaused(true);
            UpdateActiveCountSummary();
        }
    }

    public void HandleHotkeyTriggered(Guid itemId, long triggerTimestamp)
    {
        var vm = Items.FirstOrDefault(x => x.Id == itemId);
        if (vm is null || !vm.Enabled || !vm.IsSupportedType)
            return;

        _launchCoordinator.Launch(vm.Model, triggerTimestamp);
    }

    public void HandleQuickOpen(HotkeyItemModel item)
    {
        _launchCoordinator.Launch(item);
    }

    public bool MarkTrayHintShownIfNeeded()
    {
        if (_config.Settings.HasShownTrayHint)
            return false;

        _config.Settings.HasShownTrayHint = true;
        _configService.RequestSave(_config);
        return true;
    }

    public WindowBoundsDto? GetSavedWindowBounds() => _config.Settings.WindowBounds;

    public void SaveWindowBounds(WindowBoundsDto bounds)
    {
        if (IsReadOnly) return;
        if (_config.Settings.WindowBounds is { } cur &&
            Math.Abs(cur.Left - bounds.Left) < 1 &&
            Math.Abs(cur.Top - bounds.Top) < 1 &&
            Math.Abs(cur.Width - bounds.Width) < 1 &&
            Math.Abs(cur.Height - bounds.Height) < 1)
        {
            return;
        }

        _config.Settings.WindowBounds = bounds;
        _configService.RequestSave(_config);
    }

    partial void OnShowVisualFeedbackChanged(bool value)
    {
        if (_suppressSettingCallbacks || IsReadOnly) return;

        _config.Settings.ShowVisualFeedback = value;
        _configService.RequestSave(_config);
    }

    partial void OnStartAtLoginChanged(bool value)
    {
        if (_suppressStartAtLoginCallback) return;

        if (IsReadOnly || IsStartupPolicyLocked || IsUpdatingStartAtLogin)
        {
            _suppressStartAtLoginCallback = true;
            try
            {
                StartAtLogin = !value;
            }
            finally
            {
                _suppressStartAtLoginCallback = false;
            }
            return;
        }

        _ = ToggleStartAtLoginAsync(value);
    }

    private async Task ToggleStartAtLoginAsync(bool requestedValue)
    {
        IsUpdatingStartAtLogin = true;
        try
        {
            var result = await _startupService.SetEnabledAsync(requestedValue);
            if (_disposed) return;

            _suppressStartAtLoginCallback = true;
            try
            {
                StartAtLogin = result.EffectiveEnabled;
            }
            finally
            {
                _suppressStartAtLoginCallback = false;
            }

            _config.Settings.StartAtLogin = result.EffectiveEnabled;
            HasStartupPathMismatch = false;
            StartupMismatchPath = null;
            ApplyStartupNoticeFields(
                isDisabledByTaskManager: result.NoticeKind != StartupNoticeKind.None,
                noticeKind: result.NoticeKind,
                showOpenSettingsButton: result.ShowOpenSettingsButton,
                isPolicyLocked: result.IsPolicyLocked);

            _configService.RequestSave(_config);

            if (result.WasBlockedByUserOrPolicy)
            {
                if (result.NoticeKind == StartupNoticeKind.DisabledByUserInSettings)
                {
                    var shouldOpen = ConfirmOpenStartupSettingsHandler?.Invoke() ?? true;
                    if (shouldOpen)
                    {
                        OpenStartupSettings();
                        SetStartupInlineFeedback(Strings.Get("Feedback.StartupDisabledByUser"), isError: false);
                    }
                }
                else
                {
                    SetStartupInlineFeedback(Strings.Get("Feedback.StartupDisabledByPolicy"), isError: true);
                }
            }
            else if (result.EffectiveEnabled && ShowCloudSyncNotice)
            {
                SetInlineFeedback(Strings.Get("Feedback.StartupCloudWarning"), isError: false);
            }
        }
        catch (Exception ex)
        {
            _logger.Warn("startup.toggle_failed", $"ex=\"{ex.Message}\"");
            if (!_disposed)
            {
                _suppressStartAtLoginCallback = true;
                try
                {
                    StartAtLogin = !requestedValue;
                }
                finally
                {
                    _suppressStartAtLoginCallback = false;
                }
                SetInlineFeedback(Strings.Format("Feedback.StartupToggleFailed", ex.Message), isError: true);
            }
        }
        finally
        {
            IsUpdatingStartAtLogin = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void AddFolder()
    {
        CancelActiveRecordingIfAny();
        var selectedPath = BrowseFolderDialogHandler?.Invoke();
        if (string.IsNullOrWhiteSpace(selectedPath))
            return;

        AddOrHighlightFolder(selectedPath);
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void AddAppFile()
    {
        CancelActiveRecordingIfAny();
        var selectedFile = BrowseAppFileDialogHandler?.Invoke();
        if (string.IsNullOrWhiteSpace(selectedFile))
            return;

        AddOrHighlightAppFile(selectedFile);
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void AddUrl()
    {
        CancelActiveRecordingIfAny();
        var result = AddUrlDialogHandler?.Invoke(_config.Items);
        if (result is null)
            return;

        AddOrHighlightUrl(result.Value.Url, result.Value.Name);
    }

    public void UpdateSelectedItems(IEnumerable<HotkeyItemViewModel> selected)
    {
        _selectedItems.Clear();
        foreach (var item in selected)
        {
            if (Items.Contains(item) && !_selectedItems.Contains(item))
                _selectedItems.Add(item);
        }

        RemoveSelectedCommand.NotifyCanExecuteChanged();
    }

    public bool ReorderItems(IReadOnlyList<Guid> movingIds, int insertBeforeIndex)
    {
        if (IsReadOnly || IsRecordingActive || Items.Count <= 1 || movingIds.Count == 0)
            return false;

        var idSet = movingIds.ToHashSet();
        var selectedIndices = new List<int>();
        var selectedTargets = new List<HotkeyItemViewModel>();
        for (var i = 0; i < Items.Count; i++)
        {
            if (idSet.Contains(Items[i].Id))
            {
                selectedIndices.Add(i);
                selectedTargets.Add(Items[i]);
            }
        }

        var result = ListOrderHelper.MoveItems(Items, selectedIndices, insertBeforeIndex);
        if (!result.Changed)
            return false;

        ApplyReorderedItemsInPlace(result.Items, selectedTargets, focusTarget: selectedTargets[0]);
        return true;
    }

    public bool MoveSelectedItemsByStep(int stepDelta)
    {
        if (IsReadOnly || IsRecordingActive || Items.Count <= 1 || stepDelta == 0)
            return false;

        var targets = GetOrderedEffectiveSelection();
        if (targets.Count == 0)
            return false;

        var targetSet = targets.ToHashSet();
        var selectedIndices = new List<int>(targets.Count);
        for (var i = 0; i < Items.Count; i++)
        {
            if (targetSet.Contains(Items[i]))
                selectedIndices.Add(i);
        }

        var result = ListOrderHelper.MoveByStep(Items, selectedIndices, stepDelta);
        if (!result.Changed)
            return false;

        var focusTarget = stepDelta < 0 ? targets[0] : targets[^1];
        ApplyReorderedItemsInPlace(result.Items, targets, focusTarget);
        return true;
    }

    private void ApplyReorderedItemsInPlace(
        IReadOnlyList<HotkeyItemViewModel> reordered,
        IReadOnlyList<HotkeyItemViewModel> selectedTargets,
        HotkeyItemViewModel? focusTarget)
    {
        for (var targetIdx = 0; targetIdx < reordered.Count; targetIdx++)
        {
            var desiredItem = reordered[targetIdx];
            var currentIdx = Items.IndexOf(desiredItem);
            if (currentIdx >= 0 && currentIdx != targetIdx)
                Items.Move(currentIdx, targetIdx);
        }

        _config.Items.Clear();
        foreach (var vm in Items)
            _config.Items.Add(vm.Model);

        _selectedItems.Clear();
        foreach (var item in Items)
        {
            if (selectedTargets.Contains(item))
                _selectedItems.Add(item);
        }

        SelectedItem = focusTarget is not null && Items.Contains(focusTarget)
            ? focusTarget
            : _selectedItems.FirstOrDefault();

        SyncSelectionAfterReorderHandler?.Invoke(_selectedItems.ToList(), SelectedItem);
        _configService.RequestSave(_config);
    }

    private List<HotkeyItemViewModel> GetOrderedEffectiveSelection()
    {
        if (_selectedItems.Count > 0)
        {
            var set = _selectedItems.ToHashSet();
            return Items.Where(set.Contains).ToList();
        }

        if (SelectedItem is not null && Items.Contains(SelectedItem))
            return [SelectedItem];

        return [];
    }

    [RelayCommand(CanExecute = nameof(CanRemoveSelected))]
    private void RemoveSelected()
    {
        if (IsReadOnly) return;

        var targets = GetOrderedEffectiveSelection();
        if (targets.Count == 0) return;

        CancelActiveRecordingIfAny();

        if (targets.Count >= 2)
        {
            var names = targets.Select(t => t.Name).ToList();
            if (ConfirmBatchDeleteHandler is null || !ConfirmBatchDeleteHandler(names))
                return;
        }

        var firstRemovedIndex = Items.IndexOf(targets[0]);
        foreach (var target in targets)
        {
            target.DismissOutsideMouseWarning();
            Items.Remove(target);
            _config.Items.Remove(target.Model);
        }

        _selectedItems.Clear();
        if (Items.Count > 0)
        {
            var next = Items[Math.Min(Math.Max(0, firstRemovedIndex), Items.Count - 1)];
            SelectedItem = next;
            _selectedItems.Add(next);
            SyncSelectionAfterReorderHandler?.Invoke([next], next);
        }
        else
        {
            SelectedItem = null;
        }

        RemoveSelectedCommand.NotifyCanExecuteChanged();
        ApplyAllHotkeysAndUpdateStatus();
        _configService.RequestSave(_config);

        var feedback = targets.Count == 1
            ? Strings.Format("Feedback.ItemRemoved", targets[0].Name)
            : Strings.Format("Feedback.ItemsRemoved", targets.Count);
        SetInlineFeedback(feedback, isError: false);
    }

    private bool CanRemoveSelected() => CanEdit && (_selectedItems.Count > 0 || SelectedItem is not null);

    [RelayCommand]
    private void EditItem(HotkeyItemViewModel? item)
    {
        EditItemInternal(item, focusPathField: false);
    }

    public void SuspendHotkeysForPicker()
    {
        _hotkeyService.Suspend(SuspendReason.Picking);
    }

    public void ResumeHotkeysForPicker()
    {
        var failed = _hotkeyService.Resume(SuspendReason.Picking);
        if (!IsUserPaused)
            UpdateItemStatusesAfterApply(failed);
    }

    public async Task AddClickItemFlowAsync()
    {
        if (IsReadOnly) return;

        CancelActiveRecordingIfAny();
        if (PickScreenPointHandler is null || EditClickItemDialogHandler is null)
            return;

        var picked = await PickScreenPointHandler();
        if (picked is null)
        {
            SetInlineFeedback(Strings.Get("Feedback.ClickCancelled"), isError: false);
            return;
        }

        var initialSpec = new ClickTargetSpec(
            Mode: ClickCoordinateMode.Screen,
            X: picked.AbsoluteX,
            Y: picked.AbsoluteY,
            Button: ClickMouseButton.Left,
            RestoreCursor: true);

        var defaultName = initialSpec.GetDefaultDisplayName();
        var configured = EditClickItemDialogHandler(defaultName, initialSpec, picked, true);
        if (configured is null)
            return;

        var model = new HotkeyItemModel
        {
            Id = Guid.NewGuid(),
            Name = configured.Value.Name,
            Type = HotkeyItemModel.TypeClick,
            TargetPath = configured.Value.Spec.ToTargetString(),
            Enabled = true,
        };
        _config.Items.Add(model);

        var vm = new HotkeyItemViewModel(model, OnItemEnabledToggled);
        Items.Add(vm);
        SelectedItem = vm;
        ScrollToItemHandler?.Invoke(vm);

        _pathHealthService.Recheck(model);
        _configService.RequestSave(_config);
        UpdateActiveCountSummary();
        SetInlineFeedback(Strings.Format("Feedback.ClickAdded", vm.Name), isError: false);
    }

    public void HandleItemNameDoubleClick(HotkeyItemViewModel? item)
    {
        if (item is null || !item.IsSupportedType) return;

        if (item.IsUrlType || item.IsClickType)
        {
            EditItemInternal(item, focusPathField: true);
        }
        else
        {
            CancelActiveRecordingIfAny();
            HandleQuickOpen(item.Model);
        }
    }

    private void EditItemInternal(HotkeyItemViewModel? item, bool focusPathField)
    {
        if (item is null || IsReadOnly || !item.IsSupportedType) return;

        CancelActiveRecordingIfAny();

        if (item.IsClickType)
        {
            if (EditClickItemDialogHandler is null) return;
            var currentSpec = ClickTargetSpec.TryParse(item.TargetPath, out var parsed, out _)
                ? parsed
                : new ClickTargetSpec(ClickCoordinateMode.Screen, 0, 0);

            var editedClick = EditClickItemDialogHandler(item.Name, currentSpec, null, false);
            if (editedClick is null) return;

            item.UpdateNameAndPath(editedClick.Value.Name, editedClick.Value.Spec.ToTargetString());
            _pathHealthService.Recheck(item.Model);
            _configService.RequestSave(_config);
            SetInlineFeedback(Strings.Format("Feedback.ItemUpdated", item.Name), isError: false);
            return;
        }

        var edited = EditItemDialogHandler?.Invoke(
            item.Name,
            item.TargetPath,
            item.Model.Type,
            item.Model.LaunchMode,
            _config.Items,
            item.Id,
            focusPathField);
        if (edited is null) return;

        item.UpdateNameAndPath(edited.Value.Name, edited.Value.Path);
        item.Model.LaunchMode = edited.Value.LaunchMode;
        if (item.IsAppType)
        {
            if (item.Model.IsAppsFolderTarget)
                item.AppIcon = _installedAppsService.FindByTargetPath(item.TargetPath)?.Icon;
            else
                LoadFileIconAsync(item);
        }
        _pathHealthService.Recheck(item.Model);
        _configService.RequestSave(_config);
        SetInlineFeedback(Strings.Format("Feedback.ItemUpdated", item.Name), isError: false);
    }

    [RelayCommand]
    private void RetryConflict(HotkeyItemViewModel? item)
    {
        if (item is null) return;

        if (IsUserPaused)
        {
            SetInlineFeedback(Strings.Get("Feedback.RetryPaused"), isError: false);
            return;
        }

        ApplyAllHotkeysAndUpdateStatus();
        if (item.HotkeyStatus == HotkeyStatus.Active)
            SetInlineFeedback(Strings.Format("Feedback.RetrySuccess", item.Name), isError: false);
        else
        {
            var isMouse = item.Model.ToKeyCombination()?.IsMouseButton == true;
            SetInlineFeedback(
                Strings.Get(isMouse ? "Feedback.MouseHookInstallFailed" : "Feedback.RetryStillBusy"),
                isError: true);
        }
    }

    [RelayCommand]
    private void ResumeFromBanner()
    {
        if (IsUserPaused)
            TogglePause();
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void FixStartupMismatch()
    {
        if (IsReadOnly) return;

        try
        {
            _startupService.UpdateToCurrentPath();
            _config.Settings.StartAtLogin = true;
            HasStartupPathMismatch = false;
            StartupMismatchPath = null;
            _configService.RequestSave(_config);
            SetInlineFeedback(Strings.Get("Feedback.StartupMismatchFixed"), isError: false);
        }
        catch (Exception ex)
        {
            SetInlineFeedback(Strings.Format("Feedback.StartupMismatchFailed", ex.Message), isError: true);
        }
    }

    [RelayCommand]
    private void DismissCloudSyncNotice()
    {
        ShowCloudSyncNotice = false;
    }

    [RelayCommand]
    private void OpenStartupSettings()
    {
        CancelActiveRecordingIfAny();
        var dispatcher = Application.Current?.Dispatcher;
        const string uri = StartupTaskMapper.StartupSettingsUri;

        _ = Task.Run(() =>
        {
            try
            {
                _logger.Info("startup.open_settings", $"uri=\"{uri}\"");
                using var _ = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _logger.Warn("startup.open_settings_failed", $"ex=\"{ex.Message}\"");
                if (dispatcher is not null)
                {
                    _ = dispatcher.BeginInvoke(() =>
                    {
                        if (!_disposed)
                            SetInlineFeedback(Strings.Format("Feedback.OpenStartupSettingsFailed", ex.Message), isError: true);
                    });
                }
            }
        });
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void ResetAllSettings()
    {
        if (IsReadOnly || _isResettingSettings) return;

        CancelActiveRecordingIfAny();
        if (ConfirmResetSettingsHandler is null || !ConfirmResetSettingsHandler())
            return;

        _isResettingSettings = true;

        foreach (var item in Items)
            item.DismissOutsideMouseWarning();

        Items.Clear();
        _config.Items.Clear();
        _selectedItems.Clear();
        SelectedItem = null;
        RemoveSelectedCommand.NotifyCanExecuteChanged();

        if (IsUserPaused)
        {
            IsUserPaused = false;
            _trayService.SetPaused(false);
            _hotkeyService.Resume(SuspendReason.UserPause);
        }

        _suppressSettingCallbacks = true;
        try
        {
            _config.Settings.DefaultLaunchMode = ExplorerPathMatcher.ToConfigString(LaunchMode.FocusExisting);

            _config.Settings.ShowVisualFeedback = false;
            ShowVisualFeedback = false;

            // StartAtLogin 속성은 여기서 직접 대입하지 않음 (OnStartAtLoginChanged -> SetEnabled(false) 오호출로 타 설치본 Run 삭제 차단)
            _config.Settings.StartAtLogin = false;
            _config.Settings.WindowBounds = null;
            // Language (Q-8) 및 HasShownTrayHint 유지
        }
        finally
        {
            _suppressSettingCallbacks = false;
        }

        _config.SchemaVersion = AppConfig.CurrentSchemaVersion;
        _config.MinAppVersion = AppConfig.CurrentMinAppVersion;

        ResetWindowBoundsHandler?.Invoke();

        ApplyAllHotkeysAndUpdateStatus();
        IsSaveFailing = false;
        SaveFailureMessage = null;
        _configService.RequestSave(_config);
        SetInlineFeedback(Strings.Get("Feedback.ResetDone"), isError: false);
        _logger.Info("settings.reset", $"language={_config.Settings.Language}");

        var dispatcher = Application.Current?.Dispatcher;
        _ = Task.Run(async () =>
        {
            string? startupError = null;
            try
            {
                await _startupService.DisableIfOwnedByCurrentPathAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                startupError = ex.Message;
                _logger.Warn("startup.reset_failed", $"ex=\"{ex.Message}\"");
            }

            StartupStatusSnapshot? snapshot = null;
            try
            {
                snapshot = await _startupService.ReconcileAsync(false).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                startupError ??= ex.Message;
                _logger.Warn("startup.reconcile_after_reset_failed", $"ex=\"{ex.Message}\"");
            }

            return (snapshot, startupError);
        }).ContinueWith(
            t =>
            {
                void FinishOnUi()
                {
                    _isResettingSettings = false;
                    if (_disposed) return;

                    if (t.Status == TaskStatus.RanToCompletion)
                    {
                        if (t.Result.snapshot is { } snap)
                            ApplyStartupReconciliation(snap);

                        if (!string.IsNullOrWhiteSpace(t.Result.startupError))
                        {
                            SetInlineFeedback(
                                Strings.Format("Feedback.ResetDoneWithStartupWarning", t.Result.startupError),
                                isError: true);
                        }
                    }
                }

                if (dispatcher is not null)
                    dispatcher.BeginInvoke(FinishOnUi);
                else
                    FinishOnUi();
            },
            TaskScheduler.Default);
    }

    [RelayCommand]
    private void ExportConfig()
    {
        CancelActiveRecordingIfAny();
        var exportPath = ExportConfigDialogHandler?.Invoke();
        if (string.IsNullOrWhiteSpace(exportPath))
            return;

        try
        {
            var bytes = ConfigSerializer.SerializeToUtf8Bytes(_config);
            var writer = new AtomicFileWriter();
            writer.Write(exportPath, bytes);
            _logger.Info("config.exported", $"path=\"{exportPath}\" items={_config.Items.Count}");
            SetInlineFeedback(Strings.Format("Feedback.ExportSuccess", Path.GetFileName(exportPath)), isError: false);
        }
        catch (Exception ex)
        {
            _logger.Warn("config.export_failed", $"ex=\"{ex.Message}\"");
            SetInlineFeedback(Strings.Format("Feedback.ExportFailed", ex.Message), isError: true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void ImportConfig()
    {
        if (IsReadOnly) return;

        CancelActiveRecordingIfAny();
        var importPath = ImportConfigDialogHandler?.Invoke();
        if (string.IsNullOrWhiteSpace(importPath))
            return;

        try
        {
            var fileInfo = new FileInfo(importPath);
            if (!fileInfo.Exists)
            {
                SetInlineFeedback(Strings.Get("Feedback.ImportNotFound"), isError: true);
                return;
            }

            if (fileInfo.Length > 5 * 1024 * 1024)
            {
                SetInlineFeedback(Strings.Get("Feedback.ImportTooLarge"), isError: true);
                return;
            }

            var mode = Items.Count == 0
                ? ConfigImportMode.Replace
                : ChooseImportModeHandler?.Invoke();

            if (mode is null)
                return;

            var json = File.ReadAllText(importPath);
            var plan = ConfigImportPlanner.PlanImport(_config, json, mode.Value);
            if (!plan.Success || plan.ResultingConfig is null)
            {
                SetInlineFeedback(plan.ErrorMessage ?? Strings.Get("Feedback.ImportFailed"), isError: true);
                return;
            }

            ApplyImportedConfig(plan.ResultingConfig);

            var details = new List<string> { Strings.Format("Feedback.ImportAdded", plan.AddedCount) };
            if (plan.SkippedDuplicateCount > 0)
                details.Add(Strings.Format("Feedback.ImportSkippedDup", plan.SkippedDuplicateCount));
            if (plan.ClearedHotkeyCount > 0)
                details.Add(Strings.Format("Feedback.ImportClearedHotkeys", plan.ClearedHotkeyCount));
            if (plan.RejectedUnsafeCount > 0)
                details.Add(Strings.Format("Feedback.ImportRejectedUnsafe", plan.RejectedUnsafeCount));

            _logger.Info("config.imported", $"mode={mode} added={plan.AddedCount} skipped={plan.SkippedDuplicateCount} cleared={plan.ClearedHotkeyCount} rejected={plan.RejectedUnsafeCount}");
            SetInlineFeedback(string.Join(" · ", details) + ".", isError: false);
        }
        catch (Exception ex)
        {
            _logger.Warn("config.import_failed", $"ex=\"{ex.Message}\"");
            SetInlineFeedback(Strings.Format("Feedback.ImportFailedDetail", ex.Message), isError: true);
        }
    }

    private void ApplyImportedConfig(AppConfig imported)
    {
        _config.SchemaVersion = AppConfig.CurrentSchemaVersion;
        _config.MinAppVersion = AppConfig.CurrentMinAppVersion;
        _config.Settings.DefaultLaunchMode = imported.Settings.DefaultLaunchMode;
        _config.Settings.ShowVisualFeedback = imported.Settings.ShowVisualFeedback;
        _config.Settings.Language = Strings.NormalizeLanguageCode(imported.Settings.Language);
        Strings.Instance.SetLanguageCode(_config.Settings.Language);

        _suppressSettingCallbacks = true;
        try
        {
            ShowVisualFeedback = _config.Settings.ShowVisualFeedback;
        }
        finally
        {
            _suppressSettingCallbacks = false;
        }

        DismissAllOutsideMouseWarnings();
        _config.Items.Clear();
        _config.Items.AddRange(imported.Items);

        Items.Clear();
        _selectedItems.Clear();
        SelectedItem = null;
        foreach (var model in _config.Items)
        {
            var vm = new HotkeyItemViewModel(model, OnItemEnabledToggled);
            Items.Add(vm);
        }

        RemoveSelectedCommand.NotifyCanExecuteChanged();

        HydrateRegisteredAppIcons();
        if (_config.Items.Any(i => i.IsAppType) && !_installedAppsService.IsCacheLoaded)
            _ = _installedAppsService.GetInstalledAppsAsync();

        _pathHealthService.CheckAll(_config.Items);
        ApplyAllHotkeysAndUpdateStatus();
        _configService.RequestSave(_config);
    }

    public void HandleDroppedPaths(IEnumerable<string> droppedPaths)
    {
        if (IsReadOnly)
        {
            SetInlineFeedback(Strings.Get("Feedback.ReadOnlyDrop"), isError: true);
            return;
        }

        CancelActiveRecordingIfAny();
        var result = DropClassifier.Classify(droppedPaths, _config.Items, _dropInspector);

        HotkeyItemViewModel? firstAdded = null;
        foreach (var folder in result.FoldersToAdd)
        {
            var model = new HotkeyItemModel
            {
                Id = Guid.NewGuid(),
                Name = PathNormalizer.GetDefaultDisplayName(folder),
                Type = HotkeyItemModel.TypeFolder,
                TargetPath = folder,
                Enabled = true,
            };
            _config.Items.Add(model);
            var vm = new HotkeyItemViewModel(model, OnItemEnabledToggled);
            Items.Add(vm);
            firstAdded ??= vm;
            _pathHealthService.Recheck(model);
        }

        foreach (var appPath in result.AppsToAdd)
        {
            var model = new HotkeyItemModel
            {
                Id = Guid.NewGuid(),
                Name = Path.GetFileNameWithoutExtension(appPath),
                Type = HotkeyItemModel.TypeApp,
                TargetPath = appPath,
                Enabled = true,
            };
            _config.Items.Add(model);
            var vm = new HotkeyItemViewModel(model, OnItemEnabledToggled);
            Items.Add(vm);
            LoadFileIconAsync(vm);
            firstAdded ??= vm;
            _pathHealthService.Recheck(model);
        }

        foreach (var url in result.UrlsToAdd)
        {
            var model = new HotkeyItemModel
            {
                Id = Guid.NewGuid(),
                Name = UrlNormalizer.GetDefaultDisplayName(url),
                Type = HotkeyItemModel.TypeUrl,
                TargetPath = url,
                Enabled = true,
            };
            _config.Items.Add(model);
            var vm = new HotkeyItemViewModel(model, OnItemEnabledToggled) { PathStatus = PathStatus.Ok };
            Items.Add(vm);
            firstAdded ??= vm;
        }

        var totalAdded = result.FoldersToAdd.Count + result.AppsToAdd.Count + result.UrlsToAdd.Count;
        if (firstAdded is not null)
        {
            SelectedItem = firstAdded;
            ScrollToItemHandler?.Invoke(firstAdded);
            _configService.RequestSave(_config);
            UpdateActiveCountSummary();
        }
        else if (result.DuplicateItemIds.Count > 0)
        {
            var dupVm = Items.FirstOrDefault(x => x.Id == result.DuplicateItemIds[0]);
            if (dupVm is not null)
            {
                SelectedItem = dupVm;
                ScrollToItemHandler?.Invoke(dupVm);
            }
        }

        var parts = new List<string>();
        if (result.FoldersToAdd.Count > 0)
            parts.Add(Strings.Format("Feedback.DropFolders", result.FoldersToAdd.Count));
        if (result.AppsToAdd.Count > 0)
            parts.Add(Strings.Format("Feedback.DropApps", result.AppsToAdd.Count));
        if (result.UrlsToAdd.Count > 0)
            parts.Add(Strings.Format("Feedback.DropUrls", result.UrlsToAdd.Count));

        var messageParts = new List<string>();
        if (parts.Count > 0)
            messageParts.Add(Strings.Format("Feedback.DropAdded", string.Join(", ", parts)));
        if (result.DuplicateItemIds.Count > 0)
            messageParts.Add(Strings.Get("Feedback.DropDuplicate"));
        if (result.UnsupportedCount > 0)
            messageParts.Add(Strings.Get("Feedback.DropUnsupported"));

        if (messageParts.Count > 0)
            SetInlineFeedback(string.Join(" ", messageParts), isError: totalAdded == 0);
    }

    public void HandleDroppedUrlText(string rawText)
    {
        if (IsReadOnly)
        {
            SetInlineFeedback(Strings.Get("Feedback.ReadOnlyDrop"), isError: true);
            return;
        }

        if (!UrlNormalizer.TryNormalize(rawText, out var safeUrl, out var error))
        {
            SetInlineFeedback(error ?? Strings.Get("Feedback.InvalidUrl"), isError: true);
            return;
        }

        CancelActiveRecordingIfAny();
        AddOrHighlightUrl(safeUrl, null);
    }

    public void BeginRecording(HotkeyItemViewModel item)
    {
        if (IsReadOnly || !item.IsSupportedType)
            return;

        DismissAllOutsideMouseWarnings();

        if (_recordingSession.State != RecordingState.Idle)
        {
            if (_recordingSession.EditingItemId == item.Id)
                return;
            CancelActiveRecordingIfAny();
        }

        SelectedItem = item;
        var transition = _recordingSession.Begin(item.Id, item.Model.ToKeyCombination());
        ApplyRecordingTransition(transition, item);
    }

    public void DismissAllOutsideMouseWarnings()
    {
        foreach (var vm in Items)
            vm.DismissOutsideMouseWarning();
    }

    public void SetRecordingMouseIntercept(bool active, nint mainWindowHwnd)
    {
        if (active && mainWindowHwnd != nint.Zero)
            _hotkeyService.BeginRecordingMouseIntercept(mainWindowHwnd);
        else
            _hotkeyService.EndRecordingMouseIntercept();
    }

    private void OnRecordingMouseCaptured(RecordedMouseButtonEvent ev)
    {
        if (_recordingSession.State != RecordingState.Recording)
            return;

        if (!ev.IsInsideTargetWindow)
        {
            HandleOutsideMouseAttempt();
            return;
        }

        var action = KeyCaptureMapper.MapMouseButton(
            ev.VirtualKey,
            ev.CtrlDown,
            ev.AltDown,
            ev.ShiftDown,
            ev.WinDown);
        HandleActiveRecorderCapture(action);
    }

    public void HandleActiveRecorderCapture(CaptureAction action)
    {
        if (_recordingSession.State != RecordingState.Recording)
            return;

        var editingVm = FindEditingViewModel();
        if (editingVm is null)
            return;

        HandleRecorderCapture(editingVm, action);
    }

    public void HandleOutsideMouseAttempt()
    {
        if (_recordingSession.State != RecordingState.Recording)
            return;

        var editingVm = FindEditingViewModel();
        var transition = _recordingSession.HandleWindowDeactivated();
        ApplyRecordingTransition(transition, editingVm);

        if (editingVm is not null)
        {
            editingVm.ShowOutsideMouseWarning();
            SetInlineFeedback(Strings.Get("Recorder.OutsideMouseWarning"), isError: true);
        }
    }

    public void UpdateRecordingModifierPreview(HotkeyItemViewModel item, bool ctrl, bool alt, bool shift)
    {
        if (_recordingSession.State != RecordingState.Recording || _recordingSession.EditingItemId != item.Id)
            return;

        var parts = new List<string>(3);
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");

        item.RecordingPreviewText = parts.Count > 0 ? string.Join(" + ", parts) + " + ..." : null;
    }

    public void HandleRecorderCapture(HotkeyItemViewModel item, CaptureAction action)
    {
        if (_recordingSession.State != RecordingState.Recording || _recordingSession.EditingItemId != item.Id)
            return;

        var transition = _recordingSession.HandleCapture(action, _config.Items);
        ApplyRecordingTransition(transition, item);
    }

    public void HandleWindowDeactivated()
    {
        if (_recordingSession.State != RecordingState.Recording)
            return;

        var editingVm = FindEditingViewModel();
        var transition = _recordingSession.HandleWindowDeactivated();
        ApplyRecordingTransition(transition, editingVm);
    }

    public void CancelActiveRecordingIfAny()
    {
        if (_recordingSession.State != RecordingState.Recording)
            return;

        var editingVm = FindEditingViewModel();
        var transition = _recordingSession.HandleWindowDeactivated();
        ApplyRecordingTransition(transition, editingVm);
    }

    private void OnRecordingTimerTick(object? sender, EventArgs e)
    {
        var editingVm = FindEditingViewModel();
        var transition = _recordingSession.HandleTimeout();
        ApplyRecordingTransition(transition, editingVm);
    }

    private void ApplyRecordingTransition(RecordingTransition transition, HotkeyItemViewModel? item)
    {
        if (transition.SuspendRecording)
        {
            _hotkeyService.Suspend(SuspendReason.Recording);
            IsRecordingBannerVisible = true;
            if (item is not null)
            {
                item.RecordingPreviewText = null;
                item.IsRecording = true;
            }
            RecordingCaptureChangedHandler?.Invoke(true);
        }

        if (transition.StopTimer)
            _recordingTimer.Stop();
        else if (transition.StartOrResetTimer)
        {
            _recordingTimer.Stop();
            _recordingTimer.Start();
        }

        if (transition.PromptWarning && transition.FeedbackMessage is not null)
        {
            // 경고 모달 진입 직전 녹화 마우스 가로채기 즉시 해제 (TRD §5.1.1 / R-10)
            _hotkeyService.EndRecordingMouseIntercept();
            RecordingCaptureChangedHandler?.Invoke(false);
            var accepted = ConfirmWarningDialogHandler?.Invoke(transition.FeedbackMessage) ?? false;
            var next = _recordingSession.HandleConfirmDecision(accepted);
            ApplyRecordingTransition(next, item);
            return;
        }

        if (transition.CommitRequested && item is not null)
        {
            _hotkeyService.EndRecordingMouseIntercept();
            RecordingCaptureChangedHandler?.Invoke(false);
            CommitRecordedHotkey(item, transition.CommitCombination, transition.IsClearOperation);
            return;
        }

        if (transition.ResumeRecording)
        {
            _hotkeyService.EndRecordingMouseIntercept();
            RecordingCaptureChangedHandler?.Invoke(false);
            if (item is not null)
            {
                item.IsRecording = false;
                item.RecordingPreviewText = null;
            }
            IsRecordingBannerVisible = false;
            var failed = _hotkeyService.Resume(SuspendReason.Recording);
            if (!IsUserPaused)
                UpdateItemStatusesAfterApply(failed);
        }
        else if (transition.State == RecordingState.Recording && !transition.SuspendRecording)
        {
            RecordingCaptureChangedHandler?.Invoke(true);
        }

        if (!string.IsNullOrWhiteSpace(transition.FeedbackMessage))
        {
            var isErr = transition.State == RecordingState.Recording;
            SetInlineFeedback(transition.FeedbackMessage, isError: isErr);
        }
    }

    private void CommitRecordedHotkey(
        HotkeyItemViewModel item,
        KeyCombination? newCombo,
        bool isClear)
    {
        var originalCombo = _recordingSession.OriginalCombination;
        item.Model.SetKeyCombination(newCombo);
        item.RefreshShortcutDisplay();

        // Recording 상태를 먼저 해제하고 새 desired 집합으로 재등록
        item.IsRecording = false;
        item.RecordingPreviewText = null;
        IsRecordingBannerVisible = false;

        var desired = BuildDesiredMap();
        _hotkeyService.ApplyAll(desired);
        var failed = _hotkeyService.Resume(SuspendReason.Recording);

        string? feedback = null;
        var isError = false;

        if (!IsUserPaused && !isClear && newCombo is not null && item.Enabled && failed.Contains(item.Id))
        {
            // 새 키 OS 등록 실패 -> 이전 키로 롤백
            item.Model.SetKeyCombination(originalCombo);
            item.RefreshShortcutDisplay();

            var rollbackDesired = BuildDesiredMap();
            var rollbackFailed = _hotkeyService.ApplyAll(rollbackDesired);
            UpdateItemStatusesAfterApply(rollbackFailed);

            feedback = newCombo.IsMouseButton
                ? Strings.Get("Feedback.MouseHookInstallFailed")
                : Strings.Get("Feedback.HotkeyOsConflict");
            isError = true;
        }
        else
        {
            if (!IsUserPaused)
                UpdateItemStatusesAfterApply(failed);
            else
                UpdateSingleItemStatusWithoutOs(item);

            _configService.RequestSave(_config);
            feedback = isClear
                ? Strings.Format("Feedback.HotkeyCleared", item.Name)
                : Strings.Format("Feedback.HotkeySet", item.Name, item.ShortcutDisplayText);
        }

        _recordingSession.CompleteCommit(feedback);
        SetInlineFeedback(feedback, isError);
    }

    private void AddOrHighlightFolder(string folderPath)
    {
        var norm = PathNormalizer.Normalize(folderPath);
        var existing = Items.FirstOrDefault(x => PathNormalizer.AreEqual(x.TargetPath, norm));
        if (existing is not null)
        {
            SelectedItem = existing;
            ScrollToItemHandler?.Invoke(existing);
            SetInlineFeedback(Strings.Get("Feedback.FolderDuplicate"), isError: true);
            return;
        }

        var model = new HotkeyItemModel
        {
            Id = Guid.NewGuid(),
            Name = PathNormalizer.GetDefaultDisplayName(norm),
            Type = "folder",
            TargetPath = norm,
            Enabled = true,
        };
        _config.Items.Add(model);

        var vm = new HotkeyItemViewModel(model, OnItemEnabledToggled);
        Items.Add(vm);
        SelectedItem = vm;
        ScrollToItemHandler?.Invoke(vm);

        _pathHealthService.Recheck(model);
        _configService.RequestSave(_config);
        UpdateActiveCountSummary();
        SetInlineFeedback(Strings.Format("Feedback.FolderAdded", vm.Name), isError: false);
    }

    private void AddOrHighlightAppFile(string filePath)
    {
        var norm = PathNormalizer.Normalize(filePath);
        var existing = Items.FirstOrDefault(x =>
            !x.Model.IsAppsFolderTarget && PathNormalizer.AreEqual(x.TargetPath, norm));
        if (existing is not null)
        {
            SelectedItem = existing;
            ScrollToItemHandler?.Invoke(existing);
            SetInlineFeedback(Strings.Format("Feedback.AppDuplicate", existing.Name), isError: true);
            return;
        }

        var displayName = Path.GetFileNameWithoutExtension(norm);
        if (string.IsNullOrWhiteSpace(displayName))
            displayName = PathNormalizer.GetDefaultDisplayName(norm);

        var model = new HotkeyItemModel
        {
            Id = Guid.NewGuid(),
            Name = displayName,
            Type = HotkeyItemModel.TypeApp,
            TargetPath = norm,
            Enabled = true,
        };
        _config.Items.Add(model);

        var vm = new HotkeyItemViewModel(model, OnItemEnabledToggled);
        Items.Add(vm);
        LoadFileIconAsync(vm);
        SelectedItem = vm;
        ScrollToItemHandler?.Invoke(vm);

        _pathHealthService.Recheck(model);
        _configService.RequestSave(_config);
        UpdateActiveCountSummary();
        SetInlineFeedback(Strings.Format("Feedback.ProgramAdded", vm.Name), isError: false);
    }

    private void AddOrHighlightUrl(string rawUrl, string? customName)
    {
        if (!UrlNormalizer.TryNormalize(rawUrl, out var safeUrl, out var error))
        {
            SetInlineFeedback(error ?? Strings.Get("Feedback.InvalidUrl"), isError: true);
            return;
        }

        var existing = Items.FirstOrDefault(x => x.IsUrlType && UrlNormalizer.AreEqual(x.TargetPath, safeUrl));
        if (existing is not null)
        {
            SelectedItem = existing;
            ScrollToItemHandler?.Invoke(existing);
            SetInlineFeedback(Strings.Format("Feedback.UrlDuplicate", existing.Name), isError: true);
            return;
        }

        var displayName = string.IsNullOrWhiteSpace(customName)
            ? UrlNormalizer.GetDefaultDisplayName(safeUrl)
            : customName.Trim();

        var model = new HotkeyItemModel
        {
            Id = Guid.NewGuid(),
            Name = displayName,
            Type = HotkeyItemModel.TypeUrl,
            TargetPath = safeUrl,
            Enabled = true,
        };
        _config.Items.Add(model);

        var vm = new HotkeyItemViewModel(model, OnItemEnabledToggled) { PathStatus = PathStatus.Ok };
        Items.Add(vm);
        SelectedItem = vm;
        ScrollToItemHandler?.Invoke(vm);

        _configService.RequestSave(_config);
        UpdateActiveCountSummary();
        SetInlineFeedback(Strings.Format("Feedback.UrlAdded", vm.Name), isError: false);
    }

    private void OnItemEnabledToggled(HotkeyItemViewModel item)
    {
        if (IsReadOnly)
        {
            item.SetEnabledSilent(!item.Enabled);
            return;
        }

        ApplyAllHotkeysAndUpdateStatus();
        _configService.RequestSave(_config);
    }

    private Dictionary<Guid, KeyCombination> BuildDesiredMap()
    {
        var map = new Dictionary<Guid, KeyCombination>();
        foreach (var item in Items)
        {
            if (!item.Enabled || !item.IsSupportedType) continue;
            var combo = item.Model.ToKeyCombination();
            if (combo is not null)
                map[item.Id] = combo;
        }
        return map;
    }

    private void UpdateItemStatusesAfterApply(IReadOnlyList<Guid> failedIds)
    {
        var failedSet = failedIds.ToHashSet();
        foreach (var item in Items)
        {
            if (!item.IsSupportedType || !item.Enabled)
            {
                item.HotkeyStatus = HotkeyStatus.Disabled;
            }
            else if (item.Model.ToKeyCombination() is null)
            {
                item.HotkeyStatus = HotkeyStatus.NoHotkey;
            }
            else if (!IsUserPaused && failedSet.Contains(item.Id))
            {
                item.HotkeyStatus = HotkeyStatus.Conflict;
            }
            else
            {
                item.HotkeyStatus = HotkeyStatus.Active;
            }
        }
        UpdateActiveCountSummary();
    }

    private void UpdateSingleItemStatusWithoutOs(HotkeyItemViewModel item)
    {
        if (!item.IsSupportedType || !item.Enabled)
            item.HotkeyStatus = HotkeyStatus.Disabled;
        else if (item.Model.ToKeyCombination() is null)
            item.HotkeyStatus = HotkeyStatus.NoHotkey;
        else
            item.HotkeyStatus = HotkeyStatus.Active;

        UpdateActiveCountSummary();
    }

    private void UpdateActiveCountSummary()
    {
        if (IsUserPaused)
        {
            ActiveCountSummary = Strings.Get("Summary.Paused");
            return;
        }

        var active = Items.Count(x => x.HotkeyStatus == HotkeyStatus.Active);
        var conflicts = Items.Count(x => x.HotkeyStatus == HotkeyStatus.Conflict);
        ActiveCountSummary = conflicts > 0
            ? Strings.Format("Summary.ActiveConflict", active, conflicts)
            : Strings.Format("Summary.Active", active);
    }

    private void OnPathStatusUpdated(string normalizedPath, PathStatus status)
    {
        foreach (var item in Items)
        {
            var matched = item.IsUrlType
                ? UrlNormalizer.AreEqual(item.TargetPath, normalizedPath)
                : item.IsClickType
                    ? string.Equals(item.TargetPath, normalizedPath, StringComparison.OrdinalIgnoreCase)
                    : item.Model.IsAppsFolderTarget
                        ? string.Equals(item.TargetPath, normalizedPath, StringComparison.OrdinalIgnoreCase)
                        : PathNormalizer.AreEqual(item.TargetPath, normalizedPath);

            if (matched)
            {
                if (item.PathStatus != status)
                {
                    _logger.Info("path.status", $"item={item.Id} old={item.PathStatus} new={status}");
                    item.PathStatus = status;
                }
            }
        }
    }

    private void OnSlowLaunchDetected(Guid itemId)
    {
        var item = Items.FirstOrDefault(x => x.Id == itemId);
        if (item is not null && item.PathStatus != PathStatus.Offline)
            item.PathStatus = PathStatus.Offline;
    }

    private void OnLaunchSucceeded(HotkeyItemModel model, LaunchActionKind actionKind)
    {
        var item = Items.FirstOrDefault(x => x.Id == model.Id);
        if (item is not null && item.PathStatus != PathStatus.Ok)
            item.PathStatus = PathStatus.Ok;

        if (ShowVisualFeedback)
        {
            var title = item?.Name ?? model.Name;
            var icon = item?.AppIcon;
            _osdService.Show(title, model.Type, icon, actionKind);
        }
    }

    private void OnLaunchFailed(HotkeyItemModel model, LaunchResult result)
    {
        var title = model.IsClickType
            ? Strings.Get("Tray.Balloon.LaunchFailed.ClickTitle")
            : model.IsUrlType
                ? Strings.Get("Tray.Balloon.LaunchFailed.UrlTitle")
                : model.IsAppType
                    ? Strings.Get("Tray.Balloon.LaunchFailed.AppTitle")
                    : Strings.Get("Tray.Balloon.LaunchFailed.FolderTitle");
        var hint = result.ErrorMessage ?? Strings.Get("Tray.Balloon.LaunchFailed.DefaultHint");
        var bodyKey = model.IsClickType
            ? "Tray.Balloon.LaunchFailed.ClickBody"
            : model.IsUrlType
                ? "Tray.Balloon.LaunchFailed.UrlBody"
                : model.IsAppType
                    ? "Tray.Balloon.LaunchFailed.AppBody"
                    : "Tray.Balloon.LaunchFailed.FolderBody";
        _trayService.ShowBalloon(
            title,
            Strings.Format(bodyKey, model.Name, hint),
            isWarning: true);

        _pathHealthService.Recheck(model);
    }

    private void OnConfigSaveStateChanged(bool ok, string? message)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            IsSaveFailing = !ok;
            SaveFailureMessage = message;
        });
    }

    private HotkeyItemViewModel? FindEditingViewModel()
    {
        var id = _recordingSession.EditingItemId;
        return id.HasValue ? Items.FirstOrDefault(x => x.Id == id.Value) : null;
    }

    private void SetInlineFeedback(string? message, bool isError)
    {
        _hasStartupStatusInlineFeedback = false;
        InlineFeedback = message;
        IsInlineFeedbackError = isError;
    }

    private void SetStartupInlineFeedback(string message, bool isError)
    {
        InlineFeedback = message;
        IsInlineFeedbackError = isError;
        _hasStartupStatusInlineFeedback = true;
    }

    private void ClearInlineFeedback()
    {
        _hasStartupStatusInlineFeedback = false;
        InlineFeedback = null;
        IsInlineFeedbackError = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DismissAllOutsideMouseWarnings();
        _recordingTimer.Stop();
        _recordingTimer.Tick -= OnRecordingTimerTick;
        _pathHealthService.PathStatusUpdated -= OnPathStatusUpdated;
        _configService.SaveStateChanged -= OnConfigSaveStateChanged;
        _launchCoordinator.SlowLaunchDetected -= OnSlowLaunchDetected;
        _launchCoordinator.LaunchSucceeded -= OnLaunchSucceeded;
        _launchCoordinator.LaunchFailed -= OnLaunchFailed;
        _installedAppsService.AppsCacheUpdated -= OnInstalledAppsCacheUpdated;
        _hotkeyService.RecordingMouseCaptured -= OnRecordingMouseCaptured;
        _hotkeyService.EndRecordingMouseIntercept();
        Strings.Instance.LanguageChanged -= OnAppLanguageChanged;
    }
}
