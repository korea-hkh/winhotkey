using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using WinHotKey.Core;
using WinHotKey.Core.Localization;
using WinHotKey.Services;

namespace WinHotKey.Views;

public partial class EditClickItemDialog : Window
{
    private readonly Func<Task<PickedScreenPoint?>> _repickAsyncHandler;
    private PickedScreenPoint? _lastPickedPoint;
    private bool _initializing;

    public string ResultName { get; private set; } = string.Empty;
    public ClickTargetSpec ResultSpec { get; private set; } = new(ClickCoordinateMode.Screen, 0, 0);

    public EditClickItemDialog(
        string currentName,
        ClickTargetSpec initialSpec,
        PickedScreenPoint? pickedPoint,
        bool isAddMode,
        Func<Task<PickedScreenPoint?>> repickAsyncHandler)
    {
        InitializeComponent();
        _repickAsyncHandler = repickAsyncHandler;
        _lastPickedPoint = pickedPoint;

        Title = isAddMode
            ? Strings.Get("ClickDialog.Title.Add")
            : Strings.Get("ClickDialog.Title.Edit");

        _initializing = true;
        try
        {
            NameTextBox.Text = currentName;
            SelectComboTag(ModeComboBox, initialSpec.Mode == ClickCoordinateMode.ActiveWindow ? "activeWindow" : "screen");
            CoordXTextBox.Text = initialSpec.X.ToString(CultureInfo.InvariantCulture);
            CoordYTextBox.Text = initialSpec.Y.ToString(CultureInfo.InvariantCulture);
            SelectComboTag(ButtonComboBox, initialSpec.Button switch
            {
                ClickMouseButton.DoubleLeft => "doubleLeft",
                ClickMouseButton.Right => "right",
                _ => "left",
            });
            RestoreCursorCheckBox.IsChecked = initialSpec.RestoreCursor;
        }
        finally
        {
            _initializing = false;
        }

        Loaded += (_, _) =>
        {
            NameTextBox.Focus();
            NameTextBox.SelectAll();
        };
    }

    private void OnModeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || _lastPickedPoint is null)
            return;

        var mode = GetSelectedMode();
        if (mode == ClickCoordinateMode.ActiveWindow &&
            _lastPickedPoint.WindowOffsetX.HasValue &&
            _lastPickedPoint.WindowOffsetY.HasValue)
        {
            CoordXTextBox.Text = _lastPickedPoint.WindowOffsetX.Value.ToString(CultureInfo.InvariantCulture);
            CoordYTextBox.Text = _lastPickedPoint.WindowOffsetY.Value.ToString(CultureInfo.InvariantCulture);
        }
        else if (mode == ClickCoordinateMode.Screen)
        {
            CoordXTextBox.Text = _lastPickedPoint.AbsoluteX.ToString(CultureInfo.InvariantCulture);
            CoordYTextBox.Text = _lastPickedPoint.AbsoluteY.ToString(CultureInfo.InvariantCulture);
        }
        HideError();
    }

    private async void OnRepickClick(object sender, RoutedEventArgs e)
    {
        Hide();
        PickedScreenPoint? picked = null;
        try
        {
            picked = await _repickAsyncHandler();
        }
        finally
        {
            Show();
            Activate();
        }

        if (picked is null)
            return;

        _lastPickedPoint = picked;
        var mode = GetSelectedMode();
        if (mode == ClickCoordinateMode.ActiveWindow &&
            picked.WindowOffsetX.HasValue &&
            picked.WindowOffsetY.HasValue)
        {
            CoordXTextBox.Text = picked.WindowOffsetX.Value.ToString(CultureInfo.InvariantCulture);
            CoordYTextBox.Text = picked.WindowOffsetY.Value.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            if (mode == ClickCoordinateMode.ActiveWindow)
                SelectComboTag(ModeComboBox, "screen");
            CoordXTextBox.Text = picked.AbsoluteX.ToString(CultureInfo.InvariantCulture);
            CoordYTextBox.Text = picked.AbsoluteY.ToString(CultureInfo.InvariantCulture);
        }
        HideError();
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(CoordXTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ||
            !int.TryParse(CoordYTextBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var y))
        {
            ShowError(Strings.Get("Click.Error.InvalidCoord"));
            return;
        }

        if (x < ClickTargetSpec.MinCoordinate || x > ClickTargetSpec.MaxCoordinate ||
            y < ClickTargetSpec.MinCoordinate || y > ClickTargetSpec.MaxCoordinate)
        {
            ShowError(Strings.Get("Click.Error.InvalidCoord"));
            return;
        }

        var mode = GetSelectedMode();
        if (mode == ClickCoordinateMode.ActiveWindow && (x < 0 || y < 0))
        {
            ShowError(Strings.Get("Click.Error.ActiveWindowNonNegative"));
            return;
        }

        var button = GetSelectedButton();
        var restore = RestoreCursorCheckBox.IsChecked ?? true;
        var spec = new ClickTargetSpec(mode, x, y, button, restore);

        var name = NameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = spec.GetDefaultDisplayName();

        ResultName = name;
        ResultSpec = spec;
        DialogResult = true;
    }

    private ClickCoordinateMode GetSelectedMode()
    {
        var tag = (ModeComboBox.SelectedItem as ComboBoxItem)?.Tag as string;
        return string.Equals(tag, "activeWindow", StringComparison.OrdinalIgnoreCase)
            ? ClickCoordinateMode.ActiveWindow
            : ClickCoordinateMode.Screen;
    }

    private ClickMouseButton GetSelectedButton()
    {
        var tag = (ButtonComboBox.SelectedItem as ComboBoxItem)?.Tag as string;
        return tag switch
        {
            "doubleLeft" => ClickMouseButton.DoubleLeft,
            "right" => ClickMouseButton.Right,
            _ => ClickMouseButton.Left,
        };
    }

    private static void SelectComboTag(ComboBox combo, string targetTag)
    {
        foreach (var obj in combo.Items)
        {
            if (obj is ComboBoxItem item &&
                string.Equals(item.Tag as string, targetTag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        combo.SelectedIndex = 0;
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
