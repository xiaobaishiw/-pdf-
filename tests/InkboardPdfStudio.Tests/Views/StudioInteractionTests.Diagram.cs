using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseDiagram(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        var lesson = Path.ChangeExtension(path, "logic.pdf");
        var book = Path.ChangeExtension(path, "practice.pdf");
        StudioDiagramTests.MakeLesson(lesson);
        var original = File.ReadAllBytes(lesson);
        var workspace = layout.Workspace;
        var panel = layout.Study;
        window.PreviewMouseMove += (_, e) => e.Handled = true;
        vm.OpenDocument(lesson);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        var job = vm.ActiveRecognition;
        var expected = new[] { new Rect(142,146,197,140), new Rect(52,168,287,89) };

        async Task Draw(int page, PageDisplayMode mode, bool reverse)
        {
            vm.SetPageDisplayMode(mode);
            vm.SelectPage(page);
            vm.ZoomToPageZoom(page == 1 ? 1.3 : 1.05);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            workspace.JumpToPage(page, remember: false);
            vm.SelectTool(EditorToolKind.Shape);
            await Settle();
            FrameworkElement host = vm.IsContinuousPageMode
                ? Find<ContinuousPageSurface>(workspace).Single(c => c.IsVisible && c.IsLoaded &&
                    c.DataContext is ContinuousPageItemViewModel model && model.PageNumber == page)
                : workspace;
            var paper = (FrameworkElement)host.FindName(vm.IsContinuousPageMode ? "SurfaceRoot" : "PageStage");
            var box = expected[page-1];
            var space = vm.PageSpace(page)!.Value;
            var bounds = space.ToView(box, paper.RenderSize);
            var from = reverse ? bounds.BottomRight : bounds.TopLeft;
            var to = reverse ? bounds.TopLeft : bounds.BottomRight;
            await AreaPointer(host, paper, "DownAsync", from);
            TestAssert.True(paper.IsMouseCaptured, $"pointer {page} {mode} {from} {paper.RenderSize}");
            await AreaPointer(host, paper, "Move", to);
            await AreaPointer(host, paper, "UpAsync", to);
            await Settle();
            TestAssert.True(!paper.IsMouseCaptured && vm.CurrentPageNumber == page);
            var shape = vm.CurrentPageShapeAnnotations.Single();
            TestAssert.True(Math.Abs(shape.BaseX-box.Left)<.02 && Math.Abs(shape.BaseY-box.Top)<.02 &&
                Math.Abs(shape.BaseWidth-box.Width)<.02 && Math.Abs(shape.BaseHeight-box.Height)<.02,
                $"page {page} expected {box}, shape {shape.BaseX},{shape.BaseY} {shape.BaseWidth}x{shape.BaseHeight}");
            TestAssert.True(vm.Undo() && !vm.CurrentPageShapeAnnotations.Any());
            TestAssert.True(vm.Redo() && vm.CurrentPageShapeAnnotations.Count == 1);
            vm.SelectTool(EditorToolKind.Select);
            await Settle();
            Console.WriteLine($"PASS BOX {page} {mode} reverse={reverse} input {bounds} undo redo");
        }
        await Draw(1,PageDisplayMode.SinglePage,false);
        await Draw(2,PageDisplayMode.Continuous,true);
        TestAssert.True(FileContent.Matches(lesson,original) && vm.HasUnsavedChanges);
        await InvokeButton(layout,"查看重点");
        await panel.ActiveNotes;
        await Settle();
        TestAssert.True(panel.WithAreas.IsVisible && panel.WithAreas.IsChecked == false && panel.Notes.Items.Count == 0 &&
            panel.ReviewHint.Text.Contains("矩形"), panel.ReviewHint.Text);
        Capture(layout,"diagram-choose");
        panel.WithAreas.IsChecked=true;
        await Settle();
        var rows=panel.Notes.Items.Cast<ReviewItem>().ToArray();
        TestAssert.True(rows.Length==2 && rows.All(i=>i.IsArea && i.Quote=="" && RecallSet.Eligible(i)) && panel.BeginRecall.IsEnabled);
        panel.NoteQuery.Text="2";
        TestAssert.True(panel.Notes.Items.Count==1);
        panel.NoteQuery.Clear();
        var before=vm.ReviewRevision;
        var samples=0;
        void CheckPanel(int page, bool visible)
        {
            TestAssert.True(vm.CurrentPageNumber==page && vm.Recall?.Active.IsArea==true &&
                vm.Recall.Revealed != visible && panel.RevealRound.IsVisible==visible);
            var cover=Find<RecallSurface>(layout).Single(v=>v.Page==page && v.IsVisible);
            var size=vm.PageSpace(page)!.Value.Size;
            var img=new RenderTargetBitmap((int)Math.Ceiling(cover.ActualWidth),(int)Math.Ceiling(cover.ActualHeight),96,96,PixelFormats.Pbgra32);
            img.Render(cover);
            var pixel=new byte[4];
            var bounds=expected[page-1];
            foreach(double x in new[]{-.05,.03,.2,.7,.97,1.05})
            foreach(double y in new[]{-.08,.06,.22,.78,.94,1.08})
            {
                var a=(int)((bounds.Left+x*bounds.Width)*cover.ActualWidth/size.Width);
                var b=(int)((bounds.Top+y*bounds.Height)*cover.ActualHeight/size.Height);
                img.CopyPixels(new Int32Rect(a,b,1,1),pixel,4,0);
                var solid=visible && x>0 && x<1 && y>0 && y<1;
                TestAssert.True(solid ? pixel[3]==255 : pixel[3]==0, $"mask p{page} at {a},{b} alpha {pixel[3]}");
                samples++;
            }
        }

        foreach (var mode in new[] { PageDisplayMode.Continuous,PageDisplayMode.SinglePage })
        {
            vm.SetPageDisplayMode(mode);
            ThemeManager.Shared.SetMode(vm.IsContinuousPageMode ? AppThemeMode.Dark : AppThemeMode.Light);
            await Settle();
            await InvokeButton(panel,"遮字自测");
            for (var page=1;page<=2;page++)
            {
                await vm.EnsureCurrentPagePreviewLoadedAsync();
                await Settle();
                CheckPanel(page,true);
                Capture(layout,$"diagram-{mode}-{page}-q");
                await InvokeButton(panel,"揭晓原文");
                CheckPanel(page,false);
                Capture(layout,$"diagram-{mode}-{page}-a");
                await InvokeButton(panel,page==2 ? "再看" : "记住了");
            }
            TestAssert.True(panel.RepeatRound.IsVisible && vm.Recall==null);
            await InvokeButton(panel,"回到起点");
            await Settle();
            panel.WithAreas.IsChecked=false;
            panel.OnlyAgain.IsChecked=true;
            TestAssert.True(panel.Notes.Items.Count==1 && !panel.WithAreas.IsVisible &&
                panel.Notes.Items[0] is ReviewItem { PageNumber:2,IsArea:true });
            panel.OnlyAgain.IsChecked=false;
            panel.WithAreas.IsChecked=true;
        }
        TestAssert.True(before==vm.ReviewRevision && vm.HasUnsavedChanges && ReferenceEquals(job,vm.ActiveRecognition),
            $"Self test changed revision {before} to {vm.ReviewRevision}, dirty={vm.HasUnsavedChanges}, same OCR={ReferenceEquals(job,vm.ActiveRecognition)}");
        Console.WriteLine($"PASS DIAGRAM opacity probes={samples} diagram and formula at 270 degrees, two modes, filter, bookmark");
        await InvokeButton(panel,"导出复习讲义");
        panel.ExerciseMode.IsChecked=true;
        await Settle();
        await InvokeButton(panel, "挑选本次练习题");
        var choices = panel.QuestionList.Items.Cast<QuestionListBox.Choice>().ToArray();
        TestAssert.True(choices.Length == 2 && choices.All(x => x.Item.IsArea && x.Preview.Contains("页面")));
        panel.QuestionList.SelectedItems.Remove(choices[0]);
        var row = (ListBoxItem)panel.QuestionList.ItemContainerGenerator.ContainerFromItem(choices[0])!;
        await InvokeButton(row, "定位这道题");
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        TestAssert.True(vm.CurrentPageNumber == 1 && ReferenceEquals(panel.QuestionList.SelectedItems.Cast<object>().Single(),choices[1]));
        Capture(layout,"picked-diagram");
        await InvokeButton(panel, "取消挑题");
        TestAssert.True(panel.ExerciseHeader.Text.Contains("2 页练习") && panel.ReviewFlags?.Count == 1);
        TestAssert.True(panel.CloseHandout());
        await Settle();
        Capture(layout, "picked-shortcut-diagram");
        await InvokeButton(panel, "从重点挑题");
        var secondArea = panel.QuestionList.Items.Cast<QuestionListBox.Choice>().Single(c => c.Item.PageNumber == 2);
        await InvokeButton(panel, "取消全选练习题");
        panel.QuestionList.SelectedItems.Add(secondArea);
        await InvokeButton(panel, "原页自测所选题目");
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        TestAssert.True(vm.Recall?.Set.Questions.Length == 1 && ReferenceEquals(vm.Recall.Active, secondArea.Item) &&
            vm.Recall.Set.OnPage(1).Count == 0 && panel.RoundIndex.Text == "1 / 1");
        var probesBefore = samples;
        CheckPanel(2,true);
        Capture(layout, "picked-recall-diagram");
        await InvokeButton(panel,"揭晓原文");
        CheckPanel(2,false);
        await InvokeButton(panel,"回到起点");
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        TestAssert.True(samples - probesBefore == 72 && vm.CurrentPageNumber == 1 && vm.Recall == null &&
            panel.HandoutOptions.IsVisible && panel.ReviewFlags?.Count == 1 && panel.ExerciseHeader.Text.Contains("已选 1 / 2 题") &&
            before == vm.ReviewRevision && ReferenceEquals(job,vm.ActiveRecognition) && FileContent.Matches(lesson, original));
        Console.WriteLine("PASS PICKED RECALL rotated diagram, 72 opacity probes, return and bookmark unchanged");
        await InvokeButton(panel, "修改本次出题范围");
        await InvokeButton(panel, "全选练习题");
        await InvokeButton(panel, "确认挑题");
        var tries=0;
        vm.ShowExportDialog=d=>
        {
            d.FileName=book;
            if (tries++ < 2) panel.WithAreas.IsChecked=false;
            return true;
        };
        await InvokeButton(panel,"导出遮字练习 PDF");
        TestAssert.True(!await panel.ActiveReviewExport && !File.Exists(book));
        // A manual selection keeps the options open during an empty filter.
        TestAssert.True(panel.HandoutOptions.IsVisible && !panel.CreateExercises.IsEnabled &&
            panel.ExerciseHeader.Text.Contains("没有匹配"));
        panel.WithAreas.IsChecked = true;
        TestAssert.True(panel.ExerciseHeader.Text.Contains("已选 2 / 2 题") &&
            panel.CreateExercises.IsEnabled && panel.CloseHandout());
        // Repeat without a manual selection. This path returns to the list.
        await InvokeButton(panel, "导出复习讲义");
        panel.ExerciseMode.IsChecked=true;
        await Settle();
        await InvokeButton(panel,"导出遮字练习 PDF");
        TestAssert.True(!await panel.ActiveReviewExport && !File.Exists(book) && !panel.HandoutOptions.IsVisible);
        Console.WriteLine("PASS DIRECT PICK rotated area from list and safe modal changes with and without explicit selection");
        panel.WithAreas.IsChecked=true;
        await InvokeButton(panel,"导出复习讲义");
        panel.ExerciseMode.IsChecked=true;
        await Settle();
        await InvokeButton(panel,"导出遮字练习 PDF");
        TestAssert.True(await panel.ActiveReviewExport && File.Exists(book),vm.RecognitionMessage);
        TestAssert.True(FileContent.Matches(lesson,original) && vm.HasUnsavedChanges && ReferenceEquals(job,vm.ActiveRecognition));
        panel.Close();
        TestAssert.True(await vm.SaveDocumentAsync() && !vm.HasUnsavedChanges);
        var saved=File.ReadAllBytes(lesson);
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } dir)
        {
            File.WriteAllBytes(Path.Combine(dir,"diagram-original.pdf"),original);
            File.WriteAllBytes(Path.Combine(dir,"diagram-saved.pdf"),saved);
            File.Copy(book,Path.Combine(dir,"diagram-exercises.pdf"),true);
        }
        vm.OpenDocument(lesson);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        await InvokeButton(layout,"查看重点");
        await panel.ActiveNotes;
        await Settle();
        TestAssert.True(panel.WithAreas.IsChecked==false && panel.Notes.Items.Count==0);
        panel.WithAreas.IsChecked=true;
        TestAssert.True(panel.Notes.Items.Count==2 && panel.BeginRecall.IsEnabled);
        await InvokeButton(panel,"遮字自测");
        await Settle();
        CheckPanel(1,true);
        workspace.SelectAllEditableContent();
        workspace.NudgeSelection(24,10);
        await panel.ActiveNotes;
        await Settle();
        TestAssert.True(vm.HasUnsavedChanges && vm.Recall==null && !panel.RoundBody.IsVisible);
        TestAssert.True(vm.Undo());
        await panel.ActiveNotes;
        await Settle();
        TestAssert.True(FileContent.Matches(lesson,saved));
        await InvokeButton(panel, "导出复习讲义");
        panel.ExerciseMode.IsChecked = true;
        await Settle();
        await InvokeButton(panel, "挑选本次练习题");
        workspace.SelectAllEditableContent();
        workspace.NudgeSelection(12,3);
        await panel.ActiveNotes;
        await Settle();
        TestAssert.True(vm.HasUnsavedChanges && !panel.QuestionBody.IsVisible && !panel.HandoutOptions.IsVisible &&
            panel.QuestionList.Items.Count == 0 && panel.ReviewBody.IsVisible);
        TestAssert.True(vm.Undo());
        await panel.ActiveNotes;
        TestAssert.True(FileContent.Matches(lesson, saved));
        Console.WriteLine("PASS PICK WPF diagram, locate, cancel, bookmark retained, stop picking after original moved, undo");
        Console.WriteLine("PASS DIAGRAM no extra OCR, reject modal changes, export, reopen, moved rectangle ends round, undo");
    }
}
