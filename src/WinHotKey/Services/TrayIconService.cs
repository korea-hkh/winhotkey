using System.Reflection;
using WinHotKey.Core;
using WinHotKey.Core.Config;
using WinHotKey.Core.Localization;
using DrawingIcon = System.Drawing.Icon;
using WinForms = System.Windows.Forms;

namespace WinHotKey.Services;

public sealed record QuickOpenEntry(
    HotkeyItemModel Item,
    string DisplayName,
    string? ShortcutText,
    PathStatus PathStatus);

public sealed class TrayIconService : IDisposable
{
    private const int MaxQuickOpenItems = 10;

    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly System.Drawing.Font _boldMenuFont;
    private readonly DrawingIcon _normalIcon;
    private readonly DrawingIcon _pausedIcon;
    private readonly Func<IReadOnlyList<QuickOpenEntry>> _quickOpenProvider;
    private readonly Func<bool> _isPausedProvider;
    private bool _disposed;

    public event Action? OpenSettingsRequested;
    public event Action<HotkeyItemModel>? QuickOpenRequested;
    public event Action? TogglePauseRequested;
    public event Action? ExitRequested;

    public TrayIconService(
        Func<IReadOnlyList<QuickOpenEntry>> quickOpenProvider,
        Func<bool> isPausedProvider)
    {
        _quickOpenProvider = quickOpenProvider;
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

        // 화면 클릭(click) 항목은 트레이 메뉴 닫힘·포커스 충돌 방지를 위해 빠른 열기 목록에서 제외 (PRD F-16)
        var entries = _quickOpenProvider()
            .Where(x => x.Item.IsSupportedType && !x.Item.IsClickType && x.PathStatus != PathStatus.Missing)
            .ToList();

        if (entries.Count > 0)
        {
            _menu.Items.Add(new WinForms.ToolStripSeparator());

            var shown = entries.Take(MaxQuickOpenItems).ToList();
            foreach (var entry in shown)
            {
                var label = string.IsNullOrWhiteSpace(entry.ShortcutText)
                    ? entry.DisplayName
                    : $"{entry.DisplayName}\t{entry.ShortcutText}";

                var menuItem = new WinForms.ToolStripMenuItem(label);
                var captured = entry.Item;
                menuItem.Click += (_, _) => QuickOpenRequested?.Invoke(captured);
                _menu.Items.Add(menuItem);
            }

            if (entries.Count > MaxQuickOpenItems)
            {
                var moreItem = new WinForms.ToolStripMenuItem(Strings.Format("Tray.Menu.More", entries.Count - MaxQuickOpenItems));
                moreItem.Click += (_, _) => OpenSettingsRequested?.Invoke();
                _menu.Items.Add(moreItem);
            }
        }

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
