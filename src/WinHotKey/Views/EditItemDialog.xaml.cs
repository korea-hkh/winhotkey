using System.Windows;
using Microsoft.Win32;
using WinHotKey.Core;
using WinHotKey.Core.Config;

namespace WinHotKey.Views;

public partial class EditItemDialog : Window
{
    private readonly IEnumerable<HotkeyItemModel> _allItems;
    private readonly Guid _editingId;

    public string ResultName { get; private set; } = string.Empty;
    public string ResultPath { get; private set; } = string.Empty;

    public EditItemDialog(
        string currentName,
        string currentPath,
        IEnumerable<HotkeyItemModel> allItems,
        Guid editingId)
    {
        InitializeComponent();
        _allItems = allItems;
        _editingId = editingId;

        NameTextBox.Text = currentName;
        PathTextBox.Text = currentPath;
        Loaded += (_, _) =>
        {
            NameTextBox.Focus();
            NameTextBox.SelectAll();
        };
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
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
            ShowError("폴더 경로를 입력해 주세요.");
            return;
        }

        if (string.IsNullOrWhiteSpace(name))
            name = PathNormalizer.GetDefaultDisplayName(path);

        // 다른 항목과 중복 경로 판정 (PRD F-02)
        foreach (var other in _allItems)
        {
            if (other.Id == _editingId) continue;
            if (PathNormalizer.AreEqual(other.TargetPath, path))
            {
                ShowError($"이미 등록된 폴더입니다 ('{other.Name}').");
                return;
            }
        }

        ResultName = name;
        ResultPath = path;
        DialogResult = true;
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
