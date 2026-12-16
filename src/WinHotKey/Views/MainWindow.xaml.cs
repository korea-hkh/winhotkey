using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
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
    private readonly MainViewModel _viewModel;
    private readonly Action _onHiddenToTrayFirstTime;
    private bool _allowClose;
    private long _lastAddPopupClosedTicks;
    private long _lastSettingsPopupClosedTicks;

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
        _viewModel.ScrollToItemHandler = item => ItemsListBox.ScrollIntoView(item);
        _viewModel.RecordingCaptureChangedHandler = OnRecordingCaptureChanged;

        // 톱니바퀴 버튼 오른쪽 끝에 맞춰 바로 위에 팝업 표시 (MenuDropAlignment 무관)
        SettingsMenuPopup.CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
        {
            var x = targetSize.Width - popupSize.Width;
            var y = -popupSize.Height - 6;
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

    private void OnOpenSponsorFromTitleBarClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.OpenSponsorPageCommand.CanExecute(null))
            _viewModel.OpenSponsorPageCommand.Execute(null);
    }

    private void OnMinimizeWindowClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeRestoreWindowClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnCloseWindowClick(object sender, RoutedEventArgs e)
    {
        Close();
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
