using System.Windows.Input;
using InkboardPdfStudio.Services.Input;

namespace InkboardPdfStudio.Tests.Services.Input;

public static class PenButtonInputServiceTests
{
    public static void Run()
    {
        PenRightButton_ShouldBecomeSelectionGesture();
        PenMiddleButton_ShouldRemainSelectionGesture();
        RealMouseButtons_ShouldNotBecomePenActions();
        StylusEvents_ShouldNormalizeIdentityAndPreservePhase();
    }

    private static void PenRightButton_ShouldBecomeSelectionGesture()
    {
        TestAssert.Equal(
            PenButtonAction.SelectionGesture,
            PenButtonInputService.GetAction(MouseButton.Right, isPenInput: true));
    }

    private static void PenMiddleButton_ShouldRemainSelectionGesture()
    {
        TestAssert.Equal(
            PenButtonAction.SelectionGesture,
            PenButtonInputService.GetAction(MouseButton.Middle, isPenInput: true));
    }

    private static void RealMouseButtons_ShouldNotBecomePenActions()
    {
        TestAssert.Equal(
            PenButtonAction.None,
            PenButtonInputService.GetAction(MouseButton.Right, isPenInput: false));
        TestAssert.Equal(
            PenButtonAction.None,
            PenButtonInputService.GetAction(MouseButton.Middle, isPenInput: false));
        TestAssert.Equal(
            PenButtonAction.None,
            PenButtonInputService.GetAction(MouseButton.Left, isPenInput: true));
    }

    private static void StylusEvents_ShouldNormalizeIdentityAndPreservePhase()
    {
        var input = PenButtonInputService.CreateStylusButtonEvent(
            "  stylus-name:BarrelButton1  ",
            "Barrel Button 1",
            PenButtonPhase.Up,
            " tablet:7:demo ");

        TestAssert.Equal("stylus-name:BarrelButton1", input.ButtonId);
        TestAssert.Equal("tablet:7:demo", input.DeviceId);
        TestAssert.Equal(PenButtonPhase.Up, input.Phase);
        TestAssert.True(!input.IsPromotedMouseEvent);
    }
}
