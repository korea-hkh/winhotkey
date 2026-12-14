using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinHotKey.Core;
using WinHotKey.Core.Config;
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
    private readonly StartupService _startupService;
    private readonly TrayIconService _trayService;
    private readonly InstalledAppsService _installedAppsService;
    private readonly OsdFeedbackService _osdService;
    private readonly IDropPathInspector _dropInspector;
    private readonly LoggingService _logger;
    private readonly RecordingSession _recordingSession = new();
    private readonly DispatcherTimer _recordingTimer;

    private IReadOnlyList<InstalledAppInfo> _allInstalledApps = [];
    private bool _suppressStartAtLoginCallback;
    private bool _suppressSettingCallbacks;
    private bool _disposed;

    public ObservableCollection<HotkeyItemViewModel> Items { get; } = [];
    public ObservableCollection<InstalledAppInfo> FilteredInstalledApps { get; } = [];

    [ObservableProperty]
    private string _appSearchQuery = string.Empty;

    [ObservableProperty]
    private bool _isLoadingInstalledApps;

    [ObservableProperty]
    private string _installedAppsStatusText = "불러오는 중...";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCommand))]
    private HotkeyItemViewModel? _selectedItem;

    [ObservableProperty]
    private bool _isUserPaused;

    [ObservableProperty]
    private bool _isRecordingBannerVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(AddFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddAppFileCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddUrlCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportConfigCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixStartupMismatchCommand))]
    private bool _isReadOnly;

    [ObservableProperty]
    private string? _readOnlyReason;

    [ObservableProperty]
    private bool _isSaveFailing;

    [ObservableProperty]
    private string? _saveFailureMessage;

    [ObservableProperty]
    private bool _startAtLogin;

    [ObservableProperty]
    private bool _allowDuplicateWindows;

    [ObservableProperty]
    private bool _showVisualFeedback;

    [ObservableProperty]
    private bool _isStartupDisabledByTaskManager;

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
    private string _activeCountSummary = "0개 활성 중";

    public bool CanEdit => !IsReadOnly;
    public string AppVersionText => "WinHotKey 1.1";
    public LaunchMode EffectiveDefaultLaunchMode =>
        AllowDuplicateWindows ? LaunchMode.NewWindow : LaunchMode.FocusExisting;

    public Func<string?>? BrowseFolderDialogHandler { get; set; }
    public Func<string?>? BrowseAppFileDialogHandler { get; set; }
    public Func<IEnumerable<HotkeyItemModel>, (string Name, string Url)?>? AddUrlDialogHandler { get; set; }
    public Func<string, string, string, string?, IEnumerable<HotkeyItemModel>, Guid, bool, (string Name, string Path, string? LaunchMode)?>? EditItemDialogHandler { get; set; }
    public Func<string?>? ExportConfigDialogHandler { get; set; }
    public Func<string?>? ImportConfigDialogHandler { get; set; }
    public Func<ConfigImportMode?>? ChooseImportModeHandler { get; set; }
    public Func<string, bool>? ConfirmWarningDialogHandler { get; set; }
    public Action<HotkeyItemViewModel>? ScrollToItemHandler { get; set; }

    public MainViewModel(
        ConfigLoadInfo loadInfo,
        IGlobalHotkeyService hotkeyService,
        LaunchCoordinator launchCoordinator,
        PathHealthService pathHealthService,
        ConfigService configService,
        StartupService startupService,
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

        IsReadOnly = loadInfo.IsReadOnly;
        ReadOnlyReason = loadInfo.ReadOnlyReason;
        StorageModeBadge = loadInfo.Mode == StorageMode.Portable ? "포터블 모드" : "표준 모드";
        ShowCloudSyncNotice = loadInfo.IsInCloudSyncFolder;

        _suppressSettingCallbacks = true;
        try
        {
            AllowDuplicateWindows = ExplorerPathMatcher.ParseLaunchMode(
                _config.Settings.DefaultLaunchMode,
                LaunchMode.FocusExisting) == LaunchMode.NewWindow;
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

        UpdateActiveCountSummary();
    }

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
            InstalledAppsStatusText = "설치된 앱을 검색하는 중...";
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
            SetInlineFeedback($"이미 등록된 응용프로그램입니다 ('{existing.Name}').", isError: true);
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
        SetInlineFeedback($"'{vm.Name}' 앱을 추가했습니다. 단축키 칸을 클릭해 키를 지정하세요.", isError: false);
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
            InstalledAppsStatusText = "감지된 앱이 없습니다.";
        }
        else if (string.IsNullOrWhiteSpace(AppSearchQuery))
        {
            InstalledAppsStatusText = $"총 {_allInstalledApps.Count}개";
        }
        else
        {
            InstalledAppsStatusText = $"검색 결과 {FilteredInstalledApps.Count}개 / {_allInstalledApps.Count}개";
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

    public IReadOnlyList<QuickOpenEntry> GetQuickOpenEntries()
    {
        return Items
            .Select(vm => new QuickOpenEntry(
                vm.Model,
                vm.Name,
                vm.Model.ToKeyCombination() is { } c
                    ? KeyFormatter.Format(c, Win32KeyboardLayoutProvider.Instance)
                    : null,
                vm.PathStatus))
            .ToList();
    }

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
            StartAtLogin = snapshot.IsEnabledInRegistry;
        }
        finally
        {
            _suppressStartAtLoginCallback = false;
        }

        IsStartupDisabledByTaskManager = snapshot.IsDisabledByTaskManager;
        HasStartupPathMismatch = snapshot.ActionTaken == StartupReconcileAction.ShowMismatchBanner;
        StartupMismatchPath = snapshot.MismatchedRegisteredPath;
    }

    public void RefreshStartupTaskManagerState()
    {
        IsStartupDisabledByTaskManager = _startupService.IsDisabledByTaskManager();
    }

    public void OnWindowActivated()
    {
        RefreshStartupTaskManagerState();
        _pathHealthService.CheckAllOnWindowActivated(_config.Items);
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
                    $"{failed.Count}개 단축키가 다른 앱과 충돌하여 등록되지 않았습니다. 설정에서 확인하세요.",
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

    partial void OnAllowDuplicateWindowsChanged(bool value)
    {
        if (_suppressSettingCallbacks || IsReadOnly) return;

        _config.Settings.DefaultLaunchMode = ExplorerPathMatcher.ToConfigString(
            value ? LaunchMode.NewWindow : LaunchMode.FocusExisting);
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

        if (IsReadOnly)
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

        try
        {
            _startupService.SetEnabled(value);
            _config.Settings.StartAtLogin = value;
            HasStartupPathMismatch = false;
            StartupMismatchPath = null;
            IsStartupDisabledByTaskManager = _startupService.IsDisabledByTaskManager();
            _configService.RequestSave(_config);

            if (value && ShowCloudSyncNotice)
            {
                SetInlineFeedback(
                    "동기화 폴더 안에서는 로그인 직후 자동 실행이 지연되거나 실패할 수 있습니다. 로컬 폴더(예: C:\\Tools\\WinHotKey) 배치를 권장합니다.",
                    isError: false);
            }
        }
        catch (Exception ex)
        {
            _logger.Warn("startup.toggle_failed", $"ex=\"{ex.Message}\"");
            SetInlineFeedback($"자동 실행 설정에 실패했습니다: {ex.Message}", isError: true);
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

    [RelayCommand(CanExecute = nameof(CanRemoveSelected))]
    private void RemoveSelected()
    {
        if (SelectedItem is null || IsReadOnly) return;

        CancelActiveRecordingIfAny();
        var target = SelectedItem;
        var index = Items.IndexOf(target);

        Items.Remove(target);
        _config.Items.Remove(target.Model);

        if (Items.Count > 0)
            SelectedItem = Items[Math.Min(index, Items.Count - 1)];

        ApplyAllHotkeysAndUpdateStatus();
        _configService.RequestSave(_config);
        SetInlineFeedback($"'{target.Name}' 항목을 삭제했습니다.", isError: false);
    }

    private bool CanRemoveSelected() => CanEdit && SelectedItem is not null;

    [RelayCommand]
    private void EditItem(HotkeyItemViewModel? item)
    {
        EditItemInternal(item, focusPathField: false);
    }

    public void HandleItemNameDoubleClick(HotkeyItemViewModel? item)
    {
        if (item is null || !item.IsSupportedType) return;

        if (item.IsUrlType)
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
        SetInlineFeedback($"'{item.Name}' 항목을 수정했습니다.", isError: false);
    }

    [RelayCommand]
    private void RetryConflict(HotkeyItemViewModel? item)
    {
        if (item is null) return;

        if (IsUserPaused)
        {
            SetInlineFeedback("단축키 일시 중지 상태입니다. 먼저 일시 중지를 해제해 주세요.", isError: false);
            return;
        }

        ApplyAllHotkeysAndUpdateStatus();
        if (item.HotkeyStatus == HotkeyStatus.Active)
            SetInlineFeedback($"'{item.Name}' 단축키 등록을 복구했습니다.", isError: false);
        else
            SetInlineFeedback("다른 앱에서 아직 해당 단축키를 사용 중입니다.", isError: true);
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
            SetInlineFeedback("자동 실행 경로를 현재 위치로 변경했습니다.", isError: false);
        }
        catch (Exception ex)
        {
            SetInlineFeedback($"자동 실행 경로 변경 실패: {ex.Message}", isError: true);
        }
    }

    [RelayCommand]
    private void DismissCloudSyncNotice()
    {
        ShowCloudSyncNotice = false;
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
            SetInlineFeedback($"설정을 내보냈습니다 ({Path.GetFileName(exportPath)}).", isError: false);
        }
        catch (Exception ex)
        {
            _logger.Warn("config.export_failed", $"ex=\"{ex.Message}\"");
            SetInlineFeedback($"설정 내보내기에 실패했습니다: {ex.Message}", isError: true);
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
                SetInlineFeedback("선택한 설정 파일을 찾을 수 없습니다.", isError: true);
                return;
            }

            if (fileInfo.Length > 5 * 1024 * 1024)
            {
                SetInlineFeedback("설정 파일 크기가 너무 큽니다 (최대 5MB).", isError: true);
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
                SetInlineFeedback(plan.ErrorMessage ?? "설정을 가져오지 못했습니다.", isError: true);
                return;
            }

            ApplyImportedConfig(plan.ResultingConfig);

            var details = new List<string> { $"{plan.AddedCount}개 항목을 가져왔습니다" };
            if (plan.SkippedDuplicateCount > 0)
                details.Add($"중복 {plan.SkippedDuplicateCount}개 제외");
            if (plan.ClearedHotkeyCount > 0)
                details.Add($"충돌·차단 단축키 {plan.ClearedHotkeyCount}개 해제");
            if (plan.RejectedUnsafeCount > 0)
                details.Add($"유효하지 않은 항목 {plan.RejectedUnsafeCount}개 차단");

            _logger.Info("config.imported", $"mode={mode} added={plan.AddedCount} skipped={plan.SkippedDuplicateCount} cleared={plan.ClearedHotkeyCount} rejected={plan.RejectedUnsafeCount}");
            SetInlineFeedback(string.Join(" · ", details) + ".", isError: false);
        }
        catch (Exception ex)
        {
            _logger.Warn("config.import_failed", $"ex=\"{ex.Message}\"");
            SetInlineFeedback($"설정 가져오기에 실패했습니다: {ex.Message}", isError: true);
        }
    }

    private void ApplyImportedConfig(AppConfig imported)
    {
        _config.Settings.DefaultLaunchMode = imported.Settings.DefaultLaunchMode;
        _config.Settings.ShowVisualFeedback = imported.Settings.ShowVisualFeedback;

        _suppressSettingCallbacks = true;
        try
        {
            AllowDuplicateWindows = ExplorerPathMatcher.ParseLaunchMode(
                _config.Settings.DefaultLaunchMode,
                LaunchMode.FocusExisting) == LaunchMode.NewWindow;
            ShowVisualFeedback = _config.Settings.ShowVisualFeedback;
        }
        finally
        {
            _suppressSettingCallbacks = false;
        }

        _config.Items.Clear();
        _config.Items.AddRange(imported.Items);

        Items.Clear();
        foreach (var model in _config.Items)
        {
            var vm = new HotkeyItemViewModel(model, OnItemEnabledToggled);
            Items.Add(vm);
        }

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
            SetInlineFeedback("읽기 전용 모드에서는 항목을 추가할 수 없습니다.", isError: true);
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
            parts.Add($"{result.FoldersToAdd.Count}개 폴더");
        if (result.AppsToAdd.Count > 0)
            parts.Add($"{result.AppsToAdd.Count}개 응용프로그램");
        if (result.UrlsToAdd.Count > 0)
            parts.Add($"{result.UrlsToAdd.Count}개 웹사이트");

        var messageParts = new List<string>();
        if (parts.Count > 0)
            messageParts.Add($"{string.Join(", ", parts)}을(를) 추가했습니다.");
        if (result.DuplicateItemIds.Count > 0)
            messageParts.Add("이미 등록된 대상입니다.");
        if (result.UnsupportedCount > 0)
            messageParts.Add("폴더, 실행 파일(.exe/.lnk), 웹사이트(.url)만 지원합니다.");

        if (messageParts.Count > 0)
            SetInlineFeedback(string.Join(" ", messageParts), isError: totalAdded == 0);
    }

    public void HandleDroppedUrlText(string rawText)
    {
        if (IsReadOnly)
        {
            SetInlineFeedback("읽기 전용 모드에서는 항목을 추가할 수 없습니다.", isError: true);
            return;
        }

        if (!UrlNormalizer.TryNormalize(rawText, out var safeUrl, out var error))
        {
            SetInlineFeedback(error ?? "올바른 웹사이트 주소가 아닙니다.", isError: true);
            return;
        }

        CancelActiveRecordingIfAny();
        AddOrHighlightUrl(safeUrl, null);
    }

    public void BeginRecording(HotkeyItemViewModel item)
    {
        if (IsReadOnly || !item.IsSupportedType)
            return;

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
            var accepted = ConfirmWarningDialogHandler?.Invoke(transition.FeedbackMessage) ?? false;
            var next = _recordingSession.HandleConfirmDecision(accepted);
            ApplyRecordingTransition(next, item);
            return;
        }

        if (transition.CommitRequested && item is not null)
        {
            CommitRecordedHotkey(item, transition.CommitCombination, transition.IsClearOperation);
            return;
        }

        if (transition.ResumeRecording)
        {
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

            feedback = "Windows 또는 다른 앱에서 이미 사용 중인 단축키입니다. 기존 단축키를 유지합니다.";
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
                ? $"'{item.Name}'의 단축키를 해제했습니다."
                : $"'{item.Name}'에 {item.ShortcutDisplayText} 단축키를 설정했습니다.";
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
            SetInlineFeedback("이미 등록된 폴더입니다.", isError: true);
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
        SetInlineFeedback($"'{vm.Name}' 폴더를 추가했습니다. 단축키 칸을 클릭해 키를 지정하세요.", isError: false);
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
            SetInlineFeedback($"이미 등록된 응용프로그램입니다 ('{existing.Name}').", isError: true);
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
        SetInlineFeedback($"'{vm.Name}' 프로그램을 추가했습니다. 단축키 칸을 클릭해 키를 지정하세요.", isError: false);
    }

    private void AddOrHighlightUrl(string rawUrl, string? customName)
    {
        if (!UrlNormalizer.TryNormalize(rawUrl, out var safeUrl, out var error))
        {
            SetInlineFeedback(error ?? "올바른 웹사이트 주소가 아닙니다.", isError: true);
            return;
        }

        var existing = Items.FirstOrDefault(x => x.IsUrlType && UrlNormalizer.AreEqual(x.TargetPath, safeUrl));
        if (existing is not null)
        {
            SelectedItem = existing;
            ScrollToItemHandler?.Invoke(existing);
            SetInlineFeedback($"이미 등록된 웹사이트입니다 ('{existing.Name}').", isError: true);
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
        SetInlineFeedback($"'{vm.Name}' 웹사이트를 추가했습니다. 단축키 칸을 클릭해 키를 지정하세요.", isError: false);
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
            ActiveCountSummary = "일시 중지됨";
            return;
        }

        var active = Items.Count(x => x.HotkeyStatus == HotkeyStatus.Active);
        var conflicts = Items.Count(x => x.HotkeyStatus == HotkeyStatus.Conflict);
        ActiveCountSummary = conflicts > 0
            ? $"{active}개 활성 중 · {conflicts}개 충돌"
            : $"{active}개 활성 중";
    }

    private void OnPathStatusUpdated(string normalizedPath, PathStatus status)
    {
        foreach (var item in Items)
        {
            var matched = item.IsUrlType
                ? UrlNormalizer.AreEqual(item.TargetPath, normalizedPath)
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
        var title = model.IsUrlType
            ? "웹사이트 열기 실패"
            : model.IsAppType ? "응용프로그램 실행 실패" : "폴더 열기 실패";
        var targetLabel = model.IsUrlType
            ? "웹사이트"
            : model.IsAppType ? "응용프로그램" : "폴더";
        _trayService.ShowBalloon(
            title,
            $"'{model.Name}' {targetLabel}을(를) 실행하지 못했습니다. ({result.ErrorMessage ?? "대상을 확인하세요"})",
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
        InlineFeedback = message;
        IsInlineFeedbackError = isError;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _recordingTimer.Stop();
        _recordingTimer.Tick -= OnRecordingTimerTick;
        _pathHealthService.PathStatusUpdated -= OnPathStatusUpdated;
        _configService.SaveStateChanged -= OnConfigSaveStateChanged;
        _launchCoordinator.SlowLaunchDetected -= OnSlowLaunchDetected;
        _launchCoordinator.LaunchSucceeded -= OnLaunchSucceeded;
        _launchCoordinator.LaunchFailed -= OnLaunchFailed;
        _installedAppsService.AppsCacheUpdated -= OnInstalledAppsCacheUpdated;
    }
}
