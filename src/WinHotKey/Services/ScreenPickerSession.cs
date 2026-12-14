using System.Windows.Threading;
using WinHotKey.Core;
using WinHotKey.Native;
using WinHotKey.Views;

namespace WinHotKey.Services;

public sealed record PickedScreenPoint(
    int AbsoluteX,
    int AbsoluteY,
    int? WindowOffsetX,
    int? WindowOffsetY,
    string? UnderlyingWindowTitle);

/// <summary>
/// 모든 모니터에 물리 좌표 기반 반투명 오버레이를 띄워 클릭 지점을 캡처합니다.
/// 혼합 DPI 멀티 모니터에서도 1:1 물리 좌표를 정확히 수집하며, 클릭 이벤트를 흡수합니다.
/// </summary>
public static class ScreenPickerSession
{
    public static async Task<PickedScreenPoint?> PickAsync()
    {
        var monitors = ScreenClickInterop.GetAllMonitorPhysicalBounds();
        if (monitors.Count == 0)
            return null;

        var tcs = new TaskCompletionSource<(int X, int Y)?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var overlays = new List<ScreenPickerOverlayWindow>(monitors.Count);
        var completed = false;

        void Finish((int X, int Y)? picked)
        {
            if (completed) return;
            completed = true;
            tcs.TrySetResult(picked);
        }

        foreach (var mon in monitors)
        {
            var overlay = new ScreenPickerOverlayWindow(mon);
            overlay.PointPicked += (x, y) => Finish((x, y));
            overlay.PickerCancelled += () => Finish(null);
            overlays.Add(overlay);
        }

        var pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        pollTimer.Tick += (_, _) =>
        {
            if (ScreenClickInterop.GetCursorPos(out var pt))
            {
                foreach (var ov in overlays)
                    ov.UpdateCursorPosition(pt.X, pt.Y);
            }
        };

        try
        {
            var hasCursor = ScreenClickInterop.GetCursorPos(out var startPt);
            ScreenPickerOverlayWindow? cursorOverlay = null;

            for (var i = 0; i < overlays.Count; i++)
            {
                overlays[i].Show();
                overlays[i].ApplyPhysicalBounds();
                if (hasCursor)
                {
                    overlays[i].UpdateCursorPosition(startPt.X, startPt.Y);
                    if (monitors[i].Contains(startPt.X, startPt.Y))
                        cursorOverlay = overlays[i];
                }
            }

            (cursorOverlay ?? overlays[0]).Activate();
            (cursorOverlay ?? overlays[0]).Focus();
            pollTimer.Start();

            var rawPicked = await tcs.Task;

            pollTimer.Stop();
            foreach (var ov in overlays)
            {
                try { ov.Hide(); ov.Close(); } catch { }
            }

            if (rawPicked is null)
                return null;

            // 오버레이 HWND가 컴포지터에서 제거된 뒤 클릭 지점 아래 실제 대상 창 영역 조회
            await Task.Delay(25);
            var (winRect, winTitle) = ScreenClickInterop.GetTopLevelWindowAtPoint(rawPicked.Value.X, rawPicked.Value.Y);
            int? offsetX = null;
            int? offsetY = null;
            if (winRect is { IsEmpty: false } r)
            {
                var dx = rawPicked.Value.X - r.Left;
                var dy = rawPicked.Value.Y - r.Top;
                if (dx >= 0 && dy >= 0 && dx < r.Width && dy < r.Height)
                {
                    offsetX = dx;
                    offsetY = dy;
                }
            }

            return new PickedScreenPoint(
                AbsoluteX: rawPicked.Value.X,
                AbsoluteY: rawPicked.Value.Y,
                WindowOffsetX: offsetX,
                WindowOffsetY: offsetY,
                UnderlyingWindowTitle: winTitle);
        }
        finally
        {
            pollTimer.Stop();
            foreach (var ov in overlays)
            {
                try { if (ov.IsLoaded) ov.Close(); } catch { }
            }
        }
    }
}
