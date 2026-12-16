using System.Collections.Concurrent;
using System.Text;
using WinHotKey.Native;

namespace WinHotKey.Services;

public sealed class LoggingService : IDisposable
{
    private const long MaxFileSizeBytes = 5 * 1024 * 1024;
    private const int RetentionDays = 7;

    private readonly BlockingCollection<string> _queue = new(boundedCapacity: 2048);
    private readonly Thread _writerThread;
    private readonly string _logDir;
    private bool _disposed;

    public string LogDirectory => _logDir;

    public LoggingService(
        string? overrideLogDir = null,
        string? overrideBaseDir = null,
        bool? overrideIsPackaged = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideLogDir))
        {
            _logDir = overrideLogDir;
        }
        else
        {
            var isPackaged = overrideIsPackaged ?? PackageIdentityInterop.IsPackaged;
            var exeDir = overrideBaseDir ?? AppContext.BaseDirectory;
            var usePortableLogs = !isPackaged && File.Exists(Path.Combine(exeDir, "portable-logs.flag"));
            _logDir = usePortableLogs
                ? Path.Combine(exeDir, "logs")
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "WinHotKey",
                    "logs");
        }

        try
        {
            Directory.CreateDirectory(_logDir);
        }
        catch
        {
            // Ignore directory creation failure; writes will safely no-op
        }

        _writerThread = new Thread(ConsumeLoop)
        {
            IsBackground = true,
            Name = "WinHotKey-Logger",
        };
        _writerThread.Start();

        Task.Run(CleanupOldLogs);
    }

    public void Info(string eventName, string? details = null) => Enqueue("INF", eventName, details);
    public void Warn(string eventName, string? details = null) => Enqueue("WRN", eventName, details);
    public void Error(string eventName, string? details = null) => Enqueue("ERR", eventName, details);
    public void Debug(string eventName, string? details = null) => Enqueue("DBG", eventName, details);

    private void Enqueue(string level, string eventName, string? details)
    {
        if (_disposed) return;

        var ts = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz");
        var line = string.IsNullOrEmpty(details)
            ? $"{ts} [{level}] {eventName}"
            : $"{ts} [{level}] {eventName} {details}";

        try
        {
            _queue.TryAdd(line);
        }
        catch
        {
            // Never throw from logger
        }
    }

    private void ConsumeLoop()
    {
        foreach (var line in _queue.GetConsumingEnumerable())
        {
            try
            {
                var path = ResolveCurrentLogFilePath();
                File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Swallow logging I/O failures to avoid impacting app stability
            }
        }
    }

    private string ResolveCurrentLogFilePath()
    {
        var dateTag = DateTime.Now.ToString("yyyyMMdd");
        var basePath = Path.Combine(_logDir, $"winhotkey-{dateTag}.log");
        if (!File.Exists(basePath) || new FileInfo(basePath).Length < MaxFileSizeBytes)
            return basePath;

        for (var i = 1; i <= 99; i++)
        {
            var rolled = Path.Combine(_logDir, $"winhotkey-{dateTag}-{i}.log");
            if (!File.Exists(rolled) || new FileInfo(rolled).Length < MaxFileSizeBytes)
                return rolled;
        }

        return basePath;
    }

    private void CleanupOldLogs()
    {
        try
        {
            if (!Directory.Exists(_logDir)) return;
            var cutoff = DateTime.Now.AddDays(-RetentionDays);
            foreach (var file in Directory.EnumerateFiles(_logDir, "winhotkey-*.log"))
            {
                try
                {
                    if (File.GetLastWriteTime(file) < cutoff)
                        File.Delete(file);
                }
                catch
                {
                    // Ignore locked log files
                }
            }
        }
        catch
        {
            // Ignore cleanup failure
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
        _writerThread.Join(TimeSpan.FromSeconds(1));
        _queue.Dispose();
    }
}
