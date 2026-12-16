using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using WinHotKey.Core;
using WinHotKey.Core.Localization;
using WinHotKey.Native;
using WinHotKey.Services;
using WinHotKey.ViewModels;
using WinHotKey.Views;

namespace WinHotKey;

public partial class App : Application
{
    private SingleInstanceService? _singleInstance;
    private LoggingService? _logger;
    private ConfigService? _configService;
    private GlobalHotkeyService? _hotkeyService;
    private LaunchCoordinator? _launchCoordinator;
    private PathHealthService? _pathHealthService;
    private IStartupService? _startupService;
    private InstalledAppsService? _installedAppsService;
    private OsdFeedbackService? _osdService;
    private TrayIconService? _trayService;
    private MainViewModel? _mainViewModel;
    private MainWindow? _mainWindow;
    private bool _isShuttingDown;

    protected override void OnStartup(StartupEventArgs e)
    {
        var startupSw = Stopwatch.StartNew();

        // R-5: 고대비 모드에서는 Fluent 테마 대신 시스템 고대비 테마(None)로 안전 전환
        if (SystemParameters.HighContrast)
            ThemeMode = ThemeMode.None;

        base.OnStartup(e);

        // 1. 명령줄 파싱 (--minimized) 및 (v1.3.4 MSIX) ActivationKind.StartupTask 판별
        var isMinimized =
            e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase))
            || IsStartupTaskActivation();

        // 2~3. 단일 인스턴스 판정 + Named Pipe 서버 즉시 시작
        _singleInstance = new SingleInstanceService();
        if (!_singleInstance.TryAcquireOrNotifyExisting(isMinimized))
        {
            Shutdown(0);
            return;
        }

        // 전역 예외 훅 등록
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        SessionEnding += OnSessionEnding;

        // 4. 로거 시작
        _logger = new LoggingService();
        _logger.Info("app.start", $"version={AppVersionInfo.Current} minimized={isMinimized} packaged={PackageIdentityInterop.IsPackaged}");

        // 5. 설정 저장 모드 결정 및 로드/복구 + UI 언어 초기화
        _configService = new ConfigService(logger: _logger);
        var loadInfo = _configService.InitializeAndLoad();
        Strings.Instance.SetLanguageCode(loadInfo.Config.Settings.Language);

        // 6. 숨김 최상위 메시지 창 + 전용 마우스 훅 스레드(지연 활성화) + 전역 단축키 서비스
        var messageWindow = new HiddenMessageWindow();
        var mouseHookThread = new DedicatedMouseHookThread(Dispatcher, _logger);
        _hotkeyService = new GlobalHotkeyService(messageWindow, _logger, mouseHookThread);

        // 7. 실행 코디네이터(F-11 스마트 포커스 / F-14 앱 토글) + 설치 앱 감지 + OSD + 경로 점검 + 자동 실행
        _installedAppsService = new InstalledAppsService(_logger);
        _osdService = new OsdFeedbackService();

        var focusService = new WindowFocusService();
        var newWindowFolder = new ShellExecuteLaunchStrategy();
        var focusFolder = new FocusOrOpenFolderStrategy(newWindowFolder, focusService);
        var newWindowApp = new AppLaunchStrategy();
        var focusApp = new FocusOrToggleAppStrategy(newWindowApp, focusService);
        var urlStrategy = new UrlLaunchStrategy();
        var clickStrategy = new ScreenClickLaunchStrategy();

        _launchCoordinator = new LaunchCoordinator(
            newWindowFolderStrategy: newWindowFolder,
            focusFolderStrategy: focusFolder,
            newWindowAppStrategy: newWindowApp,
            focusAppStrategy: focusApp,
            urlLaunchStrategy: urlStrategy,
            clickLaunchStrategy: clickStrategy,
            defaultLaunchModeProvider: () => _mainViewModel?.EffectiveDefaultLaunchMode ?? LaunchMode.FocusExisting,
            dispatcher: Dispatcher,
            logger: _logger);

        _pathHealthService = new PathHealthService(
            Dispatcher,
            _logger,
            () => _mainViewModel?.GetModelSnapshot() ?? [],
            _installedAppsService);

        _startupService = CreateStartupService(_logger);

        // 8. 시스템 트레이 아이콘
        _trayService = new TrayIconService(
            isPausedProvider: () => _mainViewModel?.IsUserPaused ?? false);

        // 9. ViewModel 구성 및 이벤트 배선
        _mainViewModel = new MainViewModel(
            loadInfo,
            _hotkeyService,
            _launchCoordinator,
            _pathHealthService,
            _configService,
            _startupService,
            _trayService,
            _installedAppsService,
            _osdService,
            new WindowsDropPathInspector(),
            _logger);

        _hotkeyService.HotkeyPressed += itemId =>
        {
            var ts = Stopwatch.GetTimestamp();
            _mainViewModel.HandleHotkeyTriggered(itemId, ts);
        };
        _hotkeyService.VolumeDeviceChanged += () => _pathHealthService.NotifyVolumeDeviceChanged();

        _trayService.OpenSettingsRequested += ShowMainWindow;
        _trayService.TogglePauseRequested += () => _mainViewModel.TogglePause();
        _trayService.ExitRequested += ExplicitExit;

        // 전역 단축키 등록 적용
        _mainViewModel.ApplyAllHotkeysAndUpdateStatus();

        // 중복 실행 IPC 활성화 핸들러 연결
        _singleInstance.SetActivateHandler(() => Dispatcher.BeginInvoke(ShowMainWindow));

        // 10. --minimized가 아닐 때만 MainWindow 생성 및 표시 (지연 생성)
        if (!isMinimized)
        {
            ShowMainWindow();
        }

        // 백그라운드: 경로 상태 점검 + 등록된 앱 아이콘 선로딩 + 자동 실행 정합성 확인(비차단)
        if (loadInfo.Config.Items.Any(i => i.IsAppType))
            _ = _installedAppsService.GetInstalledAppsAsync();

        _pathHealthService.CheckAll(loadInfo.Config.Items);

        var startAtLoginIntent = loadInfo.Config.Settings.StartAtLogin;
        _ = _startupService.ReconcileAsync(
                startAtLoginIntent,
                syncVal => Dispatcher.BeginInvoke(() =>
                {
                    loadInfo.Config.Settings.StartAtLogin = syncVal;
                    _configService?.RequestSave(loadInfo.Config);
                }))
            .ContinueWith(
                t =>
                {
                    if (t.Status == TaskStatus.RanToCompletion)
                        Dispatcher.BeginInvoke(() => _mainViewModel?.ApplyStartupReconciliation(t.Result));
                },
                TaskScheduler.Default);

        startupSw.Stop();
        _logger.Info("startup.complete", $"elapsed_ms={startupSw.ElapsedMilliseconds} mode={loadInfo.Mode} packaged={PackageIdentityInterop.IsPackaged}");
    }

    private static bool IsStartupTaskActivation()
    {
#if MSIX_PACKAGED
        if (!PackageIdentityInterop.IsPackaged)
            return false;

        try
        {
            var args = global::Windows.ApplicationModel.AppInstance.GetActivatedEventArgs();
            return args?.Kind == global::Windows.ApplicationModel.Activation.ActivationKind.StartupTask;
        }
        catch
        {
            return false;
        }
#else
        return false;
#endif
    }

    private static IStartupService CreateStartupService(LoggingService logger)
    {
#if MSIX_PACKAGED
        if (PackageIdentityInterop.IsPackaged)
            return new MsixStartupService(MsixStartupService.DefaultTaskId, logger);
#endif
        return new StartupService(logger);
    }

    private void ShowMainWindow()
    {
        if (_isShuttingDown || _mainViewModel is null) return;

        if (_mainWindow is null)
        {
            _mainWindow = new MainWindow(
                _mainViewModel,
                onHiddenToTrayFirstTime: () =>
                {
                    _trayService?.ShowBalloon(
                        "WinHotKey",
                        Strings.Get("Tray.Balloon.FirstHide"));
                });
        }

        if (!_mainWindow.IsVisible)
            _mainWindow.Show();

        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;

        _mainWindow.Activate();
    }

    private void ExplicitExit()
    {
        if (_isShuttingDown) return;
        _isShuttingDown = true;

        _mainWindow?.AllowCloseForShutdown();
        _mainWindow?.Close();

        CleanupResources();
        Shutdown(0);
    }

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        if (_isShuttingDown) return;
        _isShuttingDown = true;
        CleanupResources();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        CleanupResources();
        base.OnExit(e);
    }

    private void CleanupResources()
    {
        try { _configService?.FlushSync(3000); } catch { }
        try { _mainViewModel?.Dispose(); } catch { }
        try { _hotkeyService?.Dispose(); } catch { }
        try { _pathHealthService?.Dispose(); } catch { }
        try { _launchCoordinator?.Dispose(); } catch { }
        try { _osdService?.Dispose(); } catch { }
        try { _singleInstance?.Dispose(); } catch { }
        try { _trayService?.Dispose(); } catch { }
        try { _configService?.Dispose(); } catch { }
        try
        {
            _logger?.Info("app.exit");
            _logger?.Dispose();
        }
        catch { }

        _mainViewModel = null;
        _hotkeyService = null;
        _pathHealthService = null;
        _launchCoordinator = null;
        _osdService = null;
        _singleInstance = null;
        _trayService = null;
        _configService = null;
        _logger = null;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.Error("unhandled.dispatcher", $"ex=\"{e.Exception}\"");
        MessageBox.Show(
            Strings.Format("Error.UnhandledMessage", e.Exception.Message),
            Strings.Get("Error.UnhandledTitle"),
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        _logger?.Error("unhandled.domain", $"ex=\"{e.ExceptionObject}\"");
        try { _trayService?.Dispose(); } catch { }
        try { _logger?.Dispose(); } catch { }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _logger?.Error("unhandled.task", $"ex=\"{e.Exception}\"");
        e.SetObserved();
    }
}
