using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WinHotKey.Core;
using WinHotKey.Core.Config;

namespace WinHotKey.Views;

public partial class EditItemDialog : Window
{
    private readonly IEnumerable<HotkeyItemModel> _allItems;
    private readonly Guid _editingId;
    private readonly bool _isApp;

    public string ResultName { get; private set; } = string.Empty;
    public string ResultPath { get; private set; } = string.Empty;
    public string? ResultLaunchMode { get; private set; }

    public EditItemDialog(
        string currentName,
        string currentPath,
        bool isApp,
        string? currentLaunchMode,
        IEnumerable<HotkeyItemModel> allItems,
        Guid editingId)
    {
        InitializeComponent();
        _isApp = isApp;
        _allItems = allItems;
        _editingId = editingId;

        if (_isApp)
        {
            Title = "응용프로그램 편집";
            PathLabelTextBlock.Text = "응용프로그램 경로 또는 앱 식별자 (shell:AppsFolder\\...)";
        }

        NameTextBox.Text = currentName;
        PathTextBox.Text = currentPath;
        SelectLaunchMode(currentLaunchMode);
        Loaded += (_, _) =>
        {
            NameTextBox.Focus();
            NameTextBox.SelectAll();
        };
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        if (_isApp)
        {
            var fileDialog = new OpenFileDialog
            {
                Title = "실행할 응용프로그램 선택",
                Filter = "실행 파일 (*.exe;*.lnk)|*.exe;*.lnk|모든 파일 (*.*)|*.*",
                Multiselect = false,
            };

            if (fileDialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(fileDialog.FileName))
            {
                PathTextBox.Text = fileDialog.FileName;
                if (string.IsNullOrWhiteSpace(NameTextBox.Text))
                    NameTextBox.Text = Path.GetFileNameWithoutExtension(fileDialog.FileName);
                HideError();
            }
            return;
        }

        var dialog = new OpenFolderDialog
        {
            Title = "단축키로 열 폴더 선택",
            Multiselect = false,
        };

        var expanded = PathNormalizer.Expand(PathTextBox.Text);
        if (Directory.Exists(expanded))
            dialog.InitialDirectory = expanded;

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            PathTextBox.Text = dialog.FolderName;
            if (string.IsNullOrWhiteSpace(NameTextBox.Text))
                NameTextBox.Text = PathNormalizer.GetDefaultDisplayName(dialog.FolderName);
            HideError();
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var name = NameTextBox.Text.Trim();
        var path = PathTextBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(path))
        {
            ShowError(_isApp ? "응용프로그램 경로를 입력해 주세요." : "폴더 경로를 입력해 주세요.");
            return;
        }

        if (string.IsNullOrWhiteSpace(name))
            name = PathNormalizer.GetDefaultDisplayName(path);

        // 다른 항목과 중복 경로 판정 (PRD F-02)
        foreach (var other in _allItems)
        {
            if (other.Id == _editingId) continue;

            var isDup = _isApp && path.StartsWith(HotkeyItemModel.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase)
                ? string.Equals(other.TargetPath, path, StringComparison.OrdinalIgnoreCase)
                : PathNormalizer.AreEqual(other.TargetPath, path);

            if (isDup)
            {
                ShowError($"이미 등록된 대상입니다 ('{other.Name}').");
                return;
            }
        }

        ResultName = name;
        ResultPath = path;
        var selectedTag = (LaunchModeComboBox.SelectedItem as ComboBoxItem)?.Tag as string;
        ResultLaunchMode = string.IsNullOrWhiteSpace(selectedTag) ? null : selectedTag;
        DialogResult = true;
    }

    private void SelectLaunchMode(string? currentLaunchMode)
    {
        var target = currentLaunchMode ?? string.Empty;
        foreach (var obj in LaunchModeComboBox.Items)
        {
            if (obj is ComboBoxItem item &&
                string.Equals(item.Tag as string ?? string.Empty, target, StringComparison.OrdinalIgnoreCase))
            {
                LaunchModeComboBox.SelectedItem = item;
                return;
            }
        }
        LaunchModeComboBox.SelectedIndex = 0;
    }

    private void ShowError(string message)
    {
        ErrorTextBlock.Text = message;
        ErrorTextBlock.Visibility = Visibility.Visible;
    }

    private void HideError()
    {
        ErrorTextBlock.Text = string.Empty;
        ErrorTextBlock.Visibility = Visibility.Collapsed;
    }
}
