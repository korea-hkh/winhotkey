using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Microsoft.Win32;
using WinHotKey.Core;
using WinHotKey.Core.Config;
using WinHotKey.Core.Localization;
using WinHotKey.Native;
using WinHotKey.Services;
using WinHotKey.ViewModels;
using WinHotKey.Views.Controls;

namespace WinHotKey.Views;

public partial class MainWindow : Window
{
    private const string InternalReorderDataFormat = "WinHotKey.InternalReorderItemIds";
    private const double MinReorderDragDistance = 6.0;
    private const double AutoScrollEdgeMargin = 26.0;
    private const double AutoScrollPixelStep = 24.0;
    private const double AutoScrollItemStep = 1.0;
    private const long AutoScrollPixelThrottleMs = 45;
    private const long AutoScrollItemThrottleMs = 75;

    private readonly MainViewModel _viewModel;
    private readonly Action _onHiddenToTrayFirstTime;
    private bool _allowClose;
    private long _lastAddPopupClosedTicks;
    private long _lastSettingsPopupClosedTicks;
    private bool _isSyncingListSelection;
    private bool _isInternalReordering;
    private Point? _reorderDragStartPoint;
    private HotkeyItemViewModel? _reorderDragCandidateItem;
    private HotkeyItemViewModel? _pendingCollapseSelectionItem;
    private long _lastAutoScrollTicks;

    public MainWindow(MainViewModel viewModel, Action onHiddenToTrayFirstTime)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _onHiddenToTrayFirstTime = onHiddenToTrayFirstTime;
        DataContext = _viewModel;

        // F-12: 저장된 멀티 모니터 창 위치/크기 복원 (모니터 분리 시 주 모니터 중앙 안전 복귀)
        RestoreSavedWindowBounds();

        _viewModel.BrowseFolderDialogHandler = ShowBrowseFolderDialog;
        _viewModel.BrowseAppFileDialogHandler = ShowBrowseAppFileDialog;
        _viewModel.AddUrlDialogHandler = ShowAddUrlDialog;
        _viewModel.EditItemDialogHandler = ShowEditItemDialog;
        _viewModel.PickScreenPointHandler = PickScreenPointWithHiddenWindowAsync;
        _viewModel.EditClickItemDialogHandler = ShowEditClickItemDialog;
        _viewModel.ExportConfigDialogHandler = ShowExportConfigDialog;
        _viewModel.ImportConfigDialogHandler = ShowImportConfigDialog;
        _viewModel.ChooseImportModeHandler = ShowChooseImportModeDialog;
        _viewModel.ConfirmWarningDialogHandler = ShowConfirmWarningDialog;
        _viewModel.ConfirmBatchDeleteHandler = ShowConfirmBatchDeleteDialog;
        _viewModel.ConfirmResetSettingsHandler = ShowConfirmResetSettingsDialog;
        _viewModel.ConfirmOpenStartupSettingsHandler = ShowConfirmOpenStartupSettingsDialog;
        _viewModel.ResetWindowBoundsHandler = ResetWindowToDefaultBounds;
        _viewModel.SyncSelectionAfterReorderHandler = SyncSelectionAfterReorder;
        _viewModel.ScrollToItemHandler = item => ItemsListBox.ScrollIntoView(item);
        _viewModel.RecordingCaptureChangedHandler = OnRecordingCaptureChanged;

        // 톱니바퀴 버튼 오른쪽 끝에 맞춰 바로 위에 팝업 표시 (그림자 여백 10,6,10,12 보정, MenuDropAlignment 무관)
        SettingsMenuPopup.CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
        {
            var x = targetSize.Width - popupSize.Width + 10;
            var y = -popupSize.Height + 6;
            return [new CustomPopupPlacement(new Point(x, y), PopupPrimaryAxis.Horizontal)];
        };

