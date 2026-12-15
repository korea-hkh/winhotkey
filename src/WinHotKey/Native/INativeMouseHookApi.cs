using WinHotKey.Core;

namespace WinHotKey.Native;

public readonly record struct RecordedMouseButtonEvent(
    int VirtualKey,
    bool CtrlDown,
    bool AltDown,
    bool ShiftDown,
    bool WinDown,
    bool IsInsideTargetWindow);

public interface INativeMouseHookApi : IDisposable
{
    /// <summary>
    /// 일반 모드에서 등록된 마우스 단축키가 발동할 때 반드시 UI Dispatcher 스레드에서 발화됩니다.
    /// </summary>
    event Action<Guid>? MouseHotkeyTriggered;

    /// <summary>
    /// 녹화 가로채기 모드에서 마우스 측면·휠 버튼 Down+Up이 흡수 완료되었을 때 UI Dispatcher 스레드에서 발화됩니다.
    /// </summary>
    event Action<RecordedMouseButtonEvent>? RecordingMouseButtonCaptured;

    /// <summary>
    /// 활성 마우스 버튼 바인딩을 동기화합니다.
    /// 바인딩이 비어 있고 녹화 가로채기 중도 아니면 즉시 훅과 전용 스레드를 해제하고 true를 반환합니다.
    /// </summary>
    bool SyncBindings(IReadOnlyDictionary<Guid, KeyCombination> mouseBindings);

    /// <summary>
    /// 일반 모드 마우스 단축키 감지를 중지합니다. (녹화 가로채기 중이 아니면 스레드까지 해제)
    /// </summary>
    void Stop();

    /// <summary>
    /// 절전 복귀·세션 잠금 해제 후 활성 마우스 바인딩이 존재할 때 훅을 자가 재설치합니다.
    /// </summary>
    void ReinstallIfActive();

    /// <summary>
    /// 단축키 녹화 중 창 내부·외부 모든 프로세스 위에서 마우스 측면·휠 클릭을 안전하게 가로채고 흡수합니다.
    /// (Win32 SetCapture는 타 프로세스 창 위 클릭을 캡처하지 못하는 제약을 우회)
    /// </summary>
    void StartRecordingIntercept(nint targetWindowHwnd);

    /// <summary>
    /// 녹화 가로채기 모드를 종료합니다. (활성 마우스 바인딩이 없으면 스레드까지 즉시 해제)
    /// </summary>
    void StopRecordingIntercept();
}
