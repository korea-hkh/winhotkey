using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using WinHotKey.Core;
using WinHotKey.Services;

namespace WinHotKey.Native;

/// <summary>
/// v1.3 마우스 버튼(휠 클릭·측면 뒤로/앞으로) 전용 경량 메시지 스레드 WH_MOUSE_LL 훅 엔진.
/// - 활성 마우스 항목이 1개 이상이거나 단축키 녹화 가로채기 중일 때만 지연 생성되며,
///   그 외에는 즉시 스레드까지 해제(Zero-Overhead)합니다.
/// - UI 스레드와 완전 분리되어 모달·1000Hz 고속 이동 시에도 커서 끊김이 발생하지 않습니다.
/// </summary>
public sealed class DedicatedMouseHookThread : INativeMouseHookApi
{
    private const int WH_MOUSE_LL = 14;
    private const uint WM_QUIT = 0x0012;
    private const uint PM_NOREMOVE = 0x0000;

    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;

    // Alt + 마우스 버튼 실행 시 대상 앱 메뉴바 포커스 누수 방지용 미할당 VK (Q-6)
    private const ushort VK_ALT_MENU_MASK = 0xE8;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const int JoinTimeoutMs = 500;

    private delegate nint LowLevelMouseProc(int nCode, nint wParam, nint lParam);

    private readonly Dispatcher _dispatcher;
    private readonly LoggingService? _logger;
    private readonly MouseTriggerMatcher _matcher = new();
    private readonly LowLevelMouseProc _hookProc; // GC 수명 고정을 위한 인스턴스 필드
    private readonly object _lifecycleLock = new();

    private Thread? _hookThread;
    private uint _nativeThreadId;
    private bool _normalActive;
    private bool _recordingActive;
    private bool _disposed;

    // 훅 스레드 고속 판별용 원자 플래그 (락 없이 읽기)
    private int _normalModeFlag;
    private int _recordingModeFlag;
    private nint _recordingTargetHwnd;
    private int _recordingResetGen;
    private int _observedRecordingResetGen;

    // 훅 스레드 단독 소유 녹화 중 다운/업 쌍 흡수 버퍼
    private RecordedMouseButtonEvent? _pendingRecMiddle;
    private RecordedMouseButtonEvent? _pendingRecX1;
    private RecordedMouseButtonEvent? _pendingRecX2;

    public event Action<Guid>? MouseHotkeyTriggered;
    public event Action<RecordedMouseButtonEvent>? RecordingMouseButtonCaptured;

    public DedicatedMouseHookThread(Dispatcher dispatcher, LoggingService? logger = null)
    {
        _dispatcher = dispatcher;
        _logger = logger;
        _hookProc = HookCallback;
    }

    public bool SyncBindings(IReadOnlyDictionary<Guid, KeyCombination> mouseBindings)
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
                return false;

            _matcher.UpdateBindings(mouseBindings);

            var validCount = 0;
            foreach (var combo in mouseBindings.Values)
            {
                if (combo.IsMouseButton && combo.Modifiers != HotkeyModifier.None)
                    validCount++;
            }

            _normalActive = validCount > 0;
            Volatile.Write(ref _normalModeFlag, _normalActive ? 1 : 0);

