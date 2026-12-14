using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using WinHotKey.Native;

namespace WinHotKey.Services;

public sealed class SingleInstanceService : IDisposable
{
    private const int ConnectRetries = 5;
    private const int ConnectRetryDelayMs = 200;
    private const int ConnectTimeoutMs = 400;

    private readonly string _mutexName;
    private readonly string _pipeName;
    private readonly SecurityIdentifier _currentUserSid;
    private readonly object _activateLock = new();

    private Mutex? _mutex;
    private CancellationTokenSource? _cts;
    private Task? _serverTask;
    private Action? _activateHandler;
    private bool _pendingActivate;
    private bool _disposed;

    public SingleInstanceService()
    {
        _currentUserSid = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("현재 사용자 SID를 확인할 수 없습니다.");

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(_currentUserSid.Value));
        var sidHash = Convert.ToHexString(hashBytes)[..16];
        var sessionId = Process.GetCurrentProcess().SessionId;

        _mutexName = $@"Local\WinHotKey_{sidHash}";
        _pipeName = $"WinHotKey_{sessionId}_{sidHash}";
    }

    /// <summary>
    /// 첫 번째 인스턴스면 Mutex 획득 + Named Pipe 서버를 즉시 시작하고 true를 반환합니다.
    /// 이미 실행 중이면(--minimized가 아닐 때) 기존 인스턴스를 활성화한 뒤 false를 반환합니다.
    /// </summary>
    public bool TryAcquireOrNotifyExisting(bool isMinimizedLaunch)
    {
        var mutex = new Mutex(initiallyOwned: false, _mutexName, out _);
        var acquired = false;
        try
        {
            acquired = mutex.WaitOne(0, false);
        }
        catch (AbandonedMutexException)
        {
            // 이전 프로세스가 비정상 종료된 경우 정상 획득으로 처리
            acquired = true;
        }

        if (acquired)
        {
            _mutex = mutex;
            StartPipeServer();
            return true;
        }

        mutex.Dispose();

        // --minimized 중복 실행 시 창을 띄우지 않고 즉시 종료
        if (isMinimizedLaunch)
            return false;

        NotifyExistingInstance();
        return false;
    }

    public void SetActivateHandler(Action handler)
    {
        bool invokeNow;
        lock (_activateLock)
        {
            _activateHandler = handler;
            invokeNow = _pendingActivate;
            _pendingActivate = false;
        }

        if (invokeNow)
            handler();
    }

    private void StartPipeServer()
    {
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _serverTask = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var security = new PipeSecurity();
                    security.AddAccessRule(new PipeAccessRule(
                        _currentUserSid,
                        PipeAccessRights.ReadWrite,
                        AccessControlType.Allow));

                    await using var server = NamedPipeServerStreamAcl.Create(
                        _pipeName,
                        PipeDirection.InOut,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                        256,
                        256,
                        security);

                    await server.WaitForConnectionAsync(token).ConfigureAwait(false);

                    using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
                    await using var writer = new StreamWriter(server, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };

                    var hello = await reader.ReadLineAsync(token).ConfigureAwait(false);
                    if (!string.Equals(hello, "HELLO", StringComparison.Ordinal))
                        continue;

                    await writer.WriteLineAsync($"PID {Environment.ProcessId}").ConfigureAwait(false);

                    var cmd = await reader.ReadLineAsync(token).ConfigureAwait(false);
                    if (string.Equals(cmd, "ACTIVATE", StringComparison.Ordinal))
                    {
                        TriggerActivate();
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // 잘못된 클라이언트 연결 무시 후 계속 대기
                    try { await Task.Delay(50, token).ConfigureAwait(false); } catch { break; }
                }
            }
        }, token);
    }

    private void TriggerActivate()
    {
        Action? handler;
        lock (_activateLock)
        {
            handler = _activateHandler;
            if (handler is null)
                _pendingActivate = true;
        }

        handler?.Invoke();
    }

    private void NotifyExistingInstance()
    {
        for (var attempt = 0; attempt < ConnectRetries; attempt++)
        {
            try
            {
                using var client = new NamedPipeClientStream(
                    ".",
                    _pipeName,
                    PipeDirection.InOut,
                    PipeOptions.CurrentUserOnly);

                client.Connect(ConnectTimeoutMs);

                using var reader = new StreamReader(client, Encoding.UTF8, leaveOpen: true);
                using var writer = new StreamWriter(client, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };

                writer.WriteLine("HELLO");
                var response = reader.ReadLine();
                if (response is not null && response.StartsWith("PID ", StringComparison.Ordinal) &&
                    int.TryParse(response[4..], out var existingPid))
                {
                    NativeMethods.AllowSetForegroundWindow(existingPid);
                }

                writer.WriteLine("ACTIVATE");
                return;
            }
            catch
            {
                if (attempt + 1 < ConnectRetries)
                    Thread.Sleep(ConnectRetryDelayMs);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try { _cts?.Cancel(); } catch { }
        try { _serverTask?.Wait(500); } catch { }
        _cts?.Dispose();

        if (_mutex is not null)
        {
            try { _mutex.ReleaseMutex(); } catch { }
            _mutex.Dispose();
            _mutex = null;
        }
    }
}
