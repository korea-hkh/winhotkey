using WinHotKey.Core;
using WinHotKey.Core.Config;
using WinHotKey.Core.Localization;
using WinHotKey.Native;

namespace WinHotKey.Services;

public enum StorageMode
{
    Portable,
    Standard,
    Store,
}

public enum ReadOnlyReasonKind
{
    None,
    PortableNotWritable,
    StandardNotWritable,
    NewerSchema,
}

public sealed record ConfigLoadInfo(
    AppConfig Config,
    StorageMode Mode,
    string ConfigPath,
    bool IsReadOnly,
    string? ReadOnlyReason,
    bool IsInCloudSyncFolder,
    string? RecoveryNotice,
    ReadOnlyReasonKind ReadOnlyKind = ReadOnlyReasonKind.None,
    string? ReadOnlyDetail = null,
    string? NewerSchemaMinAppVersion = null,
    int? NewerSchemaVersion = null);

public sealed class ConfigService : IDisposable
{
    private const int SaveDebounceMs = 300;
    private const int SaveRetryIntervalMs = 30_000;

    private readonly AtomicFileWriter _writer;
    private readonly LoggingService? _logger;
    private readonly IEnumerable<IConfigMigration>? _migrations;
    private readonly string _baseDirectory;
    private readonly string _standardConfigDir;
    private readonly bool _isPackaged;

    private readonly object _saveLock = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    private Timer? _debounceTimer;
    private Timer? _retryTimer;
    private byte[]? _pendingBytes;
    private volatile bool _dirty;
    private bool _disposed;

    public StorageMode Mode { get; private set; }
    public string ConfigPath { get; private set; } = string.Empty;
    public bool IsReadOnly { get; private set; }
    public string? ReadOnlyReason { get; private set; }
    public bool IsInCloudSyncFolder { get; private set; }
    public bool IsDirty => _dirty;

    public event Action<bool, string?>? SaveStateChanged;

    public ConfigService(
        AtomicFileWriter? writer = null,
        LoggingService? logger = null,
        string? overrideBaseDir = null,
        string? overrideStandardDir = null,
        IEnumerable<IConfigMigration>? migrations = null,
        bool? overrideIsPackaged = null)
    {
        _writer = writer ?? new AtomicFileWriter();
        _logger = logger;
        _migrations = migrations;
        _baseDirectory = overrideBaseDir ?? AppContext.BaseDirectory;
        _standardConfigDir = overrideStandardDir
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinHotKey");
        _isPackaged = overrideIsPackaged ?? PackageIdentityInterop.IsPackaged;
    }

    public ConfigLoadInfo InitializeAndLoad()
    {
        // 1. 저장 모드 결정 (시작 시 1회 확정)
        string configDir;
        if (_isPackaged)
        {
            Mode = StorageMode.Store;
            configDir = _standardConfigDir;
            IsInCloudSyncFolder = false;
        }
        else
        {
            var hasPortableFlag = File.Exists(Path.Combine(_baseDirectory, "portable.flag"));
            var hasLocalConfig = File.Exists(Path.Combine(_baseDirectory, "config.json"));

            Mode = (hasPortableFlag || hasLocalConfig) ? StorageMode.Portable : StorageMode.Standard;
            configDir = Mode == StorageMode.Portable ? _baseDirectory : _standardConfigDir;
            IsInCloudSyncFolder = PathNormalizer.IsLikelyCloudSyncPath(configDir);
        }

        ConfigPath = Path.Combine(configDir, "config.json");

        // 2. 쓰기 가능 여부 확인
        var writable = TestDirectoryWritable(configDir, out var writeError);
        if (!writable)
            IsReadOnly = true;

        // 3. 로드 및 손상 복구
        var (config, newerSchema, detectedMinAppVersion, recoveryNotice) = LoadOrRecover(ConfigPath);
        var lang = Strings.ParseLanguageCode(config.Settings.Language);
        config.Settings.Language = Strings.ToCode(lang);

        var readOnlyKind = ReadOnlyReasonKind.None;
        string? readOnlyDetail = null;

        if (!writable)
        {
            readOnlyKind = Mode == StorageMode.Portable
                ? ReadOnlyReasonKind.PortableNotWritable
                : ReadOnlyReasonKind.StandardNotWritable;
            readOnlyDetail = writeError ?? string.Empty;
            ReadOnlyReason = FormatReadOnlyBannerText(readOnlyKind, readOnlyDetail, null, lang);
        }

        if (newerSchema)
        {
            IsReadOnly = true;
            readOnlyKind = ReadOnlyReasonKind.NewerSchema;
            readOnlyDetail = null;
            ReadOnlyReason = FormatReadOnlyBannerText(readOnlyKind, null, detectedMinAppVersion, lang);
        }

        _logger?.Info("config.loaded", $"mode={Mode} path=\"{ConfigPath}\" readonly={IsReadOnly} kind={readOnlyKind} schema={config.SchemaVersion} items={config.Items.Count}");

        return new ConfigLoadInfo(
            Config: config,
            Mode: Mode,
            ConfigPath: ConfigPath,
            IsReadOnly: IsReadOnly,
            ReadOnlyReason: ReadOnlyReason,
            IsInCloudSyncFolder: IsInCloudSyncFolder,
            RecoveryNotice: recoveryNotice,
            ReadOnlyKind: readOnlyKind,
            ReadOnlyDetail: readOnlyDetail,
            NewerSchemaMinAppVersion: detectedMinAppVersion,
            NewerSchemaVersion: newerSchema ? config.SchemaVersion : null);
    }

