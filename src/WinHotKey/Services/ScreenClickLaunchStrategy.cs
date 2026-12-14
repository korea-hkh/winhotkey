using WinHotKey.Core;
using WinHotKey.Core.Localization;
using WinHotKey.Native;

namespace WinHotKey.Services;

public sealed class ScreenClickLaunchStrategy : IFolderLaunchStrategy
{
    private readonly Func<IReadOnlyList<PixelRect>> _monitorsProvider;
    private readonly Func<PixelRect?> _activeWindowProvider;
    private readonly Action _waitOrReleaseModifiers;
    private readonly Func<int, int, ClickMouseButton, bool, bool> _clickPerformer;

    public ScreenClickLaunchStrategy(
        Func<IReadOnlyList<PixelRect>>? monitorsProvider = null,
        Func<PixelRect?>? activeWindowProvider = null,
        Action? waitOrReleaseModifiers = null,
        Func<int, int, ClickMouseButton, bool, bool>? clickPerformer = null)
    {
        _monitorsProvider = monitorsProvider ?? ScreenClickInterop.GetAllMonitorPhysicalBounds;
        _activeWindowProvider = activeWindowProvider ?? ScreenClickInterop.GetForegroundWindowPhysicalRect;
        _waitOrReleaseModifiers = waitOrReleaseModifiers ?? (() => ScreenClickInterop.WaitOrReleaseModifiers(300));
        _clickPerformer = clickPerformer ?? ScreenClickInterop.PerformClick;
    }

    public LaunchResult Launch(string rawTargetSpec)
    {
        if (!ClickTargetSpec.TryParse(rawTargetSpec, out var spec, out var parseError))
        {
            return new LaunchResult(
                false,
                PathStatus.Missing,
                ErrorMessage: parseError ?? Strings.Get("Click.Error.InvalidSpec"),
                ActionKind: LaunchActionKind.Failed);
        }

        // 단축키 수식 키(Ctrl/Alt/Shift) 해제 대기 -> Ctrl+Click 오동작 방지
        _waitOrReleaseModifiers();

        var monitors = _monitorsProvider();
        var activeRect = spec.Mode == ClickCoordinateMode.ActiveWindow ? _activeWindowProvider() : null;
        var resolved = spec.ResolveAbsolutePoint(monitors, activeRect);

        if (!resolved.IsValid)
        {
            var errMsg = resolved.Failure switch
            {
                ClickBoundsFailure.NoActiveWindow => Strings.Get("Click.Error.NoActiveWindow"),
                ClickBoundsFailure.OutsideActiveWindow => Strings.Get("Click.Error.OutsideActiveWindow"),
                _ => Strings.Get("Click.Error.OutsideScreen"),
            };

            var observed = resolved.Failure == ClickBoundsFailure.OutsideVirtualScreen && spec.Mode == ClickCoordinateMode.Screen
                ? PathStatus.Missing
                : PathStatus.Ok;

            return new LaunchResult(false, observed, ErrorMessage: errMsg, ActionKind: LaunchActionKind.Failed);
        }

        var ok = _clickPerformer(resolved.AbsoluteX, resolved.AbsoluteY, spec.Button, spec.RestoreCursor);
        if (!ok)
        {
            return new LaunchResult(
                false,
                PathStatus.Ok,
                ErrorMessage: Strings.Get("Click.Error.SendInputFailed"),
                ActionKind: LaunchActionKind.Failed);
        }

        return new LaunchResult(true, PathStatus.Ok, ActionKind: LaunchActionKind.Clicked);
    }
}
