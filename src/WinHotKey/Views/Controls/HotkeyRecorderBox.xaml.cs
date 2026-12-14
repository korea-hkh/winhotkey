using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WinHotKey.Core;
using WinHotKey.ViewModels;

namespace WinHotKey.Views.Controls;

public partial class HotkeyRecorderBox : UserControl
{
    public HotkeyRecorderBox()
    {
        InitializeComponent();
    }

    private MainViewModel? FindMainViewModel()
    {
        return Window.GetWindow(this)?.DataContext as MainViewModel;
    }

    private HotkeyItemViewModel? ItemVm => DataContext as HotkeyItemViewModel;

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var vm = FindMainViewModel();
        var item = ItemVm;
        if (vm is null || item is null || vm.IsReadOnly || !item.IsSupportedFolderType)
            return;

        Focus();
        Keyboard.Focus(this);
        vm.BeginRecording(item);
        e.Handled = true;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var vm = FindMainViewModel();
        var item = ItemVm;
        if (vm is null || item is null)
            return;

        // 키보드 접근성: 녹화 중이 아닐 때 Enter 또는 Space로 녹화 시작
        if (!item.IsRecording)
        {
            if (e.Key is Key.Enter or Key.Space && !vm.IsReadOnly && item.IsSupportedFolderType)
            {
                vm.BeginRecording(item);
                e.Handled = true;
            }
            return;
        }

        // 녹화 중에는 항상 e.Handled = true (Alt 메뉴·F10·Tab 포커스 이동 차단)
        e.Handled = true;

        var rawKey = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            _ => e.Key,
        };

        var mods = Keyboard.Modifiers;
        var ctrl = (mods & ModifierKeys.Control) != 0;
        var alt = (mods & ModifierKeys.Alt) != 0;
        var shift = (mods & ModifierKeys.Shift) != 0;
        var win = (mods & ModifierKeys.Windows) != 0 || rawKey is Key.LWin or Key.RWin;

        var vk = KeyInterop.VirtualKeyFromKey(rawKey);
        var action = KeyCaptureMapper.Map(vk, ctrl, alt, shift, win);

        if (action.Kind == CaptureActionKind.Ignore)
        {
            vm.UpdateRecordingModifierPreview(item, ctrl, alt, shift);
            return;
        }

        vm.HandleRecorderCapture(item, action);
    }

    private void OnPreviewKeyUp(object sender, KeyEventArgs e)
    {
        var vm = FindMainViewModel();
        var item = ItemVm;
        if (vm is null || item is null || !item.IsRecording)
            return;

        e.Handled = true;
        var mods = Keyboard.Modifiers;
        vm.UpdateRecordingModifierPreview(
            item,
            (mods & ModifierKeys.Control) != 0,
            (mods & ModifierKeys.Alt) != 0,
            (mods & ModifierKeys.Shift) != 0);
    }

    private void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var vm = FindMainViewModel();
        var item = ItemVm;
        if (vm is null || item is null || !item.IsRecording)
            return;

        // PendingConfirm 중 경고 모달로 포커스가 넘어간 경우는 MainViewModel/RecordingSession이 무시함
        vm.HandleWindowDeactivated();
    }
}
