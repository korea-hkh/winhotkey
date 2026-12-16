using System.Reflection;
using WinHotKey.Core.Localization;
using DrawingIcon = System.Drawing.Icon;
using WinForms = System.Windows.Forms;

namespace WinHotKey.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly System.Drawing.Font _boldMenuFont;
    private readonly DrawingIcon _normalIcon;
    private readonly DrawingIcon _pausedIcon;
    private readonly Func<bool> _isPausedProvider;
    private bool _disposed;

    public event Action? OpenSettingsRequested;
    public event Action? TogglePauseRequested;
    public event Action? ExitRequested;

    public TrayIconService(Func<bool> isPausedProvider)
    {
        _isPausedProvider = isPausedProvider;

        _normalIcon = LoadEmbeddedIcon("WinHotKey.Assets.tray.ico");
        _pausedIcon = LoadEmbeddedIcon("WinHotKey.Assets.tray-paused.ico");

        _menu = new WinForms.ContextMenuStrip();
        _boldMenuFont = new System.Drawing.Font(_menu.Font, System.Drawing.FontStyle.Bold);
        _menu.Opening += OnMenuOpening;

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _normalIcon,
            Text = "WinHotKey",
            ContextMenuStrip = _menu,
            Visible = true,
        };

        _notifyIcon.MouseClick += OnTrayMouseClick;
    }

    public void SetPaused(bool isPaused)
    {
        if (_disposed) return;
        _notifyIcon.Icon = isPaused ? _pausedIcon : _normalIcon;
        _notifyIcon.Text = isPaused ? Strings.Get("Tray.Tooltip.Paused") : Strings.Get("Tray.Tooltip.Normal");
    }

    public void RefreshLocalization()
    {
        if (_disposed) return;
        var isPaused = _isPausedProvider();
        _notifyIcon.Text = isPaused ? Strings.Get("Tray.Tooltip.Paused") : Strings.Get("Tray.Tooltip.Normal");
    }

    public void ShowBalloon(string title, string message, bool isWarning = false)
    {
        if (_disposed) return;
        _notifyIcon.ShowBalloonTip(
            3000,
            title,
            message,
            isWarning ? WinForms.ToolTipIcon.Warning : WinForms.ToolTipIcon.Info);
    }

    private void OnTrayMouseClick(object? sender, WinForms.MouseEventArgs e)
    {
        if (e.Button == WinForms.MouseButtons.Left)
        {
            OpenSettingsRequested?.Invoke();
        }
    }

    private void OnMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        DisposeMenuItems();

        var openSettings = new WinForms.ToolStripMenuItem(Strings.Get("Tray.Menu.OpenSettings"))
        {
            Font = _boldMenuFont,
        };
        openSettings.Click += (_, _) => OpenSettingsRequested?.Invoke();
        _menu.Items.Add(openSettings);

        _menu.Items.Add(new WinForms.ToolStripSeparator());

        var isPaused = _isPausedProvider();
        var pauseItem = new WinForms.ToolStripMenuItem(isPaused ? Strings.Get("Tray.Menu.Resume") : Strings.Get("Tray.Menu.Pause"));
        pauseItem.Click += (_, _) => TogglePauseRequested?.Invoke();
        _menu.Items.Add(pauseItem);

        _menu.Items.Add(new WinForms.ToolStripSeparator());

        var exitItem = new WinForms.ToolStripMenuItem(Strings.Get("Tray.Menu.Exit"));
        exitItem.Click += (_, _) => ExitRequested?.Invoke();
        _menu.Items.Add(exitItem);
    }

    private static DrawingIcon LoadEmbeddedIcon(string resourceName)
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is not null)
            return new DrawingIcon(stream);

        return System.Drawing.SystemIcons.Application;
    }

    private void DisposeMenuItems()
    {
        for (var i = _menu.Items.Count - 1; i >= 0; i--)
        {
            var item = _menu.Items[i];
            _menu.Items.RemoveAt(i);
            item.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.MouseClick -= OnTrayMouseClick;
        _menu.Opening -= OnMenuOpening;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        DisposeMenuItems();
        _menu.Dispose();
        _boldMenuFont.Dispose();
        _normalIcon.Dispose();
        _pausedIcon.Dispose();
    }
}
