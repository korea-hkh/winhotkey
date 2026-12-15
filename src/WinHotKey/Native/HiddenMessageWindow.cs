using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace WinHotKey.Native;

/// <summary>
/// 숨김 최상위 메시지 창(HWND_MESSAGE가 아님).
/// 작업표시줄·Alt+Tab에 노출되지 않으면서 WM_HOTKEY와 브로드캐스트 WM_DEVICECHANGE를 모두 수신합니다.
/// </summary>
public sealed class HiddenMessageWindow : INativeHotkeyApi
{
    private readonly HwndSource _hwndSource;
    private readonly Dispatcher _dispatcher;
    private readonly bool _wtsSessionRegistered;
    private bool _disposed;

    public event Action<int>? HotkeyMessageReceived;
    public event Action? VolumeDeviceChanged;
    public event Action? SystemResumedOrUnlocked;

    public HiddenMessageWindow()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;

        var parameters = new HwndSourceParameters("WinHotKey_HiddenMessageWindow")
        {
            ParentWindow = nint.Zero,
            WindowStyle = 0,
            ExtendedWindowStyle = NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE,
            PositionX = 0,
            PositionY = 0,
            Width = 0,
            Height = 0,
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);

        // v1.3: 세션 잠금 해제 시 WH_MOUSE_LL 자가 재설치를 위한 best-effort 알림 등록
        try
        {
            _wtsSessionRegistered = NativeMethods.WTSRegisterSessionNotification(
                _hwndSource.Handle,
                NativeMethods.NOTIFY_FOR_THIS_SESSION);
        }
        catch
        {
            _wtsSessionRegistered = false;
        }
    }

    public bool RegisterHotKey(int id, uint fsModifiers, uint vk, out int win32Error)
    {
        EnsureUiThread();
        ObjectDisposedException.ThrowIf(_disposed, this);

        var ok = NativeMethods.RegisterHotKey(_hwndSource.Handle, id, fsModifiers, vk);
        win32Error = ok ? 0 : Marshal.GetLastPInvokeError();
        return ok;
    }

    public bool UnregisterHotKey(int id)
    {
        EnsureUiThread();
        if (_disposed || _hwndSource.IsDisposed)
            return false;

        return NativeMethods.UnregisterHotKey(_hwndSource.Handle, id);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            var hotkeyId = wParam.ToInt32();
            HotkeyMessageReceived?.Invoke(hotkeyId);
            handled = true;
            return nint.Zero;
        }

        if (msg == NativeMethods.WM_DEVICECHANGE)
        {
            var eventType = wParam.ToInt32();
            if ((eventType == NativeMethods.DBT_DEVICEARRIVAL ||
                 eventType == NativeMethods.DBT_DEVICEREMOVECOMPLETE) &&
                lParam != nint.Zero)
            {
                var hdr = Marshal.PtrToStructure<NativeMethods.DEV_BROADCAST_HDR>(lParam);
                if (hdr.dbch_devicetype == NativeMethods.DBT_DEVTYP_VOLUME)
                {
                    VolumeDeviceChanged?.Invoke();
                }
            }
        }

        if (msg == NativeMethods.WM_POWERBROADCAST)
        {
            var pbt = wParam.ToInt32();
            if (pbt == NativeMethods.PBT_APMRESUMEAUTOMATIC ||
                pbt == NativeMethods.PBT_APMRESUMESUSPEND)
            {
                SystemResumedOrUnlocked?.Invoke();
            }
        }

        if (msg == NativeMethods.WM_WTSSESSION_CHANGE)
        {
            if (wParam.ToInt32() == NativeMethods.WTS_SESSION_UNLOCK)
            {
                SystemResumedOrUnlocked?.Invoke();
            }
        }

        return nint.Zero;
    }

    private void EnsureUiThread()
    {
        if (!_dispatcher.CheckAccess())
            throw new InvalidOperationException("RegisterHotKey/UnregisterHotKey must be called on the UI STA thread.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_wtsSessionRegistered && !_hwndSource.IsDisposed)
        {
            try { NativeMethods.WTSUnRegisterSessionNotification(_hwndSource.Handle); } catch { }
        }
        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
    }
}
