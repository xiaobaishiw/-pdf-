using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Tests.Editor.Ink;

public static class HoldToShapeGestureControllerTests
{
    public static void Run()
    {
        TipDown_ShouldStartRawCaptureAndScheduleDwell();
        RecognitionAccepted_ShouldLockShapeUntilTipUp();
        MeaningfulMovementWhileRecognizing_ShouldInvalidateLateResult();
        LateRecognitionFromPreviousGesture_ShouldBeIgnored();
        RecognitionRejected_ShouldRequireMovementBeforeRetry();
        DuplicateTipUp_ShouldCommitOnlyOnce();
        InterruptBeforeShape_ShouldCommitRawAndSuppressUntilTipUp();
        TipUpDuringInterruptedCommit_ShouldFinishInIdle();
        InterruptWhileRecognizing_ShouldCancelRecognitionAndCommitRaw();
        InterruptAfterShape_ShouldCommitLastValidShape();
        StaleDwellToken_ShouldBeIgnored();
    }

    private static void TipDown_ShouldStartRawCaptureAndScheduleDwell()
    {
        var controller = new HoldToShapeGestureController();

        var decision = controller.TipDown();

        TestAssert.Equal(HoldToShapeGestureState.CapturingRaw, controller.State);
        TestAssert.True(decision.Token.IsValid);
        TestAssert.True(decision.HasCommand(HoldToShapeGestureCommand.BeginRawCapture));
        TestAssert.True(decision.HasCommand(HoldToShapeGestureCommand.ScheduleDwell));
    }

    private static void RecognitionAccepted_ShouldLockShapeUntilTipUp()
    {
        var controller = new HoldToShapeGestureController();
        var down = controller.TipDown();
        var recognition = controller.DwellElapsed(down.Token);
        var accepted = controller.RecognitionAccepted(recognition.Token);

        var packet = controller.Packet(down.Token.GestureId);
        var moved = controller.MeaningfulMovement(down.Token.GestureId);
        var staleDwell = controller.DwellElapsed(moved.Token);

        TestAssert.Equal(HoldToShapeGestureState.AdjustingShape, controller.State);
        TestAssert.True(accepted.HasCommand(HoldToShapeGestureCommand.BeginShapeAdjustment));
        TestAssert.True(packet.HasCommand(HoldToShapeGestureCommand.UpdateShapeAdjustment));
        TestAssert.True(!moved.HasCommand(HoldToShapeGestureCommand.ScheduleDwell));
        TestAssert.True(staleDwell.IsIgnored);

        var up = controller.TipUp(down.Token.GestureId);

        TestAssert.Equal(HoldToShapeGestureState.Committing, controller.State);
        TestAssert.True(up.HasCommand(HoldToShapeGestureCommand.CommitShape));
        TestAssert.True(!up.HasCommand(HoldToShapeGestureCommand.CommitRaw));
    }

    private static void MeaningfulMovementWhileRecognizing_ShouldInvalidateLateResult()
    {
        var controller = new HoldToShapeGestureController();
        var down = controller.TipDown();
        var recognition = controller.DwellElapsed(down.Token);
        var packet = controller.Packet(down.Token.GestureId);

        var moved = controller.MeaningfulMovement(down.Token.GestureId);
        var lateAcceptance = controller.RecognitionAccepted(recognition.Token);

        TestAssert.Equal(HoldToShapeGestureState.CapturingRaw, controller.State);
        TestAssert.True(packet.HasCommand(HoldToShapeGestureCommand.AppendRawPacket));
        TestAssert.True(moved.HasCommand(HoldToShapeGestureCommand.CancelRecognition));
        TestAssert.True(moved.HasCommand(HoldToShapeGestureCommand.ScheduleDwell));
        TestAssert.Equal(recognition.Token.SampleRevision + 1, moved.Token.SampleRevision);
        TestAssert.True(lateAcceptance.IsIgnored);
    }

    private static void LateRecognitionFromPreviousGesture_ShouldBeIgnored()
    {
        var controller = new HoldToShapeGestureController();
        var firstDown = controller.TipDown();
        var firstRecognition = controller.DwellElapsed(firstDown.Token);
        var firstUp = controller.TipUp(firstDown.Token.GestureId);
        controller.CommitCompleted(firstUp.Token);

        var secondDown = controller.TipDown();
        var lateAcceptance = controller.RecognitionAccepted(firstRecognition.Token);

        TestAssert.Equal(HoldToShapeGestureState.CapturingRaw, controller.State);
        TestAssert.True(secondDown.Token.GestureId != firstDown.Token.GestureId);
        TestAssert.True(lateAcceptance.IsIgnored);
    }

