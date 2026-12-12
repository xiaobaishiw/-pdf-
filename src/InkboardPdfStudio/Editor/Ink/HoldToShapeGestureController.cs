namespace InkboardPdfStudio.Editor.Ink;

public enum HoldToShapeGestureState
{
    Idle,
    CapturingRaw,
    Recognizing,
    AdjustingShape,
    Committing,
    SuppressedUntilTipUp,
}

[Flags]
public enum HoldToShapeGestureCommand
{
    None = 0,
    BeginRawCapture = 1 << 0,
    AppendRawPacket = 1 << 1,
    ScheduleDwell = 1 << 2,
    CancelDwell = 1 << 3,
    RequestRecognition = 1 << 4,
    CancelRecognition = 1 << 5,
    BeginShapeAdjustment = 1 << 6,
    UpdateShapeAdjustment = 1 << 7,
    CommitRaw = 1 << 8,
    CommitShape = 1 << 9,
    ClearPreview = 1 << 10,
}

public readonly record struct HoldToShapeGestureToken(
    long GestureId,
    long Generation,
    long SampleRevision)
{
    public bool IsValid => GestureId > 0;
}

public readonly record struct HoldToShapeGestureDecision(
    HoldToShapeGestureState PreviousState,
    HoldToShapeGestureState State,
    HoldToShapeGestureCommand Commands,
    HoldToShapeGestureToken Token,
    bool IsIgnored)
{
    public bool HasCommand(HoldToShapeGestureCommand command)
        => (Commands & command) == command;
}

public sealed class HoldToShapeGestureController
{
    private HoldToShapeGestureState _state;
    private HoldToShapeGestureState _stateAfterCommit;
    private HoldToShapeGestureToken _token;
    private long _nextGestureId;

    public HoldToShapeGestureState State => _state;

    public HoldToShapeGestureToken CurrentToken => _token;

    public HoldToShapeGestureDecision TipDown()
    {
        if (_state != HoldToShapeGestureState.Idle)
        {
            return Ignore();
        }

        var previousState = _state;
        _state = HoldToShapeGestureState.CapturingRaw;
        _token = new HoldToShapeGestureToken(NextGestureId(), Generation: 1, SampleRevision: 1);

        return Decide(
            previousState,
            HoldToShapeGestureCommand.BeginRawCapture |
            HoldToShapeGestureCommand.ScheduleDwell);
    }

    public HoldToShapeGestureDecision Packet(long gestureId)
        => PacketCore(gestureId);

    public HoldToShapeGestureDecision MeaningfulMovement(long gestureId)
    {
        if (!IsCurrentGesture(gestureId) ||
            _state is HoldToShapeGestureState.Idle or
                HoldToShapeGestureState.Committing or
                HoldToShapeGestureState.SuppressedUntilTipUp)
        {
            return Ignore();
        }

        var previousState = _state;
        AdvanceSampleRevision();

        if (_state == HoldToShapeGestureState.AdjustingShape)
        {
            return Decide(previousState, HoldToShapeGestureCommand.None);
        }

        AdvanceRecognitionGeneration();
        var commands = HoldToShapeGestureCommand.CancelDwell |
                       HoldToShapeGestureCommand.ScheduleDwell;

        if (_state == HoldToShapeGestureState.Recognizing)
        {
            _state = HoldToShapeGestureState.CapturingRaw;
            commands |= HoldToShapeGestureCommand.CancelRecognition;
        }

        return Decide(previousState, commands);
    }

    public HoldToShapeGestureDecision DwellElapsed(HoldToShapeGestureToken token)
    {
        if (_state != HoldToShapeGestureState.CapturingRaw || token != _token)
        {
            return Ignore();
        }

        var previousState = _state;
        AdvanceRecognitionGeneration();
        _state = HoldToShapeGestureState.Recognizing;

        return Decide(
            previousState,
            HoldToShapeGestureCommand.CancelDwell |
            HoldToShapeGestureCommand.RequestRecognition);
    }

    public HoldToShapeGestureDecision RecognitionAccepted(HoldToShapeGestureToken token)
    {
        if (_state != HoldToShapeGestureState.Recognizing || token != _token)
        {
            return Ignore();
        }

        var previousState = _state;
        AdvanceRecognitionGeneration();
        _state = HoldToShapeGestureState.AdjustingShape;

        return Decide(previousState, HoldToShapeGestureCommand.BeginShapeAdjustment);
    }

    public HoldToShapeGestureDecision RecognitionRejected(HoldToShapeGestureToken token)
    {
        if (_state != HoldToShapeGestureState.Recognizing || token != _token)
        {
            return Ignore();
        }

        var previousState = _state;
        AdvanceRecognitionGeneration();
        _state = HoldToShapeGestureState.CapturingRaw;

        // An unchanged sample revision is not recognized again. MeaningfulMovement is
        // the only event that schedules another dwell after a rejection.
        return Decide(previousState, HoldToShapeGestureCommand.None);
    }

