using WinHotKey.Core.Config;
using WinHotKey.Core.Localization;

namespace WinHotKey.Core;

public enum RecordingState
{
    Idle,
    Recording,
    PendingConfirm,
    Committing,
}

public sealed record RecordingTransition(
    RecordingState State,
    bool SuspendRecording = false,
    bool ResumeRecording = false,
    bool StartOrResetTimer = false,
    bool StopTimer = false,
    bool PromptWarning = false,
    string? FeedbackMessage = null,
    bool CommitRequested = false,
    Guid? TargetItemId = null,
    KeyCombination? CommitCombination = null,
    bool IsClearOperation = false);

public sealed class RecordingSession
{
    public RecordingState State { get; private set; } = RecordingState.Idle;
    public Guid? EditingItemId { get; private set; }
    public KeyCombination? OriginalCombination { get; private set; }
    public KeyCombination? PendingCombination { get; private set; }
    public string? PendingWarningMessage { get; private set; }

    public RecordingTransition Begin(Guid itemId, KeyCombination? originalCombination)
    {
        EditingItemId = itemId;
        OriginalCombination = originalCombination;
        PendingCombination = null;
        PendingWarningMessage = null;
        State = RecordingState.Recording;

        return new RecordingTransition(
            State: State,
            SuspendRecording: true,
            StartOrResetTimer: true,
            TargetItemId: itemId);
    }

    public RecordingTransition HandleCapture(
        CaptureAction action,
        IEnumerable<HotkeyItemModel> items)
    {
        if (State != RecordingState.Recording || EditingItemId is null)
            return new RecordingTransition(State);

        var itemId = EditingItemId.Value;

        switch (action.Kind)
        {
            case CaptureActionKind.Ignore:
                return new RecordingTransition(State, StartOrResetTimer: true, TargetItemId: itemId);

            case CaptureActionKind.WinKeyUnsupported:
                return new RecordingTransition(
                    State: RecordingState.Recording,
                    StartOrResetTimer: true,
                    FeedbackMessage: Strings.Get("Recording.WinUnsupported"),
                    TargetItemId: itemId);

            case CaptureActionKind.Cancel:
                return TransitionToIdle(Strings.Get("Recording.Cancelled"));

            case CaptureActionKind.Clear:
                State = RecordingState.Committing;
                return new RecordingTransition(
                    State: State,
                    StopTimer: true,
                    CommitRequested: true,
                    TargetItemId: itemId,
                    CommitCombination: null,
                    IsClearOperation: true);

            case CaptureActionKind.Candidate when action.Combination is not null:
                var validation = HotkeyValidator.Validate(action.Combination, items, itemId);
                return validation.Outcome switch
                {
                    ValidationOutcome.Unchanged => TransitionToIdle(null),

                    ValidationOutcome.Blocked or ValidationOutcome.Duplicate => new RecordingTransition(
                        State: RecordingState.Recording,
                        StartOrResetTimer: true,
                        FeedbackMessage: validation.Reason,
                        TargetItemId: itemId),

                    ValidationOutcome.Warning => TransitionToPendingConfirm(
                        action.Combination,
                        validation.Reason ?? Strings.Get("Recording.WarnDefault")),

                    ValidationOutcome.Ok => TransitionToCommitting(action.Combination),

                    _ => new RecordingTransition(State),
                };

            default:
                return new RecordingTransition(State);
        }
    }

    public RecordingTransition HandleConfirmDecision(bool accepted)
    {
        if (State != RecordingState.PendingConfirm || EditingItemId is null)
            return new RecordingTransition(State);

        if (!accepted || PendingCombination is null)
            return TransitionToIdle(Strings.Get("Recording.ConfirmCancelled"));

        var combo = PendingCombination;
        return TransitionToCommitting(combo);
    }

    public RecordingTransition HandleWindowDeactivated()
    {
        // PendingConfirm 중 경고 모달로 인한 메인 창 비활성화는 무시
        if (State != RecordingState.Recording)
            return new RecordingTransition(State);

        return TransitionToIdle(null);
    }

    public RecordingTransition HandleTimeout()
    {
        if (State != RecordingState.Recording)
            return new RecordingTransition(State);

        return TransitionToIdle(Strings.Get("Recording.Timeout"));
    }

    public RecordingTransition CompleteCommit(string? feedbackMessage = null)
    {
        if (State != RecordingState.Committing)
            return new RecordingTransition(State);

        return TransitionToIdle(feedbackMessage);
    }

    private RecordingTransition TransitionToPendingConfirm(KeyCombination combo, string warning)
    {
        PendingCombination = combo;
        PendingWarningMessage = warning;
        State = RecordingState.PendingConfirm;

        return new RecordingTransition(
            State: State,
            StopTimer: true,
            PromptWarning: true,
            FeedbackMessage: warning,
            TargetItemId: EditingItemId);
    }

    private RecordingTransition TransitionToCommitting(KeyCombination combo)
    {
        PendingCombination = combo;
        State = RecordingState.Committing;

        return new RecordingTransition(
            State: State,
            StopTimer: true,
            CommitRequested: true,
            TargetItemId: EditingItemId,
            CommitCombination: combo,
            IsClearOperation: false);
    }

    private RecordingTransition TransitionToIdle(string? message)
    {
        var itemId = EditingItemId;
        State = RecordingState.Idle;
        EditingItemId = null;
        OriginalCombination = null;
        PendingCombination = null;
        PendingWarningMessage = null;

        return new RecordingTransition(
            State: State,
            ResumeRecording: true,
            StopTimer: true,
            FeedbackMessage: message,
            TargetItemId: itemId);
    }
}
