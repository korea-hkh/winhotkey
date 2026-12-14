using System.Globalization;
using WinHotKey.Core.Localization;

namespace WinHotKey.Core;

public enum ClickCoordinateMode
{
    Screen,
    ActiveWindow,
}

public enum ClickMouseButton
{
    Left,
    DoubleLeft,
    Right,
}

public enum ClickBoundsFailure
{
    None,
    OutsideVirtualScreen,
    NoActiveWindow,
    OutsideActiveWindow,
}

public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Contains(int x, int y) =>
        !IsEmpty && x >= Left && x < Right && y >= Top && y < Bottom;
}

public sealed record ResolvedClickPoint(
    bool IsValid,
    int AbsoluteX,
    int AbsoluteY,
    ClickBoundsFailure Failure = ClickBoundsFailure.None);

public sealed record ClickTargetSpec(
    ClickCoordinateMode Mode,
    int X,
    int Y,
    ClickMouseButton Button = ClickMouseButton.Left,
    bool RestoreCursor = true)
{
    public const string SchemePrefix = "click://";
    public const int MinCoordinate = -32768;
    public const int MaxCoordinate = 32767;

    public string ToTargetString()
    {
        var modeToken = Mode == ClickCoordinateMode.ActiveWindow ? "activeWindow" : "screen";
        var buttonToken = Button switch
        {
            ClickMouseButton.DoubleLeft => "doubleLeft",
            ClickMouseButton.Right => "right",
            _ => "left",
        };
        var restoreToken = RestoreCursor ? "1" : "0";
        return FormattableString.Invariant($"{SchemePrefix}{modeToken}/{X},{Y}?button={buttonToken}&restore={restoreToken}");
    }

    public static bool TryParse(string? raw, out ClickTargetSpec spec, out string? error)
    {
        spec = default!;
        error = null;

        if (string.IsNullOrWhiteSpace(raw))
        {
            error = Strings.Get("Click.Error.InvalidSpec");
            return false;
        }

        var trimmed = raw.Trim();
        if (!trimmed.StartsWith(SchemePrefix, StringComparison.OrdinalIgnoreCase))
        {
            error = Strings.Get("Click.Error.InvalidSpec");
            return false;
        }

        var body = trimmed[SchemePrefix.Length..];
        var queryIdx = body.IndexOf('?');
        var pathPart = queryIdx >= 0 ? body[..queryIdx] : body;
        var queryPart = queryIdx >= 0 ? body[(queryIdx + 1)..] : string.Empty;

        var slashIdx = pathPart.IndexOf('/');
        if (slashIdx <= 0 || slashIdx >= pathPart.Length - 1)
        {
            error = Strings.Get("Click.Error.InvalidSpec");
            return false;
        }

        var modeToken = pathPart[..slashIdx];
        var coordToken = pathPart[(slashIdx + 1)..];

        ClickCoordinateMode mode;
        if (modeToken.Equals("screen", StringComparison.OrdinalIgnoreCase))
            mode = ClickCoordinateMode.Screen;
        else if (modeToken.Equals("activeWindow", StringComparison.OrdinalIgnoreCase))
            mode = ClickCoordinateMode.ActiveWindow;
        else
        {
            error = Strings.Get("Click.Error.InvalidSpec");
            return false;
        }

        var coords = coordToken.Split(',');
        if (coords.Length != 2 ||
            !int.TryParse(coords[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ||
            !int.TryParse(coords[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y))
        {
            error = Strings.Get("Click.Error.InvalidCoord");
            return false;
        }

        if (x < MinCoordinate || x > MaxCoordinate || y < MinCoordinate || y > MaxCoordinate)
        {
            error = Strings.Get("Click.Error.InvalidCoord");
            return false;
        }

        if (mode == ClickCoordinateMode.ActiveWindow && (x < 0 || y < 0))
        {
            error = Strings.Get("Click.Error.InvalidCoord");
            return false;
        }

        var button = ClickMouseButton.Left;
        var restore = true;

        if (!string.IsNullOrWhiteSpace(queryPart))
        {
            foreach (var pair in queryPart.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                var k = pair[..eq];
                var v = pair[(eq + 1)..];

                if (k.Equals("button", StringComparison.OrdinalIgnoreCase))
                {
                    if (v.Equals("left", StringComparison.OrdinalIgnoreCase))
                        button = ClickMouseButton.Left;
                    else if (v.Equals("doubleLeft", StringComparison.OrdinalIgnoreCase))
                        button = ClickMouseButton.DoubleLeft;
                    else if (v.Equals("right", StringComparison.OrdinalIgnoreCase))
                        button = ClickMouseButton.Right;
                    else
                    {
                        error = Strings.Get("Click.Error.InvalidSpec");
                        return false;
                    }
                }
                else if (k.Equals("restore", StringComparison.OrdinalIgnoreCase))
                {
                    if (v is "1" or "true" or "True")
                        restore = true;
                    else if (v is "0" or "false" or "False")
                        restore = false;
                    else
                    {
                        error = Strings.Get("Click.Error.InvalidSpec");
                        return false;
                    }
                }
            }
        }

        spec = new ClickTargetSpec(mode, x, y, button, restore);
        return true;
    }

    public static bool AreEqual(string? left, string? right)
    {
        if (!TryParse(left, out var a, out _) || !TryParse(right, out var b, out _))
            return false;

        return a.Equals(b);
    }

    public string GetDefaultDisplayName(AppLanguage? language = null)
    {
        var lang = language ?? Strings.Instance.CurrentLanguage;
        var key = Mode == ClickCoordinateMode.ActiveWindow
            ? "Click.DefaultName.ActiveWindow"
            : "Click.DefaultName.Screen";
        return Strings.FormatFor(lang, key, X, Y);
    }

    public string FormatSubtitle(AppLanguage? language = null)
    {
        var lang = language ?? Strings.Instance.CurrentLanguage;
        var buttonLabel = Button switch
        {
            ClickMouseButton.DoubleLeft => Strings.Get("Click.Button.DoubleLeft", lang),
            ClickMouseButton.Right => Strings.Get("Click.Button.Right", lang),
            _ => Strings.Get("Click.Button.Left", lang),
        };

        return Mode == ClickCoordinateMode.ActiveWindow
            ? Strings.FormatFor(lang, "Click.Subtitle.ActiveWindow", buttonLabel, X, Y)
            : Strings.FormatFor(lang, "Click.Subtitle.Screen", buttonLabel, X, Y);
    }

    public ResolvedClickPoint ResolveAbsolutePoint(
        IReadOnlyList<PixelRect> monitorBounds,
        PixelRect? activeWindowRect)
    {
        if (Mode == ClickCoordinateMode.ActiveWindow)
        {
            if (activeWindowRect is null || activeWindowRect.Value.IsEmpty)
                return new ResolvedClickPoint(false, 0, 0, ClickBoundsFailure.NoActiveWindow);

            var win = activeWindowRect.Value;
            if (X < 0 || Y < 0 || X >= win.Width || Y >= win.Height)
                return new ResolvedClickPoint(false, 0, 0, ClickBoundsFailure.OutsideActiveWindow);

            var absX = win.Left + X;
            var absY = win.Top + Y;
            if (!IsPointOnAnyMonitor(absX, absY, monitorBounds))
                return new ResolvedClickPoint(false, absX, absY, ClickBoundsFailure.OutsideVirtualScreen);

            return new ResolvedClickPoint(true, absX, absY, ClickBoundsFailure.None);
        }

        if (!IsPointOnAnyMonitor(X, Y, monitorBounds))
            return new ResolvedClickPoint(false, X, Y, ClickBoundsFailure.OutsideVirtualScreen);

        return new ResolvedClickPoint(true, X, Y, ClickBoundsFailure.None);
    }

    public static bool IsPointOnAnyMonitor(int x, int y, IReadOnlyList<PixelRect> monitorBounds)
    {
        foreach (var mon in monitorBounds)
        {
            if (mon.Contains(x, y))
                return true;
        }
        return false;
    }

    /// <summary>
    /// 물리 화면 좌표를 Win32 SendInput(MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK)용
    /// [0, 65535] 정규화 좌표로 변환합니다. (픽셀 중앙 +0.5 보정으로 역변환 오차 0px 보장)
    /// </summary>
    public static (int NormalizedX, int NormalizedY) NormalizeToVirtualDesktop(
        int absX,
        int absY,
        PixelRect virtualDesktop)
    {
        var width = Math.Max(1, virtualDesktop.Width);
        var height = Math.Max(1, virtualDesktop.Height);

        var relX = absX - virtualDesktop.Left;
        var relY = absY - virtualDesktop.Top;

        var nx = (int)Math.Floor(((relX + 0.5) * 65536.0) / width);
        var ny = (int)Math.Floor(((relY + 0.5) * 65536.0) / height);

        nx = Math.Clamp(nx, 0, 65535);
        ny = Math.Clamp(ny, 0, 65535);
        return (nx, ny);
    }
}
