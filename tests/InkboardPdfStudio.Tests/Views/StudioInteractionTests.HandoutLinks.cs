using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseHandoutLinks(Window window, EditorLayout layout, EditorViewModel vm, string sample)
    {
        var source = Path.ChangeExtension(sample, "lessons.pdf");
        var output = Path.ChangeExtension(sample, "selection.pdf");
        StudioLinkTests.Create(source);
        var original = File.ReadAllBytes(source);
        vm.OpenDocument(source);
        window.PreviewMouseMove += (_, e) => e.Handled = true;
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        var job = vm.ActiveRecognition;
        foreach (var n in new[]{1, 2, 6, 13})
        {
            vm.SelectPage(n);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            StudioReviewItemsTests.AddComment(vm, n == 1 ? "PRIVATE EXCLUDED" : $"复习例题 {n}");
        }
        await Settle();
        var study = layout.Study;
        await InvokeButton(layout, "查看重点");
        await study.ActiveNotes;
        study.NoteQuery.Text = "复习例题";
        await Settle();
        TestAssert.True(study.Notes.Items.Count == 3);
        await InvokeButton(study, "导出复习讲义");
        TestAssert.True(study.HandoutPages.Text.EndsWith("2、6、13"));
        study.AppendNotes.IsChecked = true;
        vm.ShowExportDialog = dialog => { dialog.FileName = output; return true; };
        await InvokeButton(study, "导出讲义 PDF");
        TestAssert.True(await study.ActiveReviewExport, vm.RecognitionMessage);
        study.Close();
        TestAssert.True(FileContent.Matches(source,original) && vm.HasUnsavedChanges && ReferenceEquals(job, vm.ActiveRecognition));
        var copy = File.ReadAllBytes(output);
        var document = CommercialPdfEngine.OpenSnapshot(output, copy);
        var appendix = document.PageLayouts[3];
        TestAssert.True(document.PageCount == 4 && appendix.Links.Length == 3);
        TestAssert.True(document.PageLayouts.Take(3).All(p => p.Links.Length == 0));
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
            File.Copy(output, Path.Combine(folder, "handout-links-filtered.pdf"), true);

        var viewer = new EditorViewModel();
        using var tab = new DocumentTabViewModel(Guid.NewGuid(), viewer);
        layout.DataContext = viewer;
        viewer.OpenDocument(output);
        await viewer.EnsureCurrentPagePreviewLoadedAsync();
        await viewer.ActiveOcrCache;
        viewer.SelectTool(EditorToolKind.Select);
        var noOcr = viewer.ActiveRecognition;
        var workspace = layout.Workspace;
        var scroll = workspace.PageScrollViewer;
        Point Origin() => new(scroll.HorizontalOffset, scroll.VerticalOffset);
        var index = (await viewer.ReadTextPageAsync(4))!;
        TestAssert.True(index.Lines.All(l => !l.Text.Contains("PRIVATE")));
        var errors = new List<double>();
        foreach (var mode in new[]{PageDisplayMode.Continuous, PageDisplayMode.SinglePage})
        {
            viewer.SetPageDisplayMode(mode);
            ThemeManager.Shared.SetMode(viewer.IsContinuousPageMode ? AppThemeMode.Light : AppThemeMode.Dark);
            viewer.SelectPage(4);
            await viewer.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            viewer.ZoomToPageZoom(1.45);
            await Settle();
            workspace.JumpToPage(4, remember: false);
            await Settle();
            for (var i = 0; i < 3; i++)
            {
                var item = appendix.Links[i];
                TestAssert.Equal(i + 1, item.Target.Page);
                FrameworkElement host = viewer.IsContinuousPageMode
                    ? Find<ContinuousPageSurface>(workspace).Single(c => c.IsVisible && c.IsLoaded &&
                        c.DataContext is ContinuousPageItemViewModel { PageNumber: 4 })
                    : workspace;
                var paper = (FrameworkElement)host.FindName(viewer.IsContinuousPageMode ? "SurfaceRoot" : "PageStage");
                var area = appendix.Coordinates.ToView(item.Bounds, paper.RenderSize);
                var over = new Point(i==0 ? area.Left+30 : area.Right-63, area.Top+area.Height/2);
                var at = paper.TranslatePoint(over,scroll);
                TestAssert.True(at.X > 0 && at.X < scroll.ViewportWidth && at.Y > 0 && at.Y < scroll.ViewportHeight, $"Outside viewport {at}");
                TestAssert.True(workspace.ShowLinkHint(paper,4,over));
                if (i==1) Capture(layout,"handout-jump-"+mode);
                var start = Origin();
                await AreaPointer(host,paper,"DownAsync",over);
                await AreaPointer(host,paper,"UpAsync",over);
                await viewer.EnsureCurrentPagePreviewLoadedAsync();
                await Settle();
                TestAssert.True(viewer.CurrentPageNumber == i+1 && !viewer.HasTextRange, $"Link destination {i+1}");
                await InvokeButton(workspace,"返回原处");
                await viewer.EnsureCurrentPagePreviewLoadedAsync();
                await Settle();
                var error = (Origin()-start).Length;
                TestAssert.True(viewer.CurrentPageNumber == 4 && error < 3, $"Appendix return {error:F2}");
                errors.Add(error);
            }
        }
        TestAssert.True(!viewer.HasUnsavedChanges && ReferenceEquals(noOcr,viewer.ActiveRecognition) && FileContent.Matches(output,copy));
        TestAssert.True(vm.HasUnsavedChanges && ReferenceEquals(job,vm.ActiveRecognition) && FileContent.Matches(source,original));
        Console.WriteLine($"PASS APPENDIX WPF 2,6,13 to 1,2,3 in continuous and single, 6 returns max={errors.Max():F2} DIP, no OCR or source changes");
    }
}