    public static string FormatReadOnlyBannerText(
        ReadOnlyReasonKind kind,
        string? detail,
        string? minAppVersion,
        AppLanguage language)
    {
        return kind switch
        {
            ReadOnlyReasonKind.PortableNotWritable =>
                Strings.Get("Banner.ReadOnlyPrefix", language) +
                Strings.FormatFor(language, "Config.ReadOnlyPortable", detail ?? string.Empty),
            ReadOnlyReasonKind.StandardNotWritable =>
                Strings.Get("Banner.ReadOnlyPrefix", language) +
                Strings.FormatFor(language, "Config.ReadOnlyStandard", detail ?? string.Empty),
            ReadOnlyReasonKind.NewerSchema =>
                !string.IsNullOrWhiteSpace(minAppVersion)
                    ? Strings.FormatFor(language, "Config.ReadOnlyNewerSchemaWithVersion", minAppVersion)
                    : Strings.Get("Config.ReadOnlyNewerSchemaGeneric", language),
            _ => string.Empty,
        };
    }

    public void RequestSave(AppConfig configSnapshot)
    {
        if (_disposed || IsReadOnly) return;

        // UI 스레드에서 스냅샷 직렬화 (byte[])
        var bytes = ConfigSerializer.SerializeToUtf8Bytes(configSnapshot);

        lock (_saveLock)
        {
            _pendingBytes = bytes;
            _dirty = true;
            _debounceTimer ??= new Timer(_ => _ = FlushPendingAsync(), null, Timeout.Infinite, Timeout.Infinite);
            _debounceTimer.Change(SaveDebounceMs, Timeout.Infinite);
        }
    }

    public void FlushSync(int timeoutMs = 3000)
    {
        if (_disposed || IsReadOnly || !_dirty) return;

        try
        {
            FlushPendingAsync().Wait(timeoutMs);
        }
        catch
        {
            // Best-effort sync flush on shutdown
        }
    }

    private async Task FlushPendingAsync()
    {
        if (_disposed || IsReadOnly) return;

        await _writeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            while (true)
            {
                byte[]? bytesToWrite;
                lock (_saveLock)
                {
                    if (!_dirty || _pendingBytes is null)
                        return;
                    bytesToWrite = _pendingBytes;
                }

                try
                {
                    _writer.Write(ConfigPath, bytesToWrite);
                    lock (_saveLock)
                    {
                        if (ReferenceEquals(_pendingBytes, bytesToWrite))
                        {
                            _dirty = false;
                            _pendingBytes = null;
                            _retryTimer?.Change(Timeout.Infinite, Timeout.Infinite);
                        }
                    }
                    SaveStateChanged?.Invoke(true, null);
                }
                catch (Exception ex)
                {
                    _logger?.Warn("config.save_failed", $"path=\"{ConfigPath}\" ex=\"{ex.Message}\"");
                    SaveStateChanged?.Invoke(false, Strings.Get("Config.SaveRetrying"));
                    ScheduleRetry();
                    return;
                }
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private void ScheduleRetry()
    {
        lock (_saveLock)
        {
            if (_disposed) return;
            _retryTimer ??= new Timer(_ => _ = FlushPendingAsync(), null, Timeout.Infinite, Timeout.Infinite);
            _retryTimer.Change(SaveRetryIntervalMs, Timeout.Infinite);
        }
    }

    private (AppConfig Config, bool IsNewerSchema, string? MinAppVersion, string? RecoveryNotice) LoadOrRecover(string configPath)
    {
        if (!File.Exists(configPath))
            return (new AppConfig(), false, null, null);

        try
        {
            var json = File.ReadAllText(configPath);
            var parsed = ConfigSerializer.Deserialize(json, _migrations);
            return (parsed.Config, parsed.IsNewerUnsupportedSchema, parsed.DetectedMinAppVersion, null);
        }
        catch (Exception primaryEx)
        {
            _logger?.Warn("config.load_failed", $"path=\"{configPath}\" ex=\"{primaryEx.Message}\"");
        }

        // 백업(.bak)에서 복구 시도
        var bakPath = configPath + ".bak";
        if (File.Exists(bakPath))
        {
            try
            {
                var bakJson = File.ReadAllText(bakPath);
                var parsed = ConfigSerializer.Deserialize(bakJson, _migrations);
                if (!IsReadOnly)
                {
                    try { File.Copy(bakPath, configPath, overwrite: true); } catch { }
                }
                _logger?.Warn("config.recovered", $"from=\"{bakPath}\"");
                var bakLang = Strings.ParseLanguageCode(parsed.Config.Settings.Language);
                return (
                    parsed.Config,
                    parsed.IsNewerUnsupportedSchema,
                    parsed.DetectedMinAppVersion,
                    Strings.Get("Config.RecoveredBak", bakLang));
            }
            catch (Exception bakEx)
            {
                _logger?.Error("config.bak_failed", $"path=\"{bakPath}\" ex=\"{bakEx.Message}\"");
            }
        }

        // 본 파일과 백업 모두 손상 -> 원본을 .corrupt.<timestamp>로 보존 후 초기 설정 기동
        var corruptPath = $"{configPath}.corrupt.{DateTime.Now:yyyyMMddHHmmss}";
        try
        {
            if (!IsReadOnly && File.Exists(configPath))
                File.Move(configPath, corruptPath, overwrite: true);
        }
        catch
        {
            // Ignore move failure
        }

        _logger?.Error("config.corrupt", $"quarantined=\"{corruptPath}\"");
        return (
            new AppConfig(),
            false,
            null,
            Strings.Format("Config.CorruptReset", Path.GetFileName(corruptPath)));
    }

    private static bool TestDirectoryWritable(string dir, out string? error)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, $".write-test-{Guid.NewGuid():N}");
            using (File.Create(probe)) { }
            File.Delete(probe);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _debounceTimer?.Dispose();
        _retryTimer?.Dispose();
        _writeGate.Dispose();
    }
}