    private static void RecognitionRejected_ShouldRequireMovementBeforeRetry()
    {
        var controller = new HoldToShapeGestureController();
        var down = controller.TipDown();
        var recognition = controller.DwellElapsed(down.Token);

        var rejected = controller.RecognitionRejected(recognition.Token);
        var packet = controller.Packet(down.Token.GestureId);

        TestAssert.Equal(HoldToShapeGestureState.CapturingRaw, controller.State);
        TestAssert.True(!rejected.HasCommand(HoldToShapeGestureCommand.ScheduleDwell));
        TestAssert.True(!packet.HasCommand(HoldToShapeGestureCommand.ScheduleDwell));

        var moved = controller.MeaningfulMovement(down.Token.GestureId);

        TestAssert.True(moved.HasCommand(HoldToShapeGestureCommand.ScheduleDwell));
    }

    private static void DuplicateTipUp_ShouldCommitOnlyOnce()
    {
        var controller = new HoldToShapeGestureController();
        var down = controller.TipDown();

        var firstUp = controller.TipUp(down.Token.GestureId);
        var duplicateWhileCommitting = controller.TipUp(down.Token.GestureId);
        var completed = controller.CommitCompleted(firstUp.Token);
        var duplicateAfterCompletion = controller.TipUp(down.Token.GestureId);

        TestAssert.True(firstUp.HasCommand(HoldToShapeGestureCommand.CommitRaw));
        TestAssert.True(duplicateWhileCommitting.IsIgnored);
        TestAssert.True(completed.HasCommand(HoldToShapeGestureCommand.ClearPreview));
        TestAssert.Equal(HoldToShapeGestureState.Idle, controller.State);
        TestAssert.True(duplicateAfterCompletion.IsIgnored);
    }

    private static void InterruptBeforeShape_ShouldCommitRawAndSuppressUntilTipUp()
    {
        var controller = new HoldToShapeGestureController();
        var down = controller.TipDown();

        var interrupted = controller.Interrupt(down.Token.GestureId);
        var completed = controller.CommitCompleted(interrupted.Token);
        var ignoredPacket = controller.Packet(down.Token.GestureId);
        var ignoredDown = controller.TipDown();

        TestAssert.True(interrupted.HasCommand(HoldToShapeGestureCommand.CommitRaw));
        TestAssert.Equal(HoldToShapeGestureState.SuppressedUntilTipUp, controller.State);
        TestAssert.True(completed.HasCommand(HoldToShapeGestureCommand.ClearPreview));
        TestAssert.True(ignoredPacket.IsIgnored);
        TestAssert.True(ignoredDown.IsIgnored);

        controller.TipUp(down.Token.GestureId);

        TestAssert.Equal(HoldToShapeGestureState.Idle, controller.State);
    }

    private static void TipUpDuringInterruptedCommit_ShouldFinishInIdle()
    {
        var controller = new HoldToShapeGestureController();
        var down = controller.TipDown();
        var interrupted = controller.Interrupt(down.Token.GestureId);

        var up = controller.TipUp(down.Token.GestureId);
        controller.CommitCompleted(interrupted.Token);

        TestAssert.True(!up.IsIgnored);
        TestAssert.Equal(HoldToShapeGestureState.Idle, controller.State);
    }

    private static void InterruptWhileRecognizing_ShouldCancelRecognitionAndCommitRaw()
    {
        var controller = new HoldToShapeGestureController();
        var down = controller.TipDown();
        controller.DwellElapsed(down.Token);

        var interrupted = controller.Interrupt(down.Token.GestureId);
        var lateAcceptance = controller.RecognitionAccepted(down.Token);

        TestAssert.True(interrupted.HasCommand(HoldToShapeGestureCommand.CancelRecognition));
        TestAssert.True(interrupted.HasCommand(HoldToShapeGestureCommand.CommitRaw));
        TestAssert.True(lateAcceptance.IsIgnored);
        TestAssert.Equal(HoldToShapeGestureState.Committing, controller.State);
    }

    private static void InterruptAfterShape_ShouldCommitLastValidShape()
    {
        var controller = new HoldToShapeGestureController();
        var down = controller.TipDown();
        var recognition = controller.DwellElapsed(down.Token);
        controller.RecognitionAccepted(recognition.Token);
        controller.Packet(down.Token.GestureId);

        var interrupted = controller.Interrupt(down.Token.GestureId);

        TestAssert.Equal(HoldToShapeGestureState.Committing, controller.State);
        TestAssert.True(interrupted.HasCommand(HoldToShapeGestureCommand.CommitShape));
        TestAssert.True(!interrupted.HasCommand(HoldToShapeGestureCommand.CommitRaw));
    }

    private static void StaleDwellToken_ShouldBeIgnored()
    {
        var controller = new HoldToShapeGestureController();
        var down = controller.TipDown();
        var moved = controller.MeaningfulMovement(down.Token.GestureId);

        var staleDwell = controller.DwellElapsed(down.Token);
        var currentDwell = controller.DwellElapsed(moved.Token);

        TestAssert.True(staleDwell.IsIgnored);
        TestAssert.True(currentDwell.HasCommand(HoldToShapeGestureCommand.RequestRecognition));
        TestAssert.Equal(HoldToShapeGestureState.Recognizing, controller.State);
    }
}