            return EnsureHookThreadStateLocked();
        }
    }

    public void Stop()
    {
        lock (_lifecycleLock)
        {
            _normalActive = false;
            Volatile.Write(ref _normalModeFlag, 0);
            _matcher.ResetTransientState();
            EnsureHookThreadStateLocked();
        }
    }

    public void StartRecordingIntercept(nint targetWindowHwnd)
    {
        lock (_lifecycleLock)
        {
            if (_disposed || targetWindowHwnd == nint.Zero)
                return;

            _recordingTargetHwnd = targetWindowHwnd;
            _recordingActive = true;
            Interlocked.Increment(ref _recordingResetGen);
            Volatile.Write(ref _recordingModeFlag, 1);
            EnsureHookThreadStateLocked();
        }
    }

    public void StopRecordingIntercept()
    {
        lock (_lifecycleLock)
        {
            _recordingActive = false;
            Volatile.Write(ref _recordingModeFlag, 0);
            _recordingTargetHwnd = nint.Zero;
            Interlocked.Increment(ref _recordingResetGen);
            EnsureHookThreadStateLocked();
        }
    }

    public void ReinstallIfActive()
    {
        lock (_lifecycleLock)
        {
            if (_disposed || (!_normalActive && !_recordingActive))
                return;

            _matcher.ResetTransientState();
            Interlocked.Increment(ref _recordingResetGen);
            StopLocked();
            var ok = StartLocked();
            _logger?.Info("mousehook.reinstalled", $"ok={ok}");
        }
    }

    private bool EnsureHookThreadStateLocked()
    {
        if (_disposed || (!_normalActive && !_recordingActive))
        {
            StopLocked();
            return true;
        }

        if (_hookThread is { IsAlive: true })
            return true;

        return StartLocked();
    }

    private bool StartLocked()
    {
        using var ready = new ManualResetEventSlim(false);
        uint startedThreadId = 0;
        var installSuccess = false;
        var installError = 0;

        var thread = new Thread(() =>
        {
            nint hookHandle = nint.Zero;
            try
            {
                // PostThreadMessage(WM_QUIT) 레이스 차단을 위해 메시지 큐를 선행 생성
                PeekMessageW(out _, nint.Zero, 0, 0, PM_NOREMOVE);
                startedThreadId = GetCurrentThreadId();

                // PublishSingleFile=true 환경에서 GetHINSTANCE 실패를 피하기 위해 hMod = nint.Zero 사용
                hookHandle = SetWindowsHookExW(WH_MOUSE_LL, _hookProc, nint.Zero, 0);
                if (hookHandle == nint.Zero)
                {
                    installError = Marshal.GetLastPInvokeError();
                    installSuccess = false;
                    ready.Set();
                    return;
                }

                installSuccess = true;
                ready.Set();

                while (GetMessageW(out var msg, nint.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessageW(ref msg);
                }
            }
            finally
            {
                if (hookHandle != nint.Zero)
                    UnhookWindowsHookEx(hookHandle);

                // 언훅 완료 시점까지 네이티브 콜백 델리게이트 수명 보장
                GC.KeepAlive(_hookProc);

                if (!ready.IsSet)
                    ready.Set();
            }
        })
        {
            IsBackground = true,
            Name = "WinHotKey-MouseHook",
        };

        thread.Start();
        ready.Wait(TimeSpan.FromSeconds(2));

        if (!installSuccess)
        {
            _logger?.Warn("mousehook.install_failed", $"error={installError}");
            try { thread.Join(200); } catch { }
            _hookThread = null;
            _nativeThreadId = 0;
            return false;
        }

        _hookThread = thread;
        _nativeThreadId = startedThreadId;
        _logger?.Info("mousehook.started", $"tid={startedThreadId}");
        return true;
    }

    private void StopLocked()
    {
        var tid = _nativeThreadId;
        var thread = _hookThread;
        _nativeThreadId = 0;
        _hookThread = null;

        if (tid != 0)
            PostThreadMessageW(tid, WM_QUIT, nint.Zero, nint.Zero);

        if (thread is { IsAlive: true })
        {
            try { thread.Join(JoinTimeoutMs); } catch { }
        }
    }

    private nint HookCallback(int nCode, nint wParam, nint lParam)
    {
        if (nCode < 0 || lParam == nint.Zero)
            return CallNextHookEx(nint.Zero, nCode, wParam, lParam);

        var msg = wParam.ToInt32();
        // 1000Hz 마우스 이동·좌/우클릭·휠 스크롤은 마샬링 없이 즉시 통과 (무지연)
        if (!MouseTriggerMatcher.IsSupportedMouseMessage(msg))
            return CallNextHookEx(nint.Zero, nCode, wParam, lParam);

        try
        {
            var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);

            // 녹화 가로채기 모드 우선 처리 (전역 단축키 발동 차단 + 창 내부/외부 클릭 흡수)
            if (Volatile.Read(ref _recordingModeFlag) == 1)
            {
                if (HandleRecordingIntercept(msg, data))
                    return (nint)1;

                return CallNextHookEx(nint.Zero, nCode, wParam, lParam);
            }

            if (Volatile.Read(ref _normalModeFlag) != 1)
                return CallNextHookEx(nint.Zero, nCode, wParam, lParam);

            var ctrlDown = false;
            var altDown = false;
            var shiftDown = false;
            var winDown = false;

            if (msg == MouseTriggerMatcher.WmMButtonDown || msg == MouseTriggerMatcher.WmXButtonDown)
            {
                ctrlDown = IsKeyDown(VK_CONTROL);
                altDown = IsKeyDown(VK_MENU);
                shiftDown = IsKeyDown(VK_SHIFT);
                winDown = IsKeyDown(VK_LWIN) || IsKeyDown(VK_RWIN);
            }

            var decision = _matcher.ProcessEvent(
                msg,
                data.mouseData,
                data.flags,
                ctrlDown,
                altDown,
                shiftDown,
                winDown,
                Stopwatch.GetTimestamp(),
                Stopwatch.Frequency);

            if (decision.InjectAltMenuMask)
                InjectAltMenuMaskKey();

            if (decision.TriggerItemId is Guid itemId)
            {
                // UI 스레드 계약 준수: Dispatcher.BeginInvoke로 비동기 마샬링
                _dispatcher.BeginInvoke(() => MouseHotkeyTriggered?.Invoke(itemId));
            }

            if (decision.Swallow)
                return (nint)1;
        }
        catch
        {
            // 네이티브 훅 경계로 관리 예외 전파 금지
        }

        return CallNextHookEx(nint.Zero, nCode, wParam, lParam);
    }

    private bool HandleRecordingIntercept(int msg, MSLLHOOKSTRUCT data)
    {
        if ((data.flags & (MouseTriggerMatcher.LlmhfInjected | MouseTriggerMatcher.LlmhfLowerIlInjected)) != 0)
            return false;

        if (!MouseTriggerMatcher.TryExtractMouseButton(msg, data.mouseData, out var vk, out var isDown))
            return false;

        var gen = Volatile.Read(ref _recordingResetGen);
        if (gen != _observedRecordingResetGen)
        {
            _observedRecordingResetGen = gen;
            _pendingRecMiddle = null;
            _pendingRecX1 = null;
            _pendingRecX2 = null;
        }

        if (isDown)
        {
            var hwnd = _recordingTargetHwnd;
            var isInside = hwnd != nint.Zero &&
                           IsWindowVisible(hwnd) &&
                           GetWindowRect(hwnd, out var rect) &&
                           data.pt.X >= rect.Left && data.pt.X < rect.Right &&
                           data.pt.Y >= rect.Top && data.pt.Y < rect.Bottom;

            var ctrlDown = IsKeyDown(VK_CONTROL);
            var altDown = IsKeyDown(VK_MENU);
            var shiftDown = IsKeyDown(VK_SHIFT);
            var winDown = IsKeyDown(VK_LWIN) || IsKeyDown(VK_RWIN);

            var snapshot = new RecordedMouseButtonEvent(vk, ctrlDown, altDown, shiftDown, winDown, isInside);
            SetPendingRecordingSlot(vk, snapshot);

            if (altDown && isInside)
                InjectAltMenuMaskKey();

            return true; // 창 내부/외부 모두 Down 흡수 -> 아래 브라우저·탐색기 누수 0%
        }

        var completed = ConsumePendingRecordingSlot(vk);
        if (completed is null)
            return false;

        var captured = completed.Value;
        _dispatcher.BeginInvoke(() => RecordingMouseButtonCaptured?.Invoke(captured));
        return true; // Up까지 완전 흡수 후 UI 스레드에 전달
    }

    private void SetPendingRecordingSlot(int vk, RecordedMouseButtonEvent ev)
    {
        if (vk == KeyCombination.VkMButton) _pendingRecMiddle = ev;
        else if (vk == KeyCombination.VkXButton1) _pendingRecX1 = ev;
        else if (vk == KeyCombination.VkXButton2) _pendingRecX2 = ev;
    }

    private RecordedMouseButtonEvent? ConsumePendingRecordingSlot(int vk)
    {
        if (vk == KeyCombination.VkMButton && _pendingRecMiddle is not null)
        {
            var v = _pendingRecMiddle;
            _pendingRecMiddle = null;
            return v;
        }
        if (vk == KeyCombination.VkXButton1 && _pendingRecX1 is not null)
        {
            var v = _pendingRecX1;
            _pendingRecX1 = null;
            return v;
        }
        if (vk == KeyCombination.VkXButton2 && _pendingRecX2 is not null)
        {
            var v = _pendingRecX2;
            _pendingRecX2 = null;
            return v;
        }
        return null;
    }

    private static bool IsKeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static void InjectAltMenuMaskKey()
    {
        var inputs = new ScreenClickInterop.INPUT[]
        {
            new()
            {
                type = INPUT_KEYBOARD,
                U = new ScreenClickInterop.INPUTUNION
                {
                    ki = new ScreenClickInterop.KEYBDINPUT
                    {
                        wVk = VK_ALT_MENU_MASK,
                        dwFlags = 0,
                    },
                },
            },
            new()
            {
                type = INPUT_KEYBOARD,
                U = new ScreenClickInterop.INPUTUNION
                {
                    ki = new ScreenClickInterop.KEYBDINPUT
                    {
                        wVk = VK_ALT_MENU_MASK,
                        dwFlags = KEYEVENTF_KEYUP,
                    },
                },
            },
        };

        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<ScreenClickInterop.INPUT>());
    }

    public void Dispose()
    {
        lock (_lifecycleLock)
        {
            if (_disposed)
                return;
            _disposed = true;
            _normalActive = false;
            _recordingActive = false;
            Volatile.Write(ref _normalModeFlag, 0);
            Volatile.Write(ref _recordingModeFlag, 0);
            _recordingTargetHwnd = nint.Zero;
            _matcher.ResetTransientState();
            StopLocked();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public nuint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint hwnd;
        public uint message;
        public nuint wParam;
        public nint lParam;
        public uint time;
        public POINT pt;
        public uint lPrivate;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetWindowsHookExW(int idHook, LowLevelMouseProc lpfn, nint hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(nint hhk);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, [In] ScreenClickInterop.INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessageW(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessageW(uint idThread, uint msg, nint wParam, nint lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
