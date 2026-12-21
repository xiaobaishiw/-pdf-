using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task CheckInkHistory(string folder)
    {
        var recovery = new WhiteboardRecoveryService(Path.Combine(folder, "isolated-recovery"));
        var editor = StudioReopenTests.Create(new(), recovery: recovery);
        using var tab = new DocumentTabViewModel(Guid.NewGuid(), editor);
        foreach (var whiteboard in new[] { false, true })
        {
            var path = Path.Combine(folder, whiteboard ? "ink.inkboard" : "ink.pdf");
            if (whiteboard) new WhiteboardDocumentService().Create(path);
            else StudioParagraphTests.CreateParagraphs(path);
            editor.OpenDocument(path);
            TestAssert.True(editor.HasDocument && !editor.HasUnsavedChanges);
            void Draw(double x) => editor.CurrentPageInkStrokes.Add(new Stroke(new StylusPointCollection
            {
                new StylusPoint(x,100), new StylusPoint(x + 24,152)
            }));
            Draw(90);
            TestAssert.True(editor.HasUnsavedChanges && await editor.SaveDocumentAsync());
            Draw(152);
            var history = editor.ReadHistory()!;
            TestAssert.True(history.Steps.Count == 3 && history.Steps[1].Saved &&
                history.Steps[1].Action == "添加笔迹" && history.Steps[2].Current && editor.HasUnsavedChanges,
                $"Save did not split the deferred ink group: board={whiteboard} {string.Join(", ", history.Steps.Select(s => s.Description))}");
            if (whiteboard)
            {
                editor.SaveRecoverySnapshotNow();
                TestAssert.True(recovery.LoadNewerThanSource(path) != null);
            }
            TestAssert.True(editor.GoToHistory(history,1) && !editor.HasUnsavedChanges && editor.CurrentPageInkStrokes.Count == 1);
            TestAssert.True(editor.ReadHistory()!.Steps.Single(s=>s.Current).Saved);
            if (whiteboard) TestAssert.True(recovery.LoadNewerThanSource(path) == null);
            TestAssert.True(editor.GoToHistory(editor.ReadHistory()!,0) && editor.CurrentPageInkStrokes.Count == 0 && editor.HasUnsavedChanges);
            TestAssert.True(editor.GoToHistory(editor.ReadHistory()!,2) && editor.CurrentPageInkStrokes.Count == 2);
            TestAssert.True(editor.Undo() && !editor.HasUnsavedChanges && editor.CurrentPageInkStrokes.Count == 1);
            editor.OpenDocument(path);
            TestAssert.True(editor.ReadHistory()!.Position == 0 && editor.CurrentPageInkStrokes.Count == 1);
        }
        Console.WriteLine("TIMELINE PDF and whiteboard ink split at save, local recovery and restored save point OK");
    }

    private static async Task ExerciseTimeline(EditorLayout layout, EditorViewModel vm, string folder)
    {
        await CheckInkHistory(folder);
        var path = Path.Combine(folder, "timeline.pdf");
        StudioTextTests.CreateTitleSlide(path);
        vm.OpenDocument(path);
        vm.SelectPage(2);
        vm.SelectedRibbonTab = EditorRibbonTab.Start;
        await Settle();
        var button = Find<Button>(layout).Single(b => b.IsVisible && AutomationProperties.GetName(b) == "历史记录");
        TestAssert.True(button.IsEnabled && button.DataContext == vm);
        vm.EnterPdfEditing();
        await vm.ActiveEditLoad;
        await Settle();
        TestAssert.True(vm.SelectEditBlock(vm.EditBlocks.Single(b => b.TextBox != null)));
        vm.UpdateDraft("Course outline", vm.BoxDraft!.Style);
        TestAssert.True(await vm.ApplyEditAsync(), vm.RecognitionMessage);
        await vm.ContentPreview;
        await vm.ActiveEditLoad;
        TestAssert.True(await vm.SaveDocumentAsync());
        TestAssert.True(vm.SelectEditBlock(vm.EditBlocks.Single(b => b.TextBox != null)));
        await Settle();
        var box = vm.BoxDraft!;
        var moved = vm.DraftBounds;
        moved.Offset(15, 20);
        vm.SetDraftPosition(moved);
        moved.Width += 45;
        vm.SetDraftPosition(moved);
        vm.UpdateDraft("The course", box.Style);
        vm.UpdateDraft("The course", box.Style with { Bold = true });
        TestAssert.True(vm.Undo());
        await Settle();
        TestAssert.True(vm.BoxDraft!.Text == "The course");
        var history = vm.ReadHistory()!;
        TestAssert.True(history.Position == 4 && history.Steps.Count == 6 && history.Steps[1].Saved);
        var panel = new EditHistoryPanel(history);
        var host = new Window
        {
            Left = -18000, Top = -18000, WindowStyle = WindowStyle.None, ShowActivated = false,
            ShowInTaskbar = false, Content = panel, SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        try
        {
            host.Show();
            await Settle();
            Capture(panel, "timeline-light");
            ThemeManager.Shared.SetMode(AppThemeMode.Dark);
            await Settle();
            Capture(panel, "timeline-dark");
            int? selected = null;
            panel.Chosen += index => selected = index;
            var list = Find<ListBox>(panel).Single();
            list.SelectedIndex = 1;
            var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);
            item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseUpEvent, Source = item });
            TestAssert.True(selected == 1, "Clicking a history item did not select the state");
            TestAssert.True(vm.GoToHistory(history, 1));
            await Settle();
            TestAssert.True(!vm.HasDraftChanges && !vm.HasUnsavedChanges && vm.CanRedo);
            TestAssert.True(vm.GoToHistory(vm.ReadHistory()!, 5));
            await Settle();
            TestAssert.True(vm.BoxDraft!.Text == "The course" && vm.BoxDraft.Style.Bold);
            TestAssert.True(vm.GoToHistory(vm.ReadHistory()!, 0));
            await vm.ContentPreview;
            await vm.ActiveEditLoad;
            await Settle();
            TestAssert.True(!vm.HasEditTarget && vm.HasUnsavedChanges && vm.Studio.Boxes.Count == 0);
            TestAssert.True(vm.GoToHistory(vm.ReadHistory()!, 5));
            await vm.ContentPreview;
            await vm.ActiveEditLoad;
            await Settle();
            TestAssert.True(vm.BoxDraft!.Text == "The course" && vm.BoxDraft.Style.Bold && vm.HasDraftChanges);
            vm.Undo();
            vm.UpdateDraft("Start again", box.Style);
            TestAssert.True(!vm.CanRedo && vm.ReadHistory()!.Steps.All(s => !s.Future));
            for (int i = 0; i < 75; i++) vm.UpdateDraft("Paragraph " + i, box.Style);
            var many = vm.ReadHistory()!;
            var longPanel = new EditHistoryPanel(many);
            host.Content = longPanel;
            await Settle();
            var longList = Find<ListBox>(longPanel).Single();
            Capture(longPanel, "timeline-scroll");
            TestAssert.True(longList.ItemContainerGenerator.ContainerFromIndex(many.Position) is ListBoxItem,
                $"Missing row {many.Position}, selected {longList.SelectedIndex}");
            TestAssert.True(longPanel.ActualHeight < 500, $"Height {longPanel.ActualHeight}");
            TestAssert.True(vm.GoToHistory(many, 1) && !vm.HasDraftChanges);
            Console.WriteLine("TIMELINE ribbon, light/dark, click, current, saved, redo, branch & scrolling OK");
        }
        finally
        {
            host.Close();
            ThemeManager.Shared.SetMode(AppThemeMode.Light);
        }
    }
}
