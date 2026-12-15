using WinHotKey.Core;
using WinHotKey.Native;
using WinHotKey.Services;
using Xunit;

namespace WinHotKey.Tests;

public sealed class GlobalHotkeyServiceTests
{
    [Fact]
    public void ApplyAll_AlwaysIncludesModNoRepeat_AndReturnsFailedItems()
    {
        var fake = new FakeNativeHotkeyApi();
        fake.BlockedVirtualKeys.Add('2');

        using var service = new GlobalHotkeyService(fake);
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();

        var desired = new Dictionary<Guid, KeyCombination>
        {
            [id1] = new(HotkeyModifier.Control | HotkeyModifier.Alt, '1'),
            [id2] = new(HotkeyModifier.Control | HotkeyModifier.Alt, '2'),
        };

        var failed = service.ApplyAll(desired);

        Assert.Single(failed);
        Assert.Equal(id2, failed[0]);
        Assert.Single(fake.Registered);
        var registered = fake.Registered.Values.Single();
        Assert.NotEqual(0u, registered.Mods & NativeMethods.MOD_NOREPEAT);
    }

    [Fact]
    public void SuspendReason_OverlappingUserPauseAndRecording_PreservesUserPause()
    {
        var fake = new FakeNativeHotkeyApi();
        using var service = new GlobalHotkeyService(fake);
        var id1 = Guid.NewGuid();

        service.ApplyAll(new Dictionary<Guid, KeyCombination>
        {
            [id1] = new(HotkeyModifier.Control | HotkeyModifier.Alt, '1'),
        });
        Assert.Single(fake.Registered);

        // 1. 사용자 일시 중지
        service.Suspend(SuspendReason.UserPause);
        Assert.Empty(fake.Registered);
        Assert.True(service.IsSuspended);

        // 2. 일시 중지 상태에서 녹화 진입 후 종료
        service.Suspend(SuspendReason.Recording);
        service.Resume(SuspendReason.Recording);

        // UserPause가 남아 있으므로 단축키가 재등록되면 안 됨!
        Assert.True(service.IsSuspended);
        Assert.Empty(fake.Registered);

        // 3. 사용자 일시 중지 해제 -> 비로소 재등록
        var failed = service.Resume(SuspendReason.UserPause);
        Assert.Empty(failed);
        Assert.False(service.IsSuspended);
        Assert.Single(fake.Registered);
    }

    [Fact]
    public void HotkeyPressed_DebouncesRapidDuplicateTriggers()
    {
        var fake = new FakeNativeHotkeyApi();
        using var service = new GlobalHotkeyService(fake);
        var id1 = Guid.NewGuid();

        service.ApplyAll(new Dictionary<Guid, KeyCombination>
        {
            [id1] = new(HotkeyModifier.Control | HotkeyModifier.Alt, '1'),
        });

        var count = 0;
        service.HotkeyPressed += _ => count++;

        var registeredId = fake.Registered.Keys.Single();
        fake.SimulateHotkey(registeredId);
        fake.SimulateHotkey(registeredId); // 200ms 이내 중복 무시

        Assert.Equal(1, count);
    }

    private sealed class FakeNativeHotkeyApi : INativeHotkeyApi
    {
        public Dictionary<int, (uint Mods, uint Vk)> Registered { get; } = new();
        public HashSet<int> BlockedVirtualKeys { get; } = [];

        public event Action<int>? HotkeyMessageReceived;
        public event Action? VolumeDeviceChanged;
#pragma warning disable CS0067
        public event Action? SystemResumedOrUnlocked;
#pragma warning restore CS0067

        public bool RegisterHotKey(int id, uint fsModifiers, uint vk, out int win32Error)
        {
            if (BlockedVirtualKeys.Contains((int)vk))
            {
                win32Error = NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED;
                return false;
            }
            Registered[id] = (fsModifiers, vk);
            win32Error = 0;
            return true;
        }

        public bool UnregisterHotKey(int id) => Registered.Remove(id);

        public void SimulateHotkey(int id) => HotkeyMessageReceived?.Invoke(id);
        public void SimulateDeviceChange() => VolumeDeviceChanged?.Invoke();

        public void Dispose() => Registered.Clear();
    }
}
