using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static (Button Button, ContextMenu Menu, MenuItem Remember) OptionsFor(EditorLayout layout)
    {
        var split = Find<RecognitionOptions>(layout).Single(c => c.IsVisible);
        var button = Find<Button>(split).Single();
        var menu = button.ContextMenu!;
        return (button, menu, menu.Items.OfType<MenuItem>().Single(i => Equals(i.Tag, "remember")));
    }

    private static async Task ClickMenuItem(MenuItem item)
    {
        // Exercise the actual checkable MenuItem toggle, not a pre-set IsChecked.
        typeof(MenuItem).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(item, null);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static async Task ExerciseReopen(EditorLayout layout, EditorViewModel vm, string path)
    {
        vm.SelectTool(EditorToolKind.Pen);
        vm.StartRecognition([1]);
        await vm.ActiveRecognition;
        var (button, menu, remember) = OptionsFor(layout);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        TestAssert.True(remember.IsCheckable && !remember.IsChecked && remember.IsEnabled, vm.OcrCacheHint);
        await ClickMenuItem(remember);
        await vm.ActiveOcrCache;
        TestAssert.True(vm.RememberOcrResults && remember.IsChecked, vm.RecognitionMessage);
        menu.IsOpen = false;
        vm.CurrentPageInkStrokes.Add(InkSample());
        vm.MarkCurrentPageInkEdited();
        await vm.SaveDocumentAsync();
        await vm.ActiveOcrCache;
        TestAssert.True(!vm.HasUnsavedChanges && vm.RememberOcrResults);
        var window = Window.GetWindow(layout)!;
        window.Content = null;
        new DocumentTabViewModel(Guid.NewGuid(), vm).Dispose();

        var next = new EditorViewModel { SelectedRibbonTab = EditorRibbonTab.Start };
        var fresh = new EditorLayout { DataContext = next };
        window.Content = fresh;
        await next.OpenDocumentDeferredAsync(path);
        await next.ActiveOcrCache;
        await next.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        TestAssert.True(next.RememberOcrResults && next.HasAdditionalText(1), next.RecognitionMessage);
        TestAssert.True(next.InputTool == EditorToolKind.Select);
        TestAssert.Equal(1, next.CurrentPageInkStrokes.Count);
        (button, menu, remember) = OptionsFor(fresh);
        foreach (var theme in new[] { AppThemeMode.Light, AppThemeMode.Dark })
        {
            ThemeManager.Shared.SetMode(theme);
            await Settle();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            TestAssert.True(menu.IsVisible && remember.IsEnabled && remember.IsChecked, next.OcrCacheHint);
            TestAssert.Equal("1 页", remember.InputGestureText);
            TestAssert.True(Find<System.Windows.Shapes.Path>(remember).Any(p => p.Name == "Check" && p.IsVisible));
            Capture(menu, $"reopened-{theme}");
            menu.IsOpen = false;
        }
        var index = (await next.ReadTextPageAsync(1))!;
        var row = index.Lines.First(l => l.Text.Contains("离线识别中文"));
        await next.SelectTextAsync(1, row.Atoms[0].Quad.Center, row.Atoms[^1].Quad.Center, index.Space.Size);
        TestAssert.Equal("离线识别中文", next.SelectedText);
        await Settle();
        Capture(fresh, "reopened-select");
        next.ToggleSelectionTool();
        TestAssert.True(next.InputTool == EditorToolKind.Pen);
        var busy = 0;
        next.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(next.IsOcrBusy) && next.IsOcrBusy) busy++;
        };
        next.StartRecognition([1]);
        await next.ActiveRecognition;
        TestAssert.Equal(0, busy);
        TestAssert.True(next.InputTool == EditorToolKind.Select);
        // No dispatcher turn between open and save. The encrypted record may
        // still be waiting to be applied when the PDF revision advances.
        next.OpenDocument(path);
        var restoring = !next.ActiveOcrCache.IsCompleted;
        next.SaveDocument();
        await next.ActiveOcrCache;
        await next.OpenDocumentDeferredAsync(path);
        await next.ActiveOcrCache;
        await Settle();
        Console.WriteLine($"OCRTEST save at open pending={restoring}, retained={next.RememberOcrResults}");
        TestAssert.True(next.RememberOcrResults && next.HasAdditionalText(1), next.RecognitionMessage);
        next.OpenDocument(path);
        next.SelectTool(EditorToolKind.Pen);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        var initial = remember.InputGestureText;
        await next.ActiveOcrCache;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        TestAssert.True(menu.IsOpen && remember.IsEnabled && remember.IsChecked);
        TestAssert.Equal("1 页", remember.InputGestureText);
        TestAssert.True(next.InputTool == EditorToolKind.Pen, "The user's new pen choice was lost while restoring");
        Console.WriteLine($"OCRTEST menu at open {initial} -> {remember.InputGestureText}, checked={remember.IsChecked}, tool={next.InputTool}");
        await ClickMenuItem(remember);
        menu.IsOpen = false;
        await next.ActiveOcrCache;
        TestAssert.True(!remember.IsChecked && !next.RememberOcrResults && next.HasAdditionalText(1));
        await next.OpenDocumentDeferredAsync(path);
        await next.ActiveOcrCache;
        TestAssert.True(!next.HasPageRecognition(1) && !next.RememberOcrResults);
        Console.WriteLine("PASS WPF real menu click, neural OCR, ink save, new tab, light/dark check, select, cache hit and opt-out");
    }
}
