using System.ComponentModel;
using System.Windows;
using Microsoft.Win32;
using WinHotKey.Core.Config;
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
        _viewModel.EditItemDialogHandler = ShowEditItemDialog;
        _viewModel.ConfirmWarningDialogHandler = ShowConfirmWarningDialog;
        _viewModel.ScrollToItemHandler = item => ItemsListBox.ScrollIntoView(item);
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

    private (string Name, string Path)? ShowEditItemDialog(
        string currentName,
        string currentPath,
        IEnumerable<HotkeyItemModel> allItems,
        Guid editingId)
    {
        var dlg = new EditItemDialog(currentName, currentPath, allItems, editingId)
        {
            Owner = this,
        };
        return dlg.ShowDialog() == true ? (dlg.ResultName, dlg.ResultPath) : null;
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
