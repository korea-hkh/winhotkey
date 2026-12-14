using System.Diagnostics;
using WinHotKey.Core;
using WinHotKey.Native;

namespace WinHotKey.Services;

[Flags]
public enum SuspendReason
{
    None = 0,
    UserPause = 1 << 0,
    Recording = 1 << 1,
    Picking = 1 << 2,
}

public interface IGlobalHotkeyService : IDisposable
{
    SuspendReason ActiveSuspensions { get; }
    bool IsSuspended { get; }
    event Action<Guid>? HotkeyPressed;
    event Action? VolumeDeviceChanged;

    IReadOnlyList<Guid> ApplyAll(IReadOnlyDictionary<Guid, KeyCombination> desired);
    void Suspend(SuspendReason reason);
    IReadOnlyList<Guid> Resume(SuspendReason reason);
}

public sealed class GlobalHotkeyService : IGlobalHotkeyService
{
    private const double DebounceMilliseconds = 200.0;
    private const int MaxHotkeyId = 0xBFFF;

    private readonly INativeHotkeyApi _nativeApi;
    private readonly LoggingService? _logger;

    private readonly Dictionary<int, Guid> _idToItem = new();
    private readonly Dictionary<Guid, long> _lastTriggerTimestamp = new();
    private Dictionary<Guid, KeyCombination> _desired = new();

    private int _nextId = 1;
    private SuspendReason _suspensions = SuspendReason.None;
    private bool _disposed;

    public SuspendReason ActiveSuspensions => _suspensions;
    public bool IsSuspended => _suspensions != SuspendReason.None;

    public event Action<Guid>? HotkeyPressed;
    public event Action? VolumeDeviceChanged;

    public GlobalHotkeyService(INativeHotkeyApi nativeApi, LoggingService? logger = null)
    {
        _nativeApi = nativeApi;
        _logger = logger;
        _nativeApi.HotkeyMessageReceived += OnNativeHotkeyReceived;
        _nativeApi.VolumeDeviceChanged += OnVolumeDeviceChanged;
    }

    public IReadOnlyList<Guid> ApplyAll(IReadOnlyDictionary<Guid, KeyCombination> desired)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _desired = new Dictionary<Guid, KeyCombination>(desired);

        if (IsSuspended)
            return [];

        return ReapplyInternal();
    }

    public void Suspend(SuspendReason reason)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (reason == SuspendReason.None) return;

        var wasSuspended = IsSuspended;
        _suspensions |= reason;

        if (!wasSuspended && IsSuspended)
        {
            UnregisterAllInternal();
        }
    }

    public IReadOnlyList<Guid> Resume(SuspendReason reason)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (reason == SuspendReason.None) return [];

        var wasSuspended = IsSuspended;
        _suspensions &= ~reason;

        if (wasSuspended && !IsSuspended)
        {
            return ReapplyInternal();
        }

        return [];
    }

    private IReadOnlyList<Guid> ReapplyInternal()
    {
        UnregisterAllInternal();

        var failed = new List<Guid>();
        foreach (var (itemId, combo) in _desired)
        {
            var id = AllocateNextId();
            var mods = ToNativeModifiers(combo.Modifiers) | NativeMethods.MOD_NOREPEAT;
            var vk = (uint)combo.VirtualKey;

            if (_nativeApi.RegisterHotKey(id, mods, vk, out var err))
            {
                _idToItem[id] = itemId;
            }
            else
            {
                failed.Add(itemId);
                _logger?.Warn(
                    "hotkey.register_failed",
                    $"item={itemId} vk=0x{combo.VirtualKey:X2} mods={string.Join(",", combo.ToModifierNames())} error={err}");
            }
        }

        return failed;
    }

    private void UnregisterAllInternal()
    {
        foreach (var id in _idToItem.Keys)
        {
            _nativeApi.UnregisterHotKey(id);
        }
        _idToItem.Clear();
    }

    private int AllocateNextId()
    {
        if (_nextId > MaxHotkeyId)
            _nextId = 1;

        while (_idToItem.ContainsKey(_nextId))
        {
            _nextId++;
            if (_nextId > MaxHotkeyId)
                _nextId = 1;
        }

        return _nextId++;
    }

    private void OnNativeHotkeyReceived(int hotkeyId)
    {
        if (IsSuspended) return;
        if (!_idToItem.TryGetValue(hotkeyId, out var itemId)) return;

        var now = Stopwatch.GetTimestamp();
        if (_lastTriggerTimestamp.TryGetValue(itemId, out var prev))
        {
            var elapsedMs = (now - prev) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs < DebounceMilliseconds)
                return;
        }

        _lastTriggerTimestamp[itemId] = now;
        HotkeyPressed?.Invoke(itemId);
    }

    private void OnVolumeDeviceChanged() => VolumeDeviceChanged?.Invoke();

    public static uint ToNativeModifiers(HotkeyModifier modifiers)
    {
        uint native = 0;
        if ((modifiers & HotkeyModifier.Alt) != 0) native |= NativeMethods.MOD_ALT;
        if ((modifiers & HotkeyModifier.Control) != 0) native |= NativeMethods.MOD_CONTROL;
        if ((modifiers & HotkeyModifier.Shift) != 0) native |= NativeMethods.MOD_SHIFT;
        return native;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _nativeApi.HotkeyMessageReceived -= OnNativeHotkeyReceived;
        _nativeApi.VolumeDeviceChanged -= OnVolumeDeviceChanged;
        UnregisterAllInternal();
        _nativeApi.Dispose();
    }
}
