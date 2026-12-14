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
    private readonly IDropPathInspector _dropInspector;
    private readonly LoggingService _logger;
    private readonly RecordingSession _recordingSession = new();
    private readonly DispatcherTimer _recordingTimer;

    private bool _suppressStartAtLoginCallback;
    private bool _disposed;

    public ObservableCollection<HotkeyItemViewModel> Items { get; } = [];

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
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCommand))]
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
    public string AppVersionText => "WinHotKey 1.0";

    public Func<string?>? BrowseFolderDialogHandler { get; set; }
    public Func<string, string, IEnumerable<HotkeyItemModel>, Guid, (string Name, string Path)?>? EditItemDialogHandler { get; set; }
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
        _dropInspector = dropInspector;
        _logger = logger;

        IsReadOnly = loadInfo.IsReadOnly;
        ReadOnlyReason = loadInfo.ReadOnlyReason;
        StorageModeBadge = loadInfo.Mode == StorageMode.Portable ? "포터블 모드" : "표준 모드";
        ShowCloudSyncNotice = loadInfo.IsInCloudSyncFolder;

        if (!string.IsNullOrWhiteSpace(loadInfo.RecoveryNotice))
            SetInlineFeedback(loadInfo.RecoveryNotice, isError: true);

        foreach (var model in _config.Items)
        {
            Items.Add(new HotkeyItemViewModel(model, OnItemEnabledToggled));
        }

        _recordingTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(RecordingTimeoutSeconds) };
        _recordingTimer.Tick += OnRecordingTimerTick;

        _pathHealthService.PathStatusUpdated += OnPathStatusUpdated;
        _configService.SaveStateChanged += OnConfigSaveStateChanged;
        _launchCoordinator.SlowLaunchDetected += OnSlowLaunchDetected;
        _launchCoordinator.LaunchSucceeded += OnLaunchSucceeded;
        _launchCoordinator.LaunchFailed += OnLaunchFailed;

        UpdateActiveCountSummary();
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
        if (vm is null || !vm.Enabled || !vm.IsSupportedFolderType)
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

    partial void OnStartAtLoginChanged(bool value)
    {
        if (_suppressStartAtLoginCallback) return;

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
        if (item is null || IsReadOnly || !item.IsSupportedFolderType) return;

        CancelActiveRecordingIfAny();
        var edited = EditItemDialogHandler?.Invoke(item.Name, item.TargetPath, _config.Items, item.Id);
        if (edited is null) return;

        item.UpdateNameAndPath(edited.Value.Name, edited.Value.Path);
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

    [RelayCommand]
    private void FixStartupMismatch()
    {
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
                Type = "folder",
                TargetPath = folder,
                Enabled = true,
            };
            _config.Items.Add(model);
            var vm = new HotkeyItemViewModel(model, OnItemEnabledToggled);
            Items.Add(vm);
            firstAdded ??= vm;
            _pathHealthService.Recheck(model);
        }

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
            parts.Add($"{result.FoldersToAdd.Count}개 폴더를 추가했습니다.");
        if (result.DuplicateItemIds.Count > 0)
            parts.Add("이미 등록된 폴더입니다.");
        if (result.UnsupportedCount > 0)
            parts.Add("v1.0은 폴더만 지원합니다.");

        if (parts.Count > 0)
            SetInlineFeedback(string.Join(" ", parts), isError: result.FoldersToAdd.Count == 0);
    }

    public void BeginRecording(HotkeyItemViewModel item)
    {
        if (IsReadOnly || !item.IsSupportedFolderType)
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
            if (!item.Enabled || !item.IsSupportedFolderType) continue;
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
            if (!item.IsSupportedFolderType || !item.Enabled)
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
        if (!item.IsSupportedFolderType || !item.Enabled)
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
            if (PathNormalizer.AreEqual(item.TargetPath, normalizedPath))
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

    private void OnLaunchSucceeded(Guid itemId)
    {
        var item = Items.FirstOrDefault(x => x.Id == itemId);
        if (item is not null && item.PathStatus != PathStatus.Ok)
            item.PathStatus = PathStatus.Ok;
    }

    private void OnLaunchFailed(HotkeyItemModel model, LaunchResult result)
    {
        _trayService.ShowBalloon(
            "폴더 열기 실패",
            $"'{model.Name}' 폴더를 열지 못했습니다. ({result.ErrorMessage ?? "경로를 확인하세요"})",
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
    }
}
