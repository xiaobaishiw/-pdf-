using InkboardPdfStudio.Services.Input;

namespace InkboardPdfStudio.Tests.Services.Input;

public static class PenGestureRecognizerTests
{
    public static void Run()
    {
        DoubleTap_ShouldBeRecognizedWithinWindowAndMovement();
        DoubleTap_ShouldNotCombineDifferentButtonsOrDevices();
        DoubleTap_ShouldExpireAfterWindow();
        DoubleTap_ShouldIgnoreOrphanRelease();
        SqueezeNamedButton_ShouldBeRecognizedOnPress();
        Cancel_ShouldClearPendingState();
    }

    private static void DoubleTap_ShouldBeRecognizedWithinWindowAndMovement()
    {
        var recognizer = new PenGestureRecognizer(TimeSpan.FromMilliseconds(400), maximumMovement: 20);
        var device = "tablet:1:voidlink";

        AssertNone(recognizer.Observe(Event(device, "stylus:aaa", PenButtonPhase.Down, 0), 100, 100));
        AssertNone(recognizer.Observe(Event(device, "stylus:aaa", PenButtonPhase.Up, 80), 100, 100));
        AssertNone(recognizer.Observe(Event(device, "stylus:aaa", PenButtonPhase.Down, 160), 102, 101));
        var result = recognizer.Observe(Event(device, "stylus:aaa", PenButtonPhase.Up, 220), 104, 102);

        TestAssert.Equal(PenGestureKind.DoubleTap, result.Kind);
    }

    private static void DoubleTap_ShouldNotCombineDifferentButtonsOrDevices()
    {
        var recognizer = new PenGestureRecognizer(TimeSpan.FromMilliseconds(400));

        recognizer.Observe(Event("tablet:1:voidlink", "stylus:aaa", PenButtonPhase.Down, 0), 10, 10);
        recognizer.Observe(Event("tablet:1:voidlink", "stylus:aaa", PenButtonPhase.Up, 50), 10, 10);
        recognizer.Observe(Event("tablet:1:voidlink", "stylus:bbb", PenButtonPhase.Down, 100), 10, 10);
        var otherButton = recognizer.Observe(Event("tablet:1:voidlink", "stylus:bbb", PenButtonPhase.Up, 150), 10, 10);
        TestAssert.Equal(PenGestureKind.None, otherButton.Kind);

        recognizer.Observe(Event("tablet:1:voidlink", "stylus:aaa", PenButtonPhase.Up, 200), 10, 10);
        var otherDevice = recognizer.Observe(Event("tablet:2:voidlink", "stylus:aaa", PenButtonPhase.Up, 250), 10, 10);
        TestAssert.Equal(PenGestureKind.None, otherDevice.Kind);
    }

    private static void DoubleTap_ShouldExpireAfterWindow()
    {
        var recognizer = new PenGestureRecognizer(TimeSpan.FromMilliseconds(200));

        recognizer.Observe(Event("tablet:1", "stylus:aaa", PenButtonPhase.Down, 0), 10, 10);
        recognizer.Observe(Event("tablet:1", "stylus:aaa", PenButtonPhase.Up, 50), 10, 10);
        var result = recognizer.Observe(Event("tablet:1", "stylus:aaa", PenButtonPhase.Up, 400), 10, 10);

        TestAssert.Equal(PenGestureKind.None, result.Kind);
    }

    private static void DoubleTap_ShouldIgnoreOrphanRelease()
    {
        var recognizer = new PenGestureRecognizer(TimeSpan.FromMilliseconds(400));

        var result = recognizer.Observe(Event("tablet:1", "stylus:aaa", PenButtonPhase.Up, 0), 10, 10);

        TestAssert.Equal(PenGestureKind.None, result.Kind);
    }

    private static void SqueezeNamedButton_ShouldBeRecognizedOnPress()
    {
        var recognizer = new PenGestureRecognizer();

        var press = recognizer.Observe(Event("tablet:1:voidlink", "stylus:squeeze-gesture", PenButtonPhase.Down, 0));
        var release = recognizer.Observe(Event("tablet:1:voidlink", "stylus:squeeze-gesture", PenButtonPhase.Up, 90));

        TestAssert.Equal(PenGestureKind.Squeeze, press.Kind);
        TestAssert.Equal(PenGestureKind.None, release.Kind);
    }

    private static void Cancel_ShouldClearPendingState()
    {
        var recognizer = new PenGestureRecognizer(TimeSpan.FromMilliseconds(400));

        recognizer.Observe(Event("tablet:1", "stylus:aaa", PenButtonPhase.Down, 0), 10, 10);
        recognizer.Observe(Event("tablet:1", "stylus:aaa", PenButtonPhase.Up, 40), 10, 10);
        recognizer.Cancel();
        recognizer.Observe(Event("tablet:1", "stylus:aaa", PenButtonPhase.Down, 60), 10, 10);

        var result = recognizer.Observe(Event("tablet:1", "stylus:aaa", PenButtonPhase.Up, 90), 10, 10);
        TestAssert.Equal(PenGestureKind.None, result.Kind);
    }

    private static void AssertNone(PenGestureResult result)
        => TestAssert.Equal(PenGestureKind.None, result.Kind);

    private static PenButtonInputEvent Event(string deviceId, string buttonId, PenButtonPhase phase, int milliseconds)
        => new(
            deviceId,
            buttonId,
            phase,
            DateTimeOffset.UnixEpoch.AddMilliseconds(milliseconds),
            System.Windows.Input.ModifierKeys.None,
            buttonId.Contains("squeeze", StringComparison.OrdinalIgnoreCase) ? "squeeze gesture" : null);
}
