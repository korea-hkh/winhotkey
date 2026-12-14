using WinHotKey.Core.Config;

namespace WinHotKey.Core;

public sealed record RectBounds(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

public static class WindowBoundsValidator
{
    private const double MinVisibleTitleWidth = 120.0;
    private const double MinVisibleTitleHeight = 36.0;
    private const double TitleBandHeight = 48.0;

    /// <summary>
    /// 저장된 창 위치/크기가 현재 연결된 모니터 작업 영역 중 하나에 충분히 표시되는지 검증합니다.
    /// 모니터가 분리되었거나 화면 밖이면 null을 반환해 주 모니터 중앙으로 안전 복귀하도록 합니다.
    /// </summary>
    public static RectBounds? ValidateOrFallback(
        WindowBoundsDto? saved,
        IReadOnlyList<RectBounds> monitorWorkAreas,
        double minWidth = 640.0,
        double minHeight = 420.0)
    {
        if (saved is null || monitorWorkAreas.Count == 0)
            return null;

        if (!IsFinite(saved.Left) || !IsFinite(saved.Top) || !IsFinite(saved.Width) || !IsFinite(saved.Height))
            return null;

        var width = Math.Max(saved.Width, minWidth);
        var height = Math.Max(saved.Height, minHeight);
        var titleBand = new RectBounds(saved.Left, saved.Top, width, Math.Min(height, TitleBandHeight));

        RectBounds? bestMonitor = null;
        double bestArea = 0;

        foreach (var monitor in monitorWorkAreas)
        {
            var interW = Math.Min(titleBand.Right, monitor.Right) - Math.Max(titleBand.Left, monitor.Left);
            var interH = Math.Min(titleBand.Bottom, monitor.Bottom) - Math.Max(titleBand.Top, monitor.Top);
            if (interW >= MinVisibleTitleWidth && interH >= MinVisibleTitleHeight)
            {
                var area = interW * interH;
                if (area > bestArea)
                {
                    bestArea = area;
                    bestMonitor = monitor;
                }
            }
        }

        if (bestMonitor is null)
            return null;

        // 대상 모니터 작업 영역보다 크지 않도록 크기 보정
        var clampedW = Math.Min(width, bestMonitor.Width);
        var clampedH = Math.Min(height, bestMonitor.Height);
        var clampedLeft = Math.Clamp(saved.Left, bestMonitor.Left, Math.Max(bestMonitor.Left, bestMonitor.Right - MinVisibleTitleWidth));
        var clampedTop = Math.Clamp(saved.Top, bestMonitor.Top, Math.Max(bestMonitor.Top, bestMonitor.Bottom - MinVisibleTitleHeight));

        return new RectBounds(clampedLeft, clampedTop, clampedW, clampedH);
    }

    private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
}