    public HoldToShapeGestureDecision TipUp(long gestureId)
    {
        if (!IsCurrentGesture(gestureId))
        {
            return Ignore();
        }

        if (_state == HoldToShapeGestureState.Committing &&
            _stateAfterCommit == HoldToShapeGestureState.SuppressedUntilTipUp)
        {
            _stateAfterCommit = HoldToShapeGestureState.Idle;
            return Decide(_state, HoldToShapeGestureCommand.None);
        }

        if (_state == HoldToShapeGestureState.SuppressedUntilTipUp)
        {
            var previousState = _state;
            ResetToIdle();
            return Decide(previousState, HoldToShapeGestureCommand.None);
        }

        if (!IsActiveCaptureState(_state))
        {
            return Ignore();
        }

        return BeginCommit(suppressUntilTipUp: false);
    }

    public HoldToShapeGestureDecision Interrupt(long gestureId)
    {
        if (!IsCurrentGesture(gestureId) || !IsActiveCaptureState(_state))
        {
            return Ignore();
        }

        return BeginCommit(suppressUntilTipUp: true);
    }

    public HoldToShapeGestureDecision CommitCompleted(HoldToShapeGestureToken token)
    {
        if (_state != HoldToShapeGestureState.Committing || token != _token)
        {
            return Ignore();
        }

        var previousState = _state;
        var nextState = _stateAfterCommit;
        if (nextState == HoldToShapeGestureState.Idle)
        {
            ResetToIdle();
        }
        else
        {
            AdvanceRecognitionGeneration();
            _state = nextState;
            _stateAfterCommit = HoldToShapeGestureState.Idle;
        }

        return Decide(previousState, HoldToShapeGestureCommand.ClearPreview);
    }

    private HoldToShapeGestureDecision PacketCore(long gestureId)
    {
        if (!IsCurrentGesture(gestureId) ||
            _state is HoldToShapeGestureState.Idle or
                HoldToShapeGestureState.Committing or
                HoldToShapeGestureState.SuppressedUntilTipUp)
        {
            return Ignore();
        }

        var previousState = _state;
        var command = _state == HoldToShapeGestureState.AdjustingShape
            ? HoldToShapeGestureCommand.UpdateShapeAdjustment
            : HoldToShapeGestureCommand.AppendRawPacket;
        return Decide(previousState, command);
    }

    private HoldToShapeGestureDecision BeginCommit(bool suppressUntilTipUp)
    {
        var previousState = _state;
        var commands = _state == HoldToShapeGestureState.AdjustingShape
            ? HoldToShapeGestureCommand.CommitShape
            : HoldToShapeGestureCommand.CommitRaw;

        if (_state == HoldToShapeGestureState.Recognizing)
        {
            commands |= HoldToShapeGestureCommand.CancelRecognition;
        }
        else if (_state == HoldToShapeGestureState.CapturingRaw)
        {
            commands |= HoldToShapeGestureCommand.CancelDwell;
        }

        AdvanceRecognitionGeneration();
        _state = HoldToShapeGestureState.Committing;
        _stateAfterCommit = suppressUntilTipUp
            ? HoldToShapeGestureState.SuppressedUntilTipUp
            : HoldToShapeGestureState.Idle;

        return Decide(previousState, commands);
    }

    private HoldToShapeGestureDecision Decide(
        HoldToShapeGestureState previousState,
        HoldToShapeGestureCommand commands)
        => new(previousState, _state, commands, _token, IsIgnored: false);

    private HoldToShapeGestureDecision Ignore()
        => new(_state, _state, HoldToShapeGestureCommand.None, _token, IsIgnored: true);

    private bool IsCurrentGesture(long gestureId)
        => _token.IsValid && gestureId == _token.GestureId;

    private static bool IsActiveCaptureState(HoldToShapeGestureState state)
        => state is HoldToShapeGestureState.CapturingRaw or
            HoldToShapeGestureState.Recognizing or
            HoldToShapeGestureState.AdjustingShape;

    private void AdvanceRecognitionGeneration()
        => _token = _token with { Generation = checked(_token.Generation + 1) };

    private void AdvanceSampleRevision()
        => _token = _token with { SampleRevision = checked(_token.SampleRevision + 1) };

    private long NextGestureId()
    {
        _nextGestureId = checked(_nextGestureId + 1);
        return _nextGestureId;
    }

    private void ResetToIdle()
    {
        _state = HoldToShapeGestureState.Idle;
        _stateAfterCommit = HoldToShapeGestureState.Idle;
        _token = default;
    }
}
