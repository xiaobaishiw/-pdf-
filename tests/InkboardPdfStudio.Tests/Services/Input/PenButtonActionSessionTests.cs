using InkboardPdfStudio.Services.Input;

namespace InkboardPdfStudio.Tests.Services.Input;

public static class PenButtonActionSessionTests
{
    public static void Run()
    {
        Release_ShouldUseActionCapturedAtPressTime();
        UnexecutedPress_ShouldNotCreateAReleaseSession();
        Clear_ShouldDropStaleSessionsAfterDeviceReset();
    }

    private static void Release_ShouldUseActionCapturedAtPressTime()
    {
        var session = new PenButtonActionSession();
        var pressed = new PenButtonDispatchResult(
            PenButtonAction.Eraser,
            PenButtonDispatchStatus.Executed,
            "已执行")
        {
            ActionId = PenButtonActionIds.TemporaryEraser,
        };

        session.Begin("tablet:1", "stylus:button", pressed);

        var resolved = session.ResolveForRelease(
            "tablet:1",
            "stylus:button",
            () => PenButtonActionIds.TemporarySelect);

        TestAssert.Equal(PenButtonActionIds.TemporaryEraser, resolved);
    }

    private static void UnexecutedPress_ShouldNotCreateAReleaseSession()
    {
        var session = new PenButtonActionSession();
        session.Begin(
            "tablet:1",
            "stylus:button",
            new PenButtonDispatchResult(
                PenButtonAction.Undo,
                PenButtonDispatchStatus.BlockedNoDocument,
                "blocked")
            {
                ActionId = PenButtonActionIds.Undo,
            });

        var resolved = session.ResolveForRelease(
            "tablet:1",
            "stylus:button",
            () => PenButtonActionIds.Undo);

        TestAssert.Equal(PenButtonActionIds.Undo, resolved);
    }

    private static void Clear_ShouldDropStaleSessionsAfterDeviceReset()
    {
        var session = new PenButtonActionSession();
        session.Begin(
            "tablet:1",
            "stylus:button",
            new PenButtonDispatchResult(
                PenButtonAction.Select,
                PenButtonDispatchStatus.Executed,
                "已执行")
            {
                ActionId = PenButtonActionIds.TemporarySelect,
            });

        session.Clear();

        var resolved = session.ResolveForRelease(
            "tablet:1",
            "stylus:button",
            () => PenButtonActionIds.TemporaryLasso);

        TestAssert.Equal(PenButtonActionIds.TemporaryLasso, resolved);
    }
}
