namespace WinHotKey.Core;

public enum HotkeyStatus
{
    Active,
    Disabled,
    NoHotkey,
    Conflict,
}

public enum PathStatus
{
    Checking,
    Ok,
    Missing,
    Offline,
}

public enum LaunchMode
{
    NewWindow,
    FocusExisting,
}

public enum LaunchActionKind
{
    Opened,
    Focused,
    Minimized,
    Clicked,
    Failed,
}

public sealed record LaunchResult(
    bool Success,
    PathStatus ObservedStatus,
    int? Win32ErrorCode = null,
    string? ErrorMessage = null,
    LaunchActionKind ActionKind = LaunchActionKind.Opened);

public interface IFolderLaunchStrategy
{
    /// <summary>
    /// 격리된 백그라운드 STA 스레드에서 호출됩니다.
    /// </summary>
    LaunchResult Launch(string expandedPath);
}
