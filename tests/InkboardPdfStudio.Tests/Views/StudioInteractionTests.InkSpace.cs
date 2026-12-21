using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;
using iText.Kernel.Pdf;
using PageSize = iText.Kernel.Geom.PageSize;
using Rectangle = iText.Kernel.Geom.Rectangle;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseWritingCrops(string path)
    {
        using (var book = new PdfDocument(new PdfWriter(path)))
        {
            for (var i = 0; i < 4; i++)
            {
                var page = book.AddNewPage(new PageSize(520,420));
                page.SetCropBox(new Rectangle(47,62,390,300));
                page.SetRotation(i * 90);
            }
        }
        var recent = new RecentDocumentsService(path + ".recent", []);
        var first = new EditorViewModel();
        first.SetRecentDocumentsService(recent);
        var library = new DocumentLibraryService(path + ".library", path + ".meta");
        var shell = new MainWindowViewModel(new HomeViewModel(recentDocumentsService: recent, libraryService: library),
            first, sessionStore: new DocumentSessionStore(path + ".session"));
        var desktop = new MainWindow(shell, new WindowPlacementStore(path + ".placement"))
        {
            Left = -18000, Top = -18000, Width = 1260, Height = 928, ShowInTaskbar = false,
            ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual
        };
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        try
        {
            desktop.Show();
            EditorLayout Layout() => Find<EditorLayout>(desktop).Single(x => x.IsVisible);
            async Task<EditorViewModel> Open(PageDisplayMode mode)
            {
                await shell.OpenExternalFilesAsync([path]);
                await WaitUntil(() => shell.ActiveTab != null && Find<EditorLayout>(desktop).Any(e => e.IsVisible), "open cropped paper");
                var editor = shell.ActiveTab!.Editor;
                TestAssert.Same(editor, Layout().DataContext);
                editor.SetPageDisplayMode(mode);
                editor.SelectTool(EditorToolKind.Select);
                editor.SelectedRibbonTab = EditorRibbonTab.Start;
                await editor.EnsureCurrentPagePreviewLoadedAsync();
                await editor.ActiveOcrCache;
                await editor.ActiveVersions;
                await Settle();
                return editor;
            }

            var editor = await Open(PageDisplayMode.SinglePage);
            var recognition = editor.ActiveRecognition;
            for (var i = 1; i <= 4; i++)
            {
                editor.SelectPage(i);
                await editor.EnsureCurrentPagePreviewLoadedAsync();
                editor.ZoomToPageZoom(i % 2 == 1 ? .94 : 1.15);
                await Settle();
                TestAssert.True(editor.CurrentPageLayoutWidth == (i % 2 == 1 ? 390 : 300));
                TestAssert.Equal(0,editor.CurrentPageInkStrokes.Count);
                var scale = editor.PageScale;
                TestAssert.True(editor.AddShapeAnnotation(new Rect(32*scale, 42*scale, 103*scale, 48*scale)) != null);
                StudioReviewItemsTests.AddInk(editor,y:62);
                await InvokeButton(Layout(),"撤回");
                TestAssert.True(editor.CurrentPageInkStrokes.Count == 0 && editor.CurrentPageShapeAnnotations.Count == 1);
                await InvokeButton(Layout(),"重做");
                TestAssert.Equal(1,editor.CurrentPageInkStrokes.Count);
                await Settle();
                Capture((FrameworkElement)Layout().Workspace.FindName("PageStage"),"inkspace-before-" + i);
            }
            await InvokeButton(Layout(),"保存");
            await WaitUntil(() => !shell.SaveActiveDocumentCommand.IsExecuting && !editor.IsSaving, "save cropped paper");
            TestAssert.True(!editor.HasUnsavedChanges && ReferenceEquals(recognition, editor.ActiveRecognition));
            var saved = File.ReadAllBytes(path);
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } samples)
                File.WriteAllBytes(Path.Combine(samples,"inkspace-wpf.pdf"),saved);
            shell.CloseTab(shell.ActiveTab);
            TestAssert.Equal(0,shell.DocumentTabs.Count);
            var reader = await Open(PageDisplayMode.Continuous);
            for (var n = 1; n <= 4; n++)
            {
                reader.SelectPage(n);
                await reader.EnsureCurrentPagePreviewLoadedAsync();
                await Settle();
                TestAssert.Equal(1,reader.CurrentPageShapeAnnotations.Count);
                var start = reader.CurrentPageInkStrokes.Single().StylusPoints[0];
                TestAssert.True(Math.Abs(start.X - 48) < .1 && Math.Abs(start.Y - 62) < .1);
                var page = Find<ContinuousPageSurface>(Layout()).Single(c => c.IsLoaded && c.IsVisible &&
                    c.DataContext is ContinuousPageItemViewModel item && item.PageNumber == n);
                Capture((FrameworkElement)page.FindName("SurfaceRoot"),"inkspace-reopened-" + n);
            }
            TestAssert.True(FileContent.Matches(path, saved) && !reader.HasUnsavedChanges);
            Console.WriteLine("PASS INKSPACE WPF four rotated crops, shape and pen, four undo/redo pairs, save, close, continuous reopen, clean");
        }
        finally
        {
            desktop.DataContext = null;
            desktop.Close();
            foreach (var tab in shell.DocumentTabs) tab.Dispose();
        }
    }
}
