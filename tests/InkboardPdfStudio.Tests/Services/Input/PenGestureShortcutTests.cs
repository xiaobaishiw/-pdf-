using System.Windows.Input;
using InkboardPdfStudio.Services.Input;

namespace InkboardPdfStudio.Tests.Services.Input;

public static class PenGestureShortcutTests
{
    public static void Run()
    {
        Defaults_ShouldMatchF13AndF14();
        TryParse_ShouldRoundTripCombinations();
        TryCreate_ShouldRejectModifierOnlyKeys();
    }

    private static void Defaults_ShouldMatchF13AndF14()
    {
        TestAssert.True(PenGestureShortcut.DoubleTapDefault.Matches(Key.F13, ModifierKeys.None));
        TestAssert.True(PenGestureShortcut.SqueezeDefault.Matches(Key.F14, ModifierKeys.None));
        TestAssert.True(!PenGestureShortcut.DoubleTapDefault.Matches(Key.F13, ModifierKeys.Control));
    }

    private static void TryParse_ShouldRoundTripCombinations()
    {
        var shortcut = new PenGestureShortcut(Key.E, ModifierKeys.Control | ModifierKeys.Alt);
        TestAssert.True(PenGestureShortcut.TryParse(shortcut.ToString(), out var parsed));
        TestAssert.True(parsed.Matches(Key.E, ModifierKeys.Control | ModifierKeys.Alt));
        TestAssert.Equal("Ctrl+Alt+E", parsed.ToString());
    }

    private static void TryCreate_ShouldRejectModifierOnlyKeys()
    {
        TestAssert.True(!PenGestureShortcut.TryCreate(Key.LeftAlt, ModifierKeys.Alt, out _));
        TestAssert.True(!PenGestureShortcut.TryCreate(Key.None, ModifierKeys.None, out _));
    }
}
