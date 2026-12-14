using WinHotKey.Core;
using Xunit;

namespace WinHotKey.Tests;

public sealed class StartupDecisionTests
{
    private const string CurrentExe = @"C:\Tools\WinHotKey\WinHotKey.exe";
    private const string OtherExe = @"C:\Downloads\WinHotKey\WinHotKey.exe";

    [Fact]
    public void Row1_NoRegistryValue_UncheckedAndSyncFalse()
    {
        var d = StartupDecision.Decide(null, CurrentExe, false, configStartAtLoginIntent: true);
        Assert.False(d.IsCheckedInUi);
        Assert.Equal(StartupReconcileAction.NoneUncheckedSyncConfigFalse, d.Action);
    }

    [Fact]
    public void Row2_RegisteredMatchesCurrent_CheckedNoAction()
    {
        var d = StartupDecision.Decide(CurrentExe.ToLowerInvariant(), CurrentExe, true, false);
        Assert.True(d.IsCheckedInUi);
        Assert.Equal(StartupReconcileAction.NoneChecked, d.Action);
    }

    [Fact]
    public void Row3_DifferentPathAndOldMissingAndIntentTrue_AutoUpdates()
    {
        var d = StartupDecision.Decide(OtherExe, CurrentExe, registeredFileExists: false, configStartAtLoginIntent: true);
        Assert.True(d.IsCheckedInUi);
        Assert.Equal(StartupReconcileAction.AutoUpdateToCurrentPath, d.Action);
    }

    [Fact]
    public void Row4_DifferentPathAndOldMissingAndIntentFalse_ShowsMismatchBanner()
    {
        var d = StartupDecision.Decide(OtherExe, CurrentExe, registeredFileExists: false, configStartAtLoginIntent: false);
        Assert.True(d.IsCheckedInUi);
        Assert.Equal(StartupReconcileAction.ShowMismatchBanner, d.Action);
        Assert.Equal(OtherExe, d.MismatchedRegisteredPath);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row5_DifferentPathAndOldStillExists_NeverAutoOverwrites(bool intent)
    {
        var d = StartupDecision.Decide(OtherExe, CurrentExe, registeredFileExists: true, configStartAtLoginIntent: intent);
        Assert.True(d.IsCheckedInUi);
        Assert.Equal(StartupReconcileAction.ShowMismatchBanner, d.Action);
        Assert.Equal(OtherExe, d.MismatchedRegisteredPath);
    }

    [Fact]
    public void ParseExePathAndStartupApprovedBinaryFlags()
    {
        Assert.Equal(@"C:\Program Files\WinHotKey\WinHotKey.exe",
            StartupDecision.ParseExePathFromRunValue("\"C:\\Program Files\\WinHotKey\\WinHotKey.exe\" --minimized"));
        Assert.Equal(@"C:\Tools\WinHotKey.exe",
            StartupDecision.ParseExePathFromRunValue(@"C:\Tools\WinHotKey.exe --minimized"));

        Assert.False(StartupDecision.IsDisabledByTaskManager(null));
        Assert.False(StartupDecision.IsDisabledByTaskManager([0x02, 0x00, 0x00, 0x00]));
        Assert.False(StartupDecision.IsDisabledByTaskManager([0x06, 0x00, 0x00, 0x00]));
        Assert.True(StartupDecision.IsDisabledByTaskManager([0x03, 0x00, 0x00, 0x00]));
        Assert.True(StartupDecision.IsDisabledByTaskManager([0x07, 0x00, 0x00, 0x00]));
    }
}
