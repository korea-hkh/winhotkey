using WinHotKey.Core;
using WinHotKey.Core.Config;
using Xunit;

namespace WinHotKey.Tests;

public sealed class RecordingSessionTests
{
    [Fact]
    public void BeginAndCancel_SuspendsAndResumesRecording()
    {
        var session = new RecordingSession();
        var itemId = Guid.NewGuid();

        var begin = session.Begin(itemId, null);
        Assert.Equal(RecordingState.Recording, begin.State);
        Assert.True(begin.SuspendRecording);
        Assert.True(begin.StartOrResetTimer);

        var cancel = session.HandleCapture(CaptureAction.Cancelled, []);
        Assert.Equal(RecordingState.Idle, cancel.State);
        Assert.True(cancel.ResumeRecording);
        Assert.True(cancel.StopTimer);
    }

    [Fact]
    public void PendingConfirm_IgnoresDeactivatedAndTimeout_AndCommitsOnAccept()
    {
        var session = new RecordingSession();
        var itemId = Guid.NewGuid();
        var f5 = new KeyCombination(HotkeyModifier.None, 0x74);

        session.Begin(itemId, null);

        var warn = session.HandleCapture(CaptureAction.FromCandidate(f5), []);
        Assert.Equal(RecordingState.PendingConfirm, warn.State);
        Assert.True(warn.PromptWarning);
        Assert.True(warn.StopTimer);

        // 확인 모달 표시 중 메인 창 비활성화·타임아웃은 녹화를 취소하지 않아야 함 (T-19)
        var deactivated = session.HandleWindowDeactivated();
        Assert.Equal(RecordingState.PendingConfirm, deactivated.State);
        Assert.False(deactivated.ResumeRecording);

        var timedOut = session.HandleTimeout();
        Assert.Equal(RecordingState.PendingConfirm, timedOut.State);

        // 계속 선택 -> Committing -> CompleteCommit -> Idle
        var commit = session.HandleConfirmDecision(accepted: true);
        Assert.Equal(RecordingState.Committing, commit.State);
        Assert.True(commit.CommitRequested);
        Assert.Equal(f5, commit.CommitCombination);

        var done = session.CompleteCommit();
        Assert.Equal(RecordingState.Idle, done.State);
        Assert.True(done.ResumeRecording);
    }

    [Fact]
    public void PendingConfirm_CancelReturnsToIdleAndResumes()
    {
        var session = new RecordingSession();
        var itemId = Guid.NewGuid();
        var f5 = new KeyCombination(HotkeyModifier.None, 0x74);

        session.Begin(itemId, null);
        session.HandleCapture(CaptureAction.FromCandidate(f5), []);

        var cancel = session.HandleConfirmDecision(accepted: false);
        Assert.Equal(RecordingState.Idle, cancel.State);
        Assert.True(cancel.ResumeRecording);
        Assert.False(cancel.CommitRequested);
    }

    [Fact]
    public void BlockedOrDuplicate_StaysInRecordingAndResetsTimer()
    {
        var session = new RecordingSession();
        var itemId = Guid.NewGuid();
        var ctrlC = new KeyCombination(HotkeyModifier.Control, 'C');

        session.Begin(itemId, null);
        var blocked = session.HandleCapture(CaptureAction.FromCandidate(ctrlC), []);

        Assert.Equal(RecordingState.Recording, blocked.State);
        Assert.True(blocked.StartOrResetTimer);
        Assert.False(blocked.ResumeRecording);
        Assert.False(string.IsNullOrWhiteSpace(blocked.FeedbackMessage));
    }

    [Fact]
    public void Clear_TransitionsToCommittingWithNullCombination()
    {
        var session = new RecordingSession();
        var itemId = Guid.NewGuid();
        var original = new KeyCombination(HotkeyModifier.Control | HotkeyModifier.Alt, '1');

        session.Begin(itemId, original);
        var clear = session.HandleCapture(CaptureAction.Cleared, []);

        Assert.Equal(RecordingState.Committing, clear.State);
        Assert.True(clear.CommitRequested);
        Assert.True(clear.IsClearOperation);
        Assert.Null(clear.CommitCombination);
    }

    [Fact]
    public void TimeoutAndDeactivatedInRecording_ReturnToIdleAndResume()
    {
        var session = new RecordingSession();
        var id = Guid.NewGuid();

        session.Begin(id, null);
        var t1 = session.HandleTimeout();
        Assert.Equal(RecordingState.Idle, t1.State);
        Assert.True(t1.ResumeRecording);

        session.Begin(id, null);
        var t2 = session.HandleWindowDeactivated();
        Assert.Equal(RecordingState.Idle, t2.State);
        Assert.True(t2.ResumeRecording);
    }

    [Fact]
    public void WinKeyUnsupported_StaysInRecordingWithoutLegacyVersionTag()
    {
        var session = new RecordingSession();
        var id = Guid.NewGuid();

        session.Begin(id, null);
        var transition = session.HandleCapture(CaptureAction.WinUnsupported, []);

        Assert.Equal(RecordingState.Recording, transition.State);
        Assert.True(transition.StartOrResetTimer);
        Assert.False(transition.ResumeRecording);
        Assert.NotNull(transition.FeedbackMessage);
        Assert.DoesNotContain("v1.0", transition.FeedbackMessage, StringComparison.OrdinalIgnoreCase);
    }
}
