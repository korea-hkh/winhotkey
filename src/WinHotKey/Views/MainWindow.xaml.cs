using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using WinHotKey.Core.Config;
using WinHotKey.Services;
using WinHotKey.ViewModels;

namespace WinHotKey.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly Action _onHiddenToTrayFirstTime;
    private bool _allowClose;

    public MainWindow(MainViewModel viewModel, Action onHiddenToTrayFirstTime)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _onHiddenToTrayFirstTime = onHiddenToTrayFirstTime;
        DataContext = _viewModel;

        _viewModel.BrowseFolderDialogHandler = ShowBrowseFolderDialog;
        _viewModel.BrowseAppFileDialogHandler = ShowBrowseAppFileDialog;
        _viewModel.EditItemDialogHandler = ShowEditItemDialog;
        _viewModel.ConfirmWarningDialogHandler = ShowConfirmWarningDialog;
        _viewModel.ScrollToItemHandler = item => ItemsListBox.ScrollIntoView(item);

        // 창이 열릴 때 설치된 앱 목록을 백그라운드로 미리 캐싱해 '+' 클릭 시 즉시 표시
        Loaded += (_, _) => _ = _viewModel.LoadInstalledAppsAsync();
    }

    public void AllowCloseForShutdown()
    {
        _allowClose = true;
    }

    private string? ShowBrowseFolderDialog()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "단축키로 등록할 폴더 선택",
            Multiselect = false,
        };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }

    private string? ShowBrowseAppFileDialog()
    {
        var dialog = new OpenFileDialog
        {
            Title = "단축키로 등록할 프로그램(.exe / .lnk) 선택",
            Filter = "응용프로그램 (*.exe;*.lnk)|*.exe;*.lnk|모든 파일 (*.*)|*.*",
            Multiselect = false,
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private (string Name, string Path)? ShowEditItemDialog(
        string currentName,
        string currentPath,
        bool isApp,
        IEnumerable<HotkeyItemModel> allItems,
        Guid editingId)
    {
        var dlg = new EditItemDialog(currentName, currentPath, isApp, allItems, editingId)
        {
            Owner = this,
        };
        return dlg.ShowDialog() == true ? (dlg.ResultName, dlg.ResultPath) : null;
    }

    private void OnAddButtonClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsReadOnly) return;

        _viewModel.CancelActiveRecordingIfAny();
        var popupBg = TryFindResource("SolidBackgroundFillColorBaseBrush") as Brush
            ?? (Background is SolidColorBrush sb && sb.Color.A > 0 ? Background : SystemColors.WindowBrush);
        AddMenuPopupBorder.Background = popupBg;
        AddMenuPopup.IsOpen = !AddMenuPopup.IsOpen;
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
            "단축키 충돌 경고",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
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

        if (e.Data.GetDataPresent(DataFormats.FileDrop))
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
    }
}