        // 창이 열릴 때 설치된 앱 목록을 백그라운드로 미리 캐싱해 '+' 클릭 시 즉시 표시
        Loaded += (_, _) => _ = _viewModel.LoadInstalledAppsAsync();
    }

    private void RestoreSavedWindowBounds()
    {
        var saved = _viewModel.GetSavedWindowBounds();
        if (saved is null)
            return;

        var workAreas = MonitorInterop.GetAllMonitorWorkAreasInDips();
        var validated = WindowBoundsValidator.ValidateOrFallback(saved, workAreas, MinWidth, MinHeight);
        if (validated is not null)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = validated.Left;
            Top = validated.Top;
            Width = validated.Width;
            Height = validated.Height;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
    }

    private void PersistCurrentWindowBounds()
    {
        var rect = WindowState == WindowState.Normal
            ? new Rect(Left, Top, ActualWidth > 0 ? ActualWidth : Width, ActualHeight > 0 ? ActualHeight : Height)
            : RestoreBounds;

        if (rect.Width >= MinWidth && rect.Height >= MinHeight)
        {
            _viewModel.SaveWindowBounds(new WindowBoundsDto(rect.Left, rect.Top, rect.Width, rect.Height));
        }
    }

    public void AllowCloseForShutdown()
    {
        _allowClose = true;
    }

    private string? ShowBrowseFolderDialog()
    {
        var dialog = new OpenFolderDialog
        {
            Title = Strings.Get("Dialog.AddFolder.Title"),
            Multiselect = false,
        };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }

    private string? ShowBrowseAppFileDialog()
    {
        var dialog = new OpenFileDialog
        {
            Title = Strings.Get("Dialog.AddApp.Title"),
            Filter = Strings.Get("Dialog.AddApp.Filter"),
            Multiselect = false,
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private (string Name, string Url)? ShowAddUrlDialog(IEnumerable<HotkeyItemModel> allItems)
    {
        var dlg = new EditItemDialog(
            currentName: string.Empty,
            currentPath: string.Empty,
            itemType: HotkeyItemModel.TypeUrl,
            currentLaunchMode: null,
            allItems: allItems,
            editingId: Guid.Empty,
            isAddUrlMode: true)
        {
            Owner = this,
        };
        return dlg.ShowDialog() == true ? (dlg.ResultName, dlg.ResultPath) : null;
    }

    private (string Name, string Path, string? LaunchMode)? ShowEditItemDialog(
        string currentName,
        string currentPath,
        string itemType,
        string? currentLaunchMode,
        IEnumerable<HotkeyItemModel> allItems,
        Guid editingId,
        bool focusPathField)
    {
        var dlg = new EditItemDialog(
            currentName,
            currentPath,
            itemType,
            currentLaunchMode,
            allItems,
            editingId,
            isAddUrlMode: false,
            focusPathField: focusPathField)
        {
            Owner = this,
        };
        return dlg.ShowDialog() == true ? (dlg.ResultName, dlg.ResultPath, dlg.ResultLaunchMode) : null;
    }

    private async Task<PickedScreenPoint?> PickScreenPointWithHiddenWindowAsync()
    {
        var wasVisible = IsVisible;
        _viewModel.SuspendHotkeysForPicker();
        try
        {
            if (wasVisible)
            {
                Hide();
                // 메인 창 숨김 전환이 끝난 뒤 오버레이를 표시해 가림 없는 화면 캡처 보장
                await Task.Delay(120);
            }

            return await ScreenPickerSession.PickAsync();
        }
        finally
        {
            _viewModel.ResumeHotkeysForPicker();
            if (wasVisible)
            {
                Show();
                if (WindowState == WindowState.Minimized)
                    WindowState = WindowState.Normal;
                Activate();
            }
        }
    }

    private (string Name, ClickTargetSpec Spec)? ShowEditClickItemDialog(
        string currentName,
        ClickTargetSpec initialSpec,
        PickedScreenPoint? pickedPoint,
        bool isAddMode)
    {
        var dlg = new EditClickItemDialog(
            currentName: currentName,
            initialSpec: initialSpec,
            pickedPoint: pickedPoint,
            isAddMode: isAddMode,
            repickAsyncHandler: PickScreenPointWithHiddenWindowAsync)
        {
            Owner = this,
        };
        return dlg.ShowDialog() == true ? (dlg.ResultName, dlg.ResultSpec) : null;
    }

    private async void OnAddClickButtonClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsReadOnly) return;
        AddMenuPopup.IsOpen = false;
        SettingsMenuPopup.IsOpen = false;
        await _viewModel.AddClickItemFlowAsync();
    }

    private void OnItemNameAreaMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && sender is FrameworkElement { DataContext: HotkeyItemViewModel item })
        {
            _viewModel.HandleItemNameDoubleClick(item);
            e.Handled = true;
        }
    }

    private string? ShowExportConfigDialog()
    {
        var dialog = new SaveFileDialog
        {
            Title = Strings.Get("Dialog.Export.Title"),
            Filter = Strings.Get("Dialog.JsonFilter"),
            DefaultExt = ".json",
            FileName = $"winhotkey-backup-{DateTime.Now:yyyyMMdd}.json",
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private string? ShowImportConfigDialog()
    {
        var dialog = new OpenFileDialog
        {
            Title = Strings.Get("Dialog.Import.Title"),
            Filter = Strings.Get("Dialog.JsonFilter"),
            Multiselect = false,
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private ConfigImportMode? ShowChooseImportModeDialog()
    {
        var result = MessageBox.Show(
            this,
            Strings.Get("Dialog.ImportMode.Message"),
            Strings.Get("Dialog.ImportMode.Title"),
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question,
            MessageBoxResult.Yes);

        return result switch
        {
            MessageBoxResult.Yes => ConfigImportMode.Merge,
            MessageBoxResult.No => ConfigImportMode.Replace,
            _ => null,
        };
    }

    private void OnSettingsButtonClick(object sender, RoutedEventArgs e)
    {
        if (Environment.TickCount64 - _lastSettingsPopupClosedTicks < 180)
            return;

        _viewModel.CancelActiveRecordingIfAny();
        var popupBg = TryFindResource("SolidBackgroundFillColorBaseBrush") as Brush
            ?? (Background is SolidColorBrush sb && sb.Color.A > 0 ? Background : SystemColors.WindowBrush);
        SettingsMenuPopupBorder.Background = popupBg;
        SettingsMenuPopup.IsOpen = !SettingsMenuPopup.IsOpen;
    }

    private void OnSettingsMenuPopupClosed(object? sender, EventArgs e)
    {
        _lastSettingsPopupClosedTicks = Environment.TickCount64;
    }

    private void OnSelectKoreanFromPopupClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SetLanguageCommand.CanExecute(Strings.CodeKorean))
            _viewModel.SetLanguageCommand.Execute(Strings.CodeKorean);
    }

    private void OnSelectEnglishFromPopupClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SetLanguageCommand.CanExecute(Strings.CodeEnglish))
            _viewModel.SetLanguageCommand.Execute(Strings.CodeEnglish);
    }

    private void OnExportConfigFromPopupClick(object sender, RoutedEventArgs e)
    {
        SettingsMenuPopup.IsOpen = false;
        if (_viewModel.ExportConfigCommand.CanExecute(null))
            _viewModel.ExportConfigCommand.Execute(null);
    }

    private void OnImportConfigFromPopupClick(object sender, RoutedEventArgs e)
    {
        SettingsMenuPopup.IsOpen = false;
        if (_viewModel.ImportConfigCommand.CanExecute(null))
            _viewModel.ImportConfigCommand.Execute(null);
    }

    private void OnResetSettingsFromPopupClick(object sender, RoutedEventArgs e)
    {
        SettingsMenuPopup.IsOpen = false;
        if (_viewModel.ResetAllSettingsCommand.CanExecute(null))
            _viewModel.ResetAllSettingsCommand.Execute(null);
    }

    private bool ShowConfirmBatchDeleteDialog(IReadOnlyList<string> itemNames)
    {
        var message = BatchDeletePreviewFormatter.Format(itemNames);
        var result = MessageBox.Show(
            this,
            message,
            Strings.Get("Dialog.BatchDelete.Title"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }

    private bool ShowConfirmResetSettingsDialog()
    {
        var result = MessageBox.Show(
            this,
            Strings.Get("Dialog.ResetSettings.Message"),
            Strings.Get("Dialog.ResetSettings.Title"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }

    private bool ShowConfirmOpenStartupSettingsDialog()
    {
        var result = MessageBox.Show(
            this,
            Strings.Get("Dialog.StartupSettings.Message"),
            Strings.Get("Dialog.StartupSettings.Title"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Information,
            MessageBoxResult.Yes);

        return result == MessageBoxResult.Yes;
    }

    private void ResetWindowToDefaultBounds()
    {
        // 최대화 상태에서 RestoreBounds 오염을 막기 위해 반드시 WindowState = Normal 선행
        WindowState = WindowState.Normal;

        const double defaultWidth = 740;
        const double defaultHeight = 490;
        var workArea = SystemParameters.WorkArea;
        Width = defaultWidth;
        Height = defaultHeight;
        Left = workArea.Left + Math.Max(0, (workArea.Width - defaultWidth) / 2.0);
        Top = workArea.Top + Math.Max(0, (workArea.Height - defaultHeight) / 2.0);
    }

    private void SyncSelectionAfterReorder(
        IReadOnlyList<HotkeyItemViewModel> selectedItems,
        HotkeyItemViewModel? focusTarget)
    {
        _isSyncingListSelection = true;
        try
        {
            ItemsListBox.SelectedItems.Clear();
            foreach (var item in selectedItems)
            {
                if (ItemsListBox.Items.Contains(item))
                    ItemsListBox.SelectedItems.Add(item);
            }
        }
        finally
        {
            _isSyncingListSelection = false;
        }

        if (focusTarget is null || !ItemsListBox.Items.Contains(focusTarget))
            return;

        ItemsListBox.ScrollIntoView(focusTarget);
        ItemsListBox.UpdateLayout();

        if (ItemsListBox.ItemContainerGenerator.ContainerFromItem(focusTarget) is ListBoxItem container)
        {
            container.BringIntoView();
            container.Focus();
            Keyboard.Focus(container);
        }
        else
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (ItemsListBox.ItemContainerGenerator.ContainerFromItem(focusTarget) is ListBoxItem deferred)
                {
                    deferred.BringIntoView();
                    deferred.Focus();
                    Keyboard.Focus(deferred);
                }
            });
        }
    }

    private void OnItemsListBoxSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isSyncingListSelection) return;
        _viewModel.UpdateSelectedItems(ItemsListBox.SelectedItems.OfType<HotkeyItemViewModel>());
    }

    private void OnItemsListBoxPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        ResetReorderDragState();

        if (_viewModel.IsReadOnly ||
            _viewModel.IsRecordingActive ||
            e.ClickCount != 1 ||
            Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }

        var source = e.OriginalSource as DependencyObject;
        var listBoxItem = FindAncestor<ListBoxItem>(source);
        if (listBoxItem is null || listBoxItem.DataContext is not HotkeyItemViewModel item)
            return;

        if (IsInteractiveDescendant(source, listBoxItem))
            return;

        _reorderDragStartPoint = e.GetPosition(ItemsListBox);
        _reorderDragCandidateItem = item;

        // 이미 다중 선택된 항목 중 하나를 클릭할 때 즉시 축소하지 않고 드래그 여부를 기다리되 키보드 포커스는 유지
        if (ItemsListBox.SelectedItems.Count > 1 && listBoxItem.IsSelected)
        {
            _pendingCollapseSelectionItem = item;
            listBoxItem.Focus();
            Keyboard.Focus(listBoxItem);
            e.Handled = true;
        }
    }

    private void OnItemsListBoxPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_reorderDragStartPoint is null || _reorderDragCandidateItem is null || _isInternalReordering)
            return;

        if (e.LeftButton != MouseButtonState.Pressed || _viewModel.IsReadOnly || _viewModel.IsRecordingActive)
        {
            ResetReorderDragState();
            return;
        }

        var currentPos = e.GetPosition(ItemsListBox);
        var delta = currentPos - _reorderDragStartPoint.Value;
        var minX = Math.Max(MinReorderDragDistance, SystemParameters.MinimumHorizontalDragDistance);
        var minY = Math.Max(MinReorderDragDistance, SystemParameters.MinimumVerticalDragDistance);

        if (Math.Abs(delta.X) < minX && Math.Abs(delta.Y) < minY)
            return;

        var selectedSet = ItemsListBox.SelectedItems.OfType<HotkeyItemViewModel>().ToHashSet();
        Guid[] movingIds = selectedSet.Contains(_reorderDragCandidateItem) && selectedSet.Count > 0
            ? _viewModel.Items.Where(selectedSet.Contains).Select(x => x.Id).ToArray()
            : [_reorderDragCandidateItem.Id];

        if (movingIds.Length == 0)
        {
            ResetReorderDragState();
            return;
        }

        var data = new DataObject(InternalReorderDataFormat, movingIds);
        _isInternalReordering = true;
        _pendingCollapseSelectionItem = null;
        try
        {
            DragDrop.DoDragDrop(ItemsListBox, data, DragDropEffects.Move);
        }
        finally
        {
            _isInternalReordering = false;
            HideReorderInsertionLine();
            ResetReorderDragState();
        }
    }

    private void OnItemsListBoxPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_pendingCollapseSelectionItem is { } collapseItem && !_isInternalReordering)
        {
            SyncSelectionAfterReorder([collapseItem], collapseItem);
            _viewModel.UpdateSelectedItems([collapseItem]);
        }

        ResetReorderDragState();
    }

    private void OnItemsListBoxDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(InternalReorderDataFormat))
            return;

        e.Handled = true;

        if (_viewModel.IsReadOnly || _viewModel.IsRecordingActive)
        {
            e.Effects = DragDropEffects.None;
            HideReorderInsertionLine();
            return;
        }

        e.Effects = DragDropEffects.Move;
        var pos = e.GetPosition(ItemsListBox);
        TryAutoScrollListBox(pos);

        var (_, lineY) = CalculateReorderDropTarget(pos);
        ShowReorderInsertionLine(lineY);
    }

    private void OnItemsListBoxDragLeave(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(InternalReorderDataFormat))
            return;

        var pos = e.GetPosition(ItemsListBox);
        if (pos.X < 0 || pos.Y < 0 || pos.X > ItemsListBox.ActualWidth || pos.Y > ItemsListBox.ActualHeight)
            HideReorderInsertionLine();
    }

    private void OnItemsListBoxDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(InternalReorderDataFormat))
            return;

        e.Handled = true;
        HideReorderInsertionLine();

        if (_viewModel.IsReadOnly || _viewModel.IsRecordingActive)
            return;

        if (e.Data.GetData(InternalReorderDataFormat) is not Guid[] movingIds || movingIds.Length == 0)
            return;

        var (insertBeforeIndex, _) = CalculateReorderDropTarget(e.GetPosition(ItemsListBox));
        _viewModel.ReorderItems(movingIds, insertBeforeIndex);
    }

    private void OnItemsListBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Alt &&
            e.Key == Key.System &&
            (e.SystemKey is Key.Up or Key.Down))
        {
            if (!_viewModel.IsReadOnly && !_viewModel.IsRecordingActive && IsListKeyboardShortcutAllowed(e))
            {
                _viewModel.MoveSelectedItemsByStep(e.SystemKey == Key.Up ? -1 : 1);
                e.Handled = true;
            }
        }
    }

    private void OnItemsListBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete &&
            Keyboard.Modifiers == ModifierKeys.None &&
            !_viewModel.IsReadOnly &&
            !_viewModel.IsRecordingActive &&
            IsListKeyboardShortcutAllowed(e))
        {
            if (_viewModel.RemoveSelectedCommand.CanExecute(null))
            {
                _viewModel.RemoveSelectedCommand.Execute(null);
                e.Handled = true;
            }
        }
    }

    private bool IsListKeyboardShortcutAllowed(KeyEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        var focused = Keyboard.FocusedElement as DependencyObject;

        if (IsInteractiveControlOrChild(source) || IsInteractiveControlOrChild(focused))
            return false;

        return IsWithinItemsListBox(source) || IsWithinItemsListBox(focused);
    }

    private bool IsWithinItemsListBox(DependencyObject? node)
    {
        var current = node;
        while (current is not null)
        {
            if (ReferenceEquals(current, ItemsListBox))
                return true;
            current = GetParentObject(current);
        }
        return false;
    }

    private bool IsInteractiveControlOrChild(DependencyObject? node)
    {
        var current = node;
        while (current is not null && !ReferenceEquals(current, ItemsListBox))
        {
            if (current is HotkeyRecorderBox or ButtonBase or TextBoxBase)
                return true;
            current = GetParentObject(current);
        }
        return false;
    }

    private static bool IsInteractiveDescendant(DependencyObject? source, DependencyObject stopAt)
    {
        var current = source;
        while (current is not null && !ReferenceEquals(current, stopAt))
        {
            if (current is HotkeyRecorderBox or ButtonBase or TextBoxBase or ScrollBar or Thumb)
                return true;
            current = GetParentObject(current);
        }
        return false;
    }

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        var current = node;
        while (current is not null)
        {
            if (current is T match)
                return match;
            current = GetParentObject(current);
        }
        return null;
    }

    private static DependencyObject? GetParentObject(DependencyObject child)
    {
        if (child is Visual or Visual3D)
        {
            var visualParent = VisualTreeHelper.GetParent(child);
            if (visualParent is not null)
                return visualParent;
        }

        if (child is ContentElement ce)
        {
            var parent = ContentOperations.GetParent(ce);
            if (parent is not null)
                return parent;
            if (ce is FrameworkContentElement fce)
                return fce.Parent;
        }

        if (child is FrameworkElement fe)
            return fe.Parent;

        return null;
    }

    private void TryAutoScrollListBox(Point posInListBox)
    {
        var scrollViewer = FindDescendant<ScrollViewer>(ItemsListBox);
        if (scrollViewer is null || scrollViewer.ScrollableHeight <= 0)
            return;

        var isItemScrolling = scrollViewer.CanContentScroll;
        var throttleMs = isItemScrolling ? AutoScrollItemThrottleMs : AutoScrollPixelThrottleMs;
        var now = Environment.TickCount64;
        if (now - _lastAutoScrollTicks < throttleMs)
            return;

        var step = isItemScrolling ? AutoScrollItemStep : AutoScrollPixelStep;

        if (posInListBox.Y < AutoScrollEdgeMargin && scrollViewer.VerticalOffset > 0)
        {
            scrollViewer.ScrollToVerticalOffset(Math.Max(0, scrollViewer.VerticalOffset - step));
            _lastAutoScrollTicks = now;
        }
        else if (posInListBox.Y > ItemsListBox.ActualHeight - AutoScrollEdgeMargin &&
                 scrollViewer.VerticalOffset < scrollViewer.ScrollableHeight)
        {
            scrollViewer.ScrollToVerticalOffset(
                Math.Min(scrollViewer.ScrollableHeight, scrollViewer.VerticalOffset + step));
            _lastAutoScrollTicks = now;
        }
    }

    private (int InsertBeforeIndex, double LineY) CalculateReorderDropTarget(Point posInListBox)
    {
        var count = ItemsListBox.Items.Count;
        if (count == 0)
            return (0, 2);

        int? firstRealizedIdx = null;
        double firstRealizedTop = 0;
        int? lastRealizedIdx = null;
        double lastRealizedBottom = 0;

        for (var i = 0; i < count; i++)
        {
            if (ItemsListBox.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem container ||
                !container.IsVisible || container.ActualHeight <= 0)
            {
                continue;
            }

            var top = container.TranslatePoint(new Point(0, 0), ItemsListBox).Y;
            var bottom = top + container.ActualHeight;
            var mid = top + (container.ActualHeight / 2.0);

            if (firstRealizedIdx is null)
            {
                firstRealizedIdx = i;
                firstRealizedTop = top;
            }

            lastRealizedIdx = i;
            lastRealizedBottom = bottom;

            if (posInListBox.Y < mid)
                return (i, ClampLineY(top));

            if (posInListBox.Y <= bottom)
                return (i + 1, ClampLineY(bottom));
        }

        if (firstRealizedIdx is not null && posInListBox.Y < firstRealizedTop)
            return (firstRealizedIdx.Value, ClampLineY(firstRealizedTop));

        if (lastRealizedIdx is not null)
            return (lastRealizedIdx.Value + 1, ClampLineY(lastRealizedBottom));

        return (count, ClampLineY(ItemsListBox.ActualHeight - 3));
    }

    private double ClampLineY(double rawY) =>
        Math.Clamp(rawY, 1, Math.Max(1, ItemsListBox.ActualHeight - 3));

    private void ShowReorderInsertionLine(double lineY)
    {
        var scrollViewer = FindDescendant<ScrollViewer>(ItemsListBox);
        var rightMargin = scrollViewer?.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 20.0 : 8.0;
        ReorderInsertionLine.Margin = new Thickness(8, Math.Max(0, lineY - 1.25), rightMargin, 0);
        ReorderInsertionLine.Visibility = Visibility.Visible;
    }

    private void HideReorderInsertionLine()
    {
        ReorderInsertionLine.Visibility = Visibility.Collapsed;
    }

    private void ResetReorderDragState()
    {
        _reorderDragStartPoint = null;
        _reorderDragCandidateItem = null;
        _pendingCollapseSelectionItem = null;
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                return match;

            var nested = FindDescendant<T>(child);
            if (nested is not null)
                return nested;
        }
        return null;
    }

    private void OnAddButtonClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsReadOnly) return;

        // StaysOpen="False" 팝업이 방금 '+' 클릭으로 닫혔으면 즉시 재오픈하지 않음
        if (Environment.TickCount64 - _lastAddPopupClosedTicks < 180)
            return;

        _viewModel.CancelActiveRecordingIfAny();
        var popupBg = TryFindResource("SolidBackgroundFillColorBaseBrush") as Brush
            ?? (Background is SolidColorBrush sb && sb.Color.A > 0 ? Background : SystemColors.WindowBrush);
        AddMenuPopupBorder.Background = popupBg;
        AddMenuPopup.IsOpen = !AddMenuPopup.IsOpen;
    }

    private void OnAddMenuPopupClosed(object? sender, EventArgs e)
    {
        _lastAddPopupClosedTicks = Environment.TickCount64;
    }

    private async void OnAddMenuPopupOpened(object? sender, EventArgs e)
    {
        _viewModel.AppSearchQuery = string.Empty;
        AppSearchTextBox.Focus();
        Keyboard.Focus(AppSearchTextBox);

        await _viewModel.LoadInstalledAppsAsync();
        if (InstalledAppsListBox.Items.Count > 0)
            InstalledAppsListBox.ScrollIntoView(InstalledAppsListBox.Items[0]);
    }

    private void OnBrowseFolderFromPopupClick(object sender, RoutedEventArgs e)
    {
        AddMenuPopup.IsOpen = false;
        if (_viewModel.AddFolderCommand.CanExecute(null))
            _viewModel.AddFolderCommand.Execute(null);
    }

    private void OnBrowseAppFileFromPopupClick(object sender, RoutedEventArgs e)
    {
        AddMenuPopup.IsOpen = false;
        if (_viewModel.AddAppFileCommand.CanExecute(null))
            _viewModel.AddAppFileCommand.Execute(null);
    }

    private void OnAddUrlFromPopupClick(object sender, RoutedEventArgs e)
    {
        AddMenuPopup.IsOpen = false;
        if (_viewModel.AddUrlCommand.CanExecute(null))
            _viewModel.AddUrlCommand.Execute(null);
    }

    private void OnInstalledAppItemClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: InstalledAppInfo app })
        {
            SelectInstalledApp(app);
            e.Handled = true;
        }
    }

    private void OnAppSearchPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            AddMenuPopup.IsOpen = false;
            e.Handled = true;
        }
        else if (e.Key == Key.Down && InstalledAppsListBox.Items.Count > 0)
        {
            InstalledAppsListBox.SelectedIndex = 0;
            if (InstalledAppsListBox.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem firstItem)
                firstItem.Focus();
            else
                InstalledAppsListBox.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && InstalledAppsListBox.Items.Count > 0)
        {
            if (InstalledAppsListBox.Items[0] is InstalledAppInfo first)
                SelectInstalledApp(first);
            e.Handled = true;
        }
    }

    private void OnInstalledAppsListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            AddMenuPopup.IsOpen = false;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && InstalledAppsListBox.SelectedItem is InstalledAppInfo app)
        {
            SelectInstalledApp(app);
            e.Handled = true;
        }
    }

    private void SelectInstalledApp(InstalledAppInfo app)
    {
        AddMenuPopup.IsOpen = false;
        _viewModel.AddInstalledApp(app);
    }

    private bool ShowConfirmWarningDialog(string warningMessage)
    {
        var result = MessageBox.Show(
            this,
            warningMessage,
            Strings.Get("Dialog.Warning.Title"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }

    private void OnRecordingCaptureChanged(bool shouldCapture)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (shouldCapture && IsVisible && _viewModel.IsRecordingActive && hwnd != nint.Zero)
            _viewModel.SetRecordingMouseIntercept(true, hwnd);
        else
            _viewModel.SetRecordingMouseIntercept(false, nint.Zero);
    }

    private void OnWindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        // 녹화 중이 아닐 때 창 어디든 클릭하면 외부 마우스 시도 경고 팝업 즉시 닫기
        if (!_viewModel.IsRecordingActive)
        {
            _viewModel.DismissAllOutsideMouseWarnings();
            return;
        }

        // 마우스 측면·휠 버튼은 WH_MOUSE_LL 녹화 가로채기 모드에서 Down+Up 쌍으로 흡수·처리됨
        if (e.ChangedButton is MouseButton.XButton1 or MouseButton.XButton2 or MouseButton.Middle)
        {
            e.Handled = true;
            return;
        }

        // 일반 좌/우클릭: 현재 녹화 중인 단축키 칸 내부 좌클릭만 유지, 그 외 영역은 첫 클릭 소비 후 조용히 취소
        if (e.ChangedButton == MouseButton.Left && IsPointInsideRecordingRecorderBox(e.GetPosition(this)))
        {
            e.Handled = true;
            return;
        }

        e.Handled = true;
        _viewModel.CancelActiveRecordingIfAny();
    }

    private bool IsPointInsideRecordingRecorderBox(Point windowPoint)
    {
        if (VisualTreeHelper.HitTest(this, windowPoint)?.VisualHit is not DependencyObject hit)
            return false;

        var current = hit;
        while (current is not null)
        {
            if (current is HotkeyRecorderBox { DataContext: HotkeyItemViewModel { IsRecording: true } })
                return true;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        PersistCurrentWindowBounds();
        _viewModel.SetRecordingMouseIntercept(false, nint.Zero);

        if (_allowClose)
            return;

        // X 버튼은 항상 트레이로 숨기기 (PRD F-01)
        e.Cancel = true;
        _viewModel.CancelActiveRecordingIfAny();
        Hide();

        if (_viewModel.MarkTrayHintShownIfNeeded())
            _onHiddenToTrayFirstTime();
    }

    private void OnWindowActivated(object? sender, EventArgs e)
    {
        _viewModel.OnWindowActivated();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        _viewModel.HandleWindowDeactivated();
    }

    private void OnWindowDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(InternalReorderDataFormat))
        {
            e.Effects = DragDropEffects.None;
            HideReorderInsertionLine();
            e.Handled = true;
            return;
        }

        if (_viewModel.IsReadOnly)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        if (e.Data.GetDataPresent(DataFormats.FileDrop) ||
            e.Data.GetDataPresent(DataFormats.UnicodeText) ||
            e.Data.GetDataPresent(DataFormats.Text))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        }
    }

    private void OnWindowDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(InternalReorderDataFormat))
        {
            HideReorderInsertionLine();
            e.Handled = true;
            return;
        }

        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _viewModel.HandleDroppedPaths(files);
            e.Handled = true;
        }
        else if (e.Data.GetDataPresent(DataFormats.UnicodeText) &&
                 e.Data.GetData(DataFormats.UnicodeText) is string unicodeText)
        {
            _viewModel.HandleDroppedUrlText(unicodeText);
            e.Handled = true;
        }
        else if (e.Data.GetDataPresent(DataFormats.Text) &&
                 e.Data.GetData(DataFormats.Text) is string text)
        {
            _viewModel.HandleDroppedUrlText(text);
            e.Handled = true;
        }
    }
}
