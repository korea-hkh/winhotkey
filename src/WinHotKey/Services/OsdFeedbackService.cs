using System.Windows.Media;
using WinHotKey.Core;
using WinHotKey.Views;

namespace WinHotKey.Services;

public sealed class OsdFeedbackService : IDisposable
{
    private OsdOverlayWindow? _window;
    private bool _disposed;

    public void Show(string title, bool isApp, ImageSource? icon, LaunchActionKind actionKind)
    {
        if (_disposed) return;

        _window ??= new OsdOverlayWindow();
        _window.ShowFeedback(title, isApp, icon, actionKind);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _window?.ShutdownClose();
        _window = null;
    }
}
