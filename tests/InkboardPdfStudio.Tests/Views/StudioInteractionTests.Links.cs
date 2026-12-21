using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseLinks(Window window, EditorLayout layout, EditorViewModel vm, string sample)
    {
        var file = Path.ChangeExtension(sample, "links.pdf");
        StudioLinkTests.Create(file);
        var original = File.ReadAllBytes(file);
        vm.OpenDocument(file);
        // Mouse capture synchronously promotes the physical desktop position.
        // Ignore those unrelated routed moves in this off-screen fixture. All test
        // moves go through AreaPointer and the real page-relative input handlers.
        window.PreviewMouseMove += (_, e) => e.Handled = true;
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        vm.SelectTool(EditorToolKind.Select);
        var workspace = layout.Workspace;
        var viewer = workspace.PageScrollViewer;
        var job = vm.ActiveRecognition;
        Point Offset() => new(viewer.HorizontalOffset, viewer.VerticalOffset);

        async Task Ready()
        {
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
        }
        (FrameworkElement Host, FrameworkElement Paper) Sheet()
        {
            if (!vm.IsContinuousPageMode) return (workspace, workspace.PageStage);
            var surface = Find<ContinuousPageSurface>(workspace).Single(c => c.IsLoaded && c.IsVisible &&
                c.DataContext is ContinuousPageItemViewModel item && item.PageNumber == vm.CurrentPageNumber);
            return (surface, surface.SurfaceRoot);
        }
        async Task Hover(FrameworkElement host, Point at)
        {
            var probe = host.GetType().GetMethod("UpdateSelectableTextCursorAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            await (Task)probe.Invoke(host, [at])!;
        }
        async Task Click(int start, int destination, double x, double y)
        {
            TestAssert.Equal(start, vm.CurrentPageNumber);
            var (host, paper) = Sheet();
            var space = vm.PageSpace(start)!.Value;
            var at = space.ToView(space.FromPdf(x, y), paper.RenderSize);
            await Hover(host, at);
            TestAssert.True(workspace.LinkHint.IsVisible && workspace.LinkHintLabel.Text.Contains($"第 {destination} 页"),
                $"Link unavailable at {start} / {at} / {workspace.LinkHintLabel.Text}");
            if (start == 1) Capture(layout, $"link-{destination}-{vm.PageDisplayMode}");
            await AreaPointer(host, paper, "DownAsync", at);
            TestAssert.True(paper.IsMouseCaptured && vm.CurrentPageNumber == start, $"Press at {start}");
            await AreaPointer(host, paper, "Move", at + new Vector(1, 1));
            await AreaPointer(host, paper, "UpAsync", at + new Vector(1, 1));
            await Ready();
            TestAssert.True(!paper.IsMouseCaptured && !workspace.LinkHint.IsVisible && !vm.HasTextRange);
            TestAssert.True(vm.CurrentPageNumber == destination, $"Expected {start} -> {destination}, got {vm.CurrentPageNumber}");
        }

        foreach (var mode in new[]{PageDisplayMode.Continuous, PageDisplayMode.SinglePage})
        {
            vm.SetPageDisplayMode(mode);
            ThemeManager.Shared.SetMode(vm.IsContinuousPageMode ? AppThemeMode.Light : AppThemeMode.Dark);
            vm.SelectPage(1);
            await Ready();
            vm.ZoomToPageZoom(1.75);
            await Settle();
            var (host, paper) = Sheet();
            var index = (await vm.ReadTextPageAsync(1))!;
            var words = index.Lines.SelectMany(l => l.Atoms).Where(a=>a.Quad.Center.Y is >287 and <308 && !a.IsSpace).ToArray();
            TestAssert.True(words.Length > 20, $"Missing link label {words.Length}");
            Point At(int i) => index.Space.ToView(words[i].Quad.Center, paper.RenderSize);
            var start = At(4);
            viewer.ScrollToVerticalOffset(start.Y - 205);
            viewer.ScrollToHorizontalOffset(46);
            await Settle();
            TestAssert.True(Offset().Y > 50);
            await Hover(host, start);
            TestAssert.True(workspace.LinkHint.IsVisible);
            var firstHint = viewer.TranslatePoint(new Point(88, viewer.ViewportHeight - 92), paper);
            var samePage = index.Space.ToView(index.Space.FromPdf(47, 235), paper.RenderSize);
            var delta = samePage - firstHint;
            viewer.ScrollToHorizontalOffset(Offset().X + delta.X);
            viewer.ScrollToVerticalOffset(Offset().Y + delta.Y);
            await Settle();
            await Hover(host, samePage);
            TestAssert.True(workspace.LinkHint.IsVisible && workspace.LinkHint.VerticalAlignment == VerticalAlignment.Top,
                $"Link hint {mode} at {paper.TranslatePoint(samePage,viewer)}, viewport {viewer.ViewportWidth}x{viewer.ViewportHeight}");
            await Settle();
            var cover = new Rect(workspace.LinkHint.TranslatePoint(default, paper), workspace.LinkHint.RenderSize);
            TestAssert.True(!cover.Contains(samePage), "Link hint covers its own target");
            var inside = Offset();
            await Click(1, 1, 47, 235);
            TestAssert.True(Math.Abs(Offset().Y - inside.Y) > 60 && workspace.Travel(false), "Same-page destination");
            await Ready();
            TestAssert.True((Offset() - inside).Length < 3);
            viewer.ScrollToHorizontalOffset(46);
            viewer.ScrollToVerticalOffset(start.Y - 205);
            await Settle();
            await Hover(host, start);
            vm.SelectTool(EditorToolKind.Pen);
            TestAssert.True(!workspace.LinkHint.IsVisible);
            vm.SelectTool(EditorToolKind.Select);
            await AreaPointer(host, paper, "DownAsync", start);
            await AreaPointer(host, paper, "Move", At(20));
            await AreaPointer(host, paper, "UpAsync", At(20));
            await Settle();
            TestAssert.True(vm.CurrentPageNumber == 1 && vm.SelectedText.Length > 10 && !workspace.TravelBack.IsEnabled,
                $"Drag should select text without a navigation entry: {vm.SelectedText}");
            vm.ClearTextRange();
            await Settle();
            await AreaPointer(host, paper, "DownAsync", start);
            await AreaPointer(host, paper, "Move", At(16));
            await AreaPointer(host, paper, "UpAsync", start);
            await Settle();
            TestAssert.True(vm.CurrentPageNumber == 1 && !workspace.TravelBack.IsEnabled, "Drag back to origin jumped");
            vm.ClearTextRange();
            await AreaPointer(host, paper, "DownAsync", start);
            await AreaPointer(host, paper, "Move", At(19));
            TestAssert.True(vm.SelectedTextHighlights.Count > 0 && !vm.HasTextRange, "Selection preview missing");
            paper.ReleaseMouseCapture();
            await AreaPointer(host, paper, "UpAsync", start);
            await Settle();
            TestAssert.True(vm.CurrentPageNumber == 1 && !workspace.TravelBack.IsEnabled);
            TestAssert.True(vm.SelectedTextHighlights.Count == 0 &&
                (!vm.IsContinuousPageMode || vm.ContinuousPages[0].SelectionHighlights.Count == 0),
                $"Selection preview still visible after capture loss in {mode}");
            var previous = Offset();
            await Click(1, 11, 100, 503);
            var (_, sheet) = Sheet();
            var anchor = sheet.TranslatePoint(new Point(40d/600*sheet.ActualWidth, 365d/800*sheet.ActualHeight), viewer);
            TestAssert.True(Math.Abs(anchor.Y - 48) < 3, $"Position differs {anchor}");
            TestAssert.True(workspace.Travel(false));
            await Ready();
            var error = (Offset()-previous).Length;
            TestAssert.True(error < 3 && vm.CurrentPageNumber == 1, $"Back {error}");
            TestAssert.True(workspace.Travel(true));
            await Ready();
            await Click(11, 6, 79, 388);
            await Click(6, 13, 174, 362);
            await Click(13, 1, 43, 341);
            vm.SelectPage(14);
            await Ready();
            TestAssert.True(!vm.CurrentPageHasNativeText);
            await Click(14, 7, 70, 563);
            TestAssert.True(!vm.HasUnsavedChanges && ReferenceEquals(job, vm.ActiveRecognition));
            Console.WriteLine($"PASS LINK WPF {mode} xyz={anchor.Y:F2} back={error:F2} click, drag, capture lost, rotated and cropped, no text");
            vm.OpenDocument(file);
            await Ready();
            vm.SelectTool(EditorToolKind.Select);
            TestAssert.True(!workspace.Travel(false) && !workspace.LinkHint.IsVisible);
            job = vm.ActiveRecognition;
        }
        TestAssert.True(original.SequenceEqual(File.ReadAllBytes(file)));
    }
}
