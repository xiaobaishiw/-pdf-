using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseSave(Window window, EditorLayout layout, EditorViewModel editor,
        string path, StudioReopenTests.DelayedWriter writer)
    {
        // Use the real editor, ribbon, shell command and PDF writer without opening the user's session.
        var library = new DocumentLibraryService(path + ".library", path + ".metadata");
        var shell = new MainWindowViewModel(new HomeViewModel(libraryService: library), editor,
            sessionStore: new DocumentSessionStore(path + ".session"));
        window.DataContext = shell;
        var toast = layout.SaveToast;
        editor.OpenDocument(path);
        editor.SelectedRibbonTab = EditorRibbonTab.Start;
        window.Show();
        await editor.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        var save = Find<Button>(layout).First(b => b.IsVisible && AutomationProperties.GetName(b) == "保存");
        TestAssert.Same(shell.SaveActiveDocumentCommand, save.Command);
        TestAssert.True(!toast.IsHitTestVisible && !toast.Focusable && !toast.Card.IsVisible);
        var workspace = layout.WorkspaceHost;
        var originalSize = workspace.RenderSize;
        void CheckPosition(bool clearTop = true)
        {
            Rect Bounds(FrameworkElement element) =>
                element.TransformToAncestor(workspace).TransformBounds(new Rect(element.RenderSize));
            var bounds = Bounds(toast.Card);
            TestAssert.True(toast.Card.IsVisible && new Rect(workspace.RenderSize).Contains(bounds));
            TestAssert.True(Math.Abs(bounds.Left + bounds.Width / 2 - workspace.ActualWidth / 2) <= 1,
                $"Off-center toast {bounds} inside {workspace.RenderSize}");
            if (clearTop) TestAssert.True(bounds.Top is >= 12 and <= 16, $"Unexpected workspace offset {bounds.Top}.");
            foreach (var overlay in new FrameworkElement[] {layout.RecognitionNotice, layout.FindBar,
                         layout.WhiteboardWorkspace.BoardHeader, layout.WorkspaceToolbar})
                if (overlay.IsVisible)
                    TestAssert.True(!bounds.IntersectsWith(Bounds(overlay)), $"Save toast overlaps {overlay.Name}.");
        }

        void MarkEdited()
        {
            editor.CurrentPageInkStrokes.Add(InkSample());
            editor.MarkCurrentPageInkEdited();
            TestAssert.True(editor.HasUnsavedChanges);
        }

        static async Task Until(Func<bool> ready)
        {
            var watch = Stopwatch.StartNew();
            while (!ready() && watch.Elapsed < TimeSpan.FromSeconds(12)) await Task.Delay(16);
            TestAssert.True(ready(), "Timed out waiting for the save/animation.");
        }

        try
        {
            MarkEdited();
            ((IInvokeProvider)new ButtonAutomationPeer(save)).Invoke();
            await Until(() => writer.Started.IsSet);
            TestAssert.True(!save.IsEnabled && !shell.SaveActiveDocumentCommand.CanExecute(null));
            await Settle();
            TestAssert.Equal(SaveFeedbackState.Saving, toast.Status);
            TestAssert.Equal("正在保存…", AutomationProperties.GetName(toast));
            TestAssert.True(toast.Card.IsVisible && toast.Card.Opacity > .98 && toast.Busy.Opacity > .98);
            TestAssert.Equal(originalSize, workspace.RenderSize);
            TestAssert.True(editor.IsThumbnailSidebarVisible);
            CheckPosition();
            var angle = toast.Spin.Angle;
            await Task.Delay(180);
            Console.WriteLine($"PASS save in progress, windowMotion={SystemParameters.ClientAreaAnimation}, spin={angle:F1}->{toast.Spin.Angle:F1}");
            TestAssert.True(Math.Abs(toast.Spin.Angle - angle) > 1, "The progress arc must rotate while writing.");
            Capture(layout, "saving");
            ThemeManager.Shared.SetMode(AppThemeMode.Dark);
            window.Width = 960;
            await Settle();
            Capture(layout, "saving-dark");
            CheckPosition();
            layout.FindBar.Open(layout.Workspace);
            await Settle();
            CheckPosition(false);
            Capture(layout, "saving-find");
            layout.FindBar.Close();
            editor.Notice("正在识别第 1 页", 0);
            await Settle();
            CheckPosition(false);
            Capture(layout, "saving-ocr");
            editor.Notice("", 0);

            editor.ToggleThumbnailSidebar();
            editor.ZoomIn();
            await Settle();
            CheckPosition();
            TestAssert.True(!editor.IsThumbnailSidebarVisible);
            Capture(layout, "saving-no-sidebar");
            editor.ToggleFullscreen();
            await Settle();
            TestAssert.True(layout.IsChromeCollapsed);
            CheckPosition();
            Capture(layout, "saving-focus");
            editor.ToggleFullscreen();
            editor.ToggleThumbnailSidebar();
            editor.ZoomToPageZoom(1);
            var dock = editor.ToolbarDockState;
            editor.ToolbarDockState = new ToolbarDockState(ToolbarDockEdge.Top, 150);
            await Settle();
            CheckPosition(false);
            Capture(layout, "saving-toolbar");
            editor.ToolbarDockState = dock;
            await Settle();
            CheckPosition();
            Console.WriteLine("PASS workspace centering, sidebar, zoom, focus, OCR, find and docked tools");
            await Until(() => toast.TimePanel.IsVisible && toast.TimePanel.Opacity > .98);
            var elapsed = toast.Duration.Text;
            TestAssert.True(editor.IsSaving && editor.SaveProgress.Duration.TotalSeconds >= 1.5 &&
                editor.SaveProgress.Step == DocumentSaveStep.Document &&
                toast.Card.ActualWidth == 212 && elapsed.Length == 5 && elapsed != "00:00");
            CheckPosition();
            var workspaceBeforeTick = workspace.RenderSize;
            Capture(layout, "saving-long");
            await Until(() => toast.Duration.Text != elapsed);
            TestAssert.Equal(workspaceBeforeTick, workspace.RenderSize);
            await Task.Delay(131);
            TestAssert.True(toast.Spin.HasAnimatedProperties);
            // Hold the real writer at its barrier and exercise each status on
            // its own save. Only the long elapsed value is simulated directly.
            var live = writer.Progress ?? throw new Exception("Writer did not receive the active save.");
            live.Step = DocumentSaveStep.Versions;
            await Until(() => AutomationProperties.GetName(toast) == "记录本机版本…");
            CheckPosition();
            Capture(layout, "saving-version-step");
            live.Step = DocumentSaveStep.ApplyingText;
            await Until(() => AutomationProperties.GetName(toast) == "应用文字修改…");
            toast.UpdateDetails(DocumentSaveStep.ApplyingText, TimeSpan.FromSeconds(3602));
            TestAssert.Equal("1:00:02", toast.Duration.Text);
            TestAssert.True(toast.TimePanel.IsVisible && toast.Busy.DesiredSize.Width < toast.Card.ActualWidth);
            live.Step = DocumentSaveStep.Verifying;
            await Until(() => AutomationProperties.GetName(toast) == "校验 PDF…");
            CheckPosition();
            Capture(layout, "saving-verify");
            TestAssert.True(toast.Spin.HasAnimatedProperties);
            live.Step = DocumentSaveStep.Document;
            await Until(() => toast.BusyLabel.Text == "正在保存…");
            Console.WriteLine("PASS SAVE DETAILS clock, 3 simulated writer phases, hour format and uninterrupted spinner");

            var doubleText = false;
            void CheckFrame(object? sender, EventArgs e) =>
                doubleText |= toast.Card.Opacity > .5 && toast.Busy.Opacity > .15 && toast.Result.Opacity > .15;
            CompositionTarget.Rendering += CheckFrame;
            try
            {
                writer.Continue.Set();
                await Until(() => !shell.SaveActiveDocumentCommand.IsExecuting);
                TestAssert.True(!editor.HasUnsavedChanges && !toast.Spin.HasAnimatedProperties);
                TestAssert.Equal(SaveFeedbackState.Saved, toast.Status);
                await Settle();
            }
            finally { CompositionTarget.Rendering -= CheckFrame; }
            TestAssert.True(!doubleText, "The two save labels must not be legible on top of each other.");
            TestAssert.Equal("已保存", AutomationProperties.GetName(toast));
            TestAssert.True(toast.Result.Opacity > .98 && toast.Busy.Opacity < .02);
            CheckPosition();
            TestAssert.True(toast.Card.ActualWidth == 138 && !editor.IsSaving &&
                editor.SaveProgress.Duration == TimeSpan.Zero);
            Capture(layout, "saved-dark");
            ThemeManager.Shared.SetMode(AppThemeMode.Light);
            window.Width = 1200;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Capture(layout, "saved");
            Console.WriteLine("PASS real PDF write and success");

            // Save again before automatic dismissal. The old timeout must not hide this spinner.
            writer.Continue.Reset();
            writer.Started.Reset();
            shell.SaveActiveDocumentCommand.Execute(null);
            await Until(() => writer.Started.IsSet);
            TestAssert.True(writer.Progress != null && !ReferenceEquals(live, writer.Progress));
            live.Step = DocumentSaveStep.Verifying;
            TestAssert.True(editor.SaveProgress.Step == DocumentSaveStep.Document);
            shell.SaveActiveDocumentCommand.Execute(null);
            shell.GoHome();
            TestAssert.Equal(SaveFeedbackState.None, shell.SaveFeedback);
            shell.OpenEditor();
            await Until(() => toast.TimePanel.IsVisible && toast.TimePanel.Opacity > .99);
            TestAssert.True(toast.Card.IsVisible && toast.Status == SaveFeedbackState.Saving &&
                toast.BusyLabel.Text == "正在保存…" && editor.SaveProgress.Duration.TotalSeconds >= 1.5);
            CheckPosition();
            Capture(layout, "saving-long-light");
            MarkEdited();
            writer.Continue.Set();
            await Until(() => !shell.SaveActiveDocumentCommand.IsExecuting);
            await Settle();
            TestAssert.True(editor.HasUnsavedChanges && toast.Status == SaveFeedbackState.NewChanges);
            Capture(layout, "saved-new-changes");
            Console.WriteLine("PASS repeated save, page switch and in-flight edits");

            writer.Fail = true;
            try
            {
                // Invoke the underlying operation directly to avoid opening a modal error dialog.
                writer.Continue.Reset();
                writer.Started.Reset();
                var failure = shell.SaveActiveDocumentAsync();
                await Until(() => writer.Started.IsSet && toast.TimePanel.IsVisible);
                writer.Continue.Set();
                await failure;
                throw new Exception("Save error swallowed");
            }
            catch (InvalidOperationException e) when (e.Message == "Simulated save error") { }
            TestAssert.True(!toast.Card.IsVisible && !toast.Spin.HasAnimatedProperties && editor.HasUnsavedChanges);
            TestAssert.True(!toast.TimePanel.IsVisible && toast.Duration.Text == string.Empty);
            TestAssert.Equal(SaveFeedbackState.None, shell.SaveFeedback);
            Console.WriteLine("PASS failure clears feedback and keeps changes");

            writer.Fail = false;
            UiMotion.SetIsEnabled(toast, false);
            writer.Continue.Reset();
            writer.Started.Reset();
            var reduced = shell.SaveActiveDocumentAsync();
            await Until(() => writer.Started.IsSet && toast.TimePanel.IsVisible);
            TestAssert.True(!toast.Spin.HasAnimatedProperties && !toast.Card.HasAnimatedProperties &&
                !toast.TimePanel.HasAnimatedProperties && toast.Card.Width == 212 && toast.Duration.Text.Length == 5);
            writer.Continue.Set();
            await reduced;
            TestAssert.True(toast.Card.IsVisible && !toast.Spin.HasAnimatedProperties && !toast.Card.HasAnimatedProperties);
            TestAssert.Equal(SaveFeedbackState.Saved, toast.Status);
            await Until(() => !toast.Card.IsVisible);
            UiMotion.SetIsEnabled(toast, true);
            await shell.SaveActiveDocumentAsync();
            await Until(() => !toast.Card.IsVisible);
            TestAssert.True(!toast.Spin.HasAnimatedProperties && !editor.HasUnsavedChanges);
            Console.WriteLine("PASS retry, fast save, reduced motion and auto-dismiss");

            var savedInk = new PdfHandwritingPersistenceService().LoadEditableState(path);
            TestAssert.Equal(2, savedInk.Pages[0].Strokes.Count);
            var boardPath = Path.ChangeExtension(path, ".inkboard");
            var boards = new WhiteboardDocumentService();
            boards.Create(boardPath);
            // Finish the PDF save while another tab is in front. No stale check there or on return.
            var pdfTab = shell.ActiveTab;
            writer.Continue.Reset();
            writer.Started.Reset();
            shell.SaveActiveDocumentCommand.Execute(null);
            await Until(() => writer.Started.IsSet && toast.TimePanel.IsVisible);
            await shell.OpenDocumentAsync(boardPath);
            var boardTab = shell.ActiveTab!;
            TestAssert.True(boardTab.Editor.IsWhiteboardDocument && toast.Status == SaveFeedbackState.None);
            TestAssert.True(!toast.TimePanel.IsVisible && toast.Duration.Text == string.Empty);
            writer.Continue.Set();
            await Until(() => !shell.SaveActiveDocumentCommand.IsExecuting);
            TestAssert.True(!toast.Card.IsVisible);
            shell.ActivateTab(pdfTab);
            TestAssert.Equal(SaveFeedbackState.None, shell.SaveFeedback);
            shell.ActivateTab(boardTab);
            layout.DataContext = boardTab.Editor;
            boardTab.Editor.CurrentPageInkStrokes.Add(InkSample());
            boardTab.Editor.MarkCurrentPageInkEdited();
            shell.SaveActiveDocumentCommand.Execute(null);
            await Until(() => !shell.SaveActiveDocumentCommand.IsExecuting);
            await Settle();
            TestAssert.Equal(SaveFeedbackState.Saved, toast.Status);
            TestAssert.True(toast.Card.IsVisible && !boardTab.HasUnsavedChanges);
            TestAssert.Equal(1, boards.Load(boardPath).Content.Pages[0].Strokes.Count);
            CheckPosition(false);
            Capture(layout, "saved-whiteboard");
            Console.WriteLine("PASS tab switch, PDF and whiteboard verification");
            Console.WriteLine("PASS SAVE LONG secondary saves, delayed failure, reduced motion, stale phase isolation, whiteboard handoff");
        }
        finally
        {
            writer.Continue.Set();
            await Until(() => !shell.SaveActiveDocumentCommand.IsExecuting);
            foreach (var tab in shell.DocumentTabs) tab.Dispose();
        }
    }
}
