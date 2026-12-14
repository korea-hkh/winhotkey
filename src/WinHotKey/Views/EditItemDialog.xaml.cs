using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WinHotKey.Core;
using WinHotKey.Core.Config;
using WinHotKey.Core.Localization;

namespace WinHotKey.Views;

public partial class EditItemDialog : Window
{
    private readonly IEnumerable<HotkeyItemModel> _allItems;
    private readonly Guid _editingId;
    private readonly string _itemType;
    private readonly bool _isAddUrlMode;
    private readonly bool _focusPathField;

    private bool IsApp => string.Equals(_itemType, HotkeyItemModel.TypeApp, StringComparison.OrdinalIgnoreCase);
    private bool IsUrl => string.Equals(_itemType, HotkeyItemModel.TypeUrl, StringComparison.OrdinalIgnoreCase);

    public string ResultName { get; private set; } = string.Empty;
    public string ResultPath { get; private set; } = string.Empty;
    public string? ResultLaunchMode { get; private set; }

    public EditItemDialog(
        string currentName,
        string currentPath,
        string itemType,
        string? currentLaunchMode,
        IEnumerable<HotkeyItemModel> allItems,
        Guid editingId,
        bool isAddUrlMode = false,
        bool focusPathField = false)
    {
        InitializeComponent();
        _itemType = itemType;
        _isAddUrlMode = isAddUrlMode;
        _focusPathField = focusPathField;
        _allItems = allItems;
        _editingId = editingId;

        if (IsUrl)
        {
            Title = _isAddUrlMode ? Strings.Get("EditDialog.Title.AddUrl") : Strings.Get("EditDialog.Title.EditUrl");
            PathLabelTextBlock.Text = Strings.Get("EditDialog.Label.UrlPath");
            BrowseButton.Visibility = Visibility.Collapsed;
            LaunchModeLabel.Visibility = Visibility.Collapsed;
            LaunchModeComboBox.Visibility = Visibility.Collapsed;
        }
        else if (IsApp)
        {
            Title = Strings.Get("EditDialog.Title.App");
            PathLabelTextBlock.Text = Strings.Get("EditDialog.Label.AppPath");
        }

        NameTextBox.Text = currentName;
        PathTextBox.Text = currentPath;
        SelectLaunchMode(currentLaunchMode);
        Loaded += (_, _) =>
        {
            var focusTarget = (_isAddUrlMode || _focusPathField) ? PathTextBox : NameTextBox;
            focusTarget.Focus();
            focusTarget.SelectAll();
        };
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        if (IsUrl) return;

        if (IsApp)
        {
            var fileDialog = new OpenFileDialog
            {
                Title = Strings.Get("EditDialog.BrowseApp.Title"),
                Filter = Strings.Get("EditDialog.BrowseApp.Filter"),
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
            Title = Strings.Get("EditDialog.BrowseFolder.Title"),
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

        if (IsUrl)
        {
            if (!UrlNormalizer.TryNormalize(path, out var safeUrl, out var urlError))
            {
                ShowError(urlError ?? Strings.Get("EditDialog.Error.InvalidUrl"));
                return;
            }

            path = safeUrl;
            if (string.IsNullOrWhiteSpace(name))
                name = UrlNormalizer.GetDefaultDisplayName(safeUrl);

            foreach (var other in _allItems)
            {
                if (other.Id == _editingId) continue;
                if (other.IsUrlType && UrlNormalizer.AreEqual(other.TargetPath, safeUrl))
                {
                    ShowError(Strings.Format("EditDialog.Error.DuplicateUrl", other.Name));
                    return;
                }
            }

            ResultName = name;
            ResultPath = path;
            ResultLaunchMode = null;
            DialogResult = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            ShowError(IsApp ? Strings.Get("EditDialog.Error.EmptyAppPath") : Strings.Get("EditDialog.Error.EmptyFolderPath"));
            return;
        }

        if (string.IsNullOrWhiteSpace(name))
            name = PathNormalizer.GetDefaultDisplayName(path);

        // 다른 항목과 중복 경로 판정 (PRD F-02)
        foreach (var other in _allItems)
        {
            if (other.Id == _editingId) continue;

            var isDup = IsApp && path.StartsWith(HotkeyItemModel.AppsFolderPrefix, StringComparison.OrdinalIgnoreCase)
                ? string.Equals(other.TargetPath, path, StringComparison.OrdinalIgnoreCase)
                : !other.IsUrlType && PathNormalizer.AreEqual(other.TargetPath, path);

            if (isDup)
            {
                ShowError(Strings.Format("EditDialog.Error.DuplicateTarget", other.Name));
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
