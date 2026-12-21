using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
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
    private static async Task ExerciseWorkbook(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        var source = File.ReadAllBytes(path);
        var study = layout.Study;
        var output = Path.ChangeExtension(path, "workbook.pdf");
        var target = "keep"u8.ToArray();
        File.WriteAllBytes(output, target);
        vm.OpenDocument(path);
        // Keep the real desktop pointer out of this off-screen gesture.
        // Press, subthreshold move and release run through the page handlers.
        window.PreviewMouseMove += (_, e) => e.Handled = true;
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        vm.StartRecognition([1, 2]);
        await vm.ActiveRecognition;
        var job = vm.ActiveRecognition;
        var page = (await vm.ReadTextPageAsync(1))!;
        var text = (await vm.FindTextAsync("离线识别中文"))!;
        vm.ClearTextRange();
        StudioHighlighterTests.Draw(vm, page, text.Quads.Single(), reverse: true);
        StudioReviewItemsTests.AddInk(vm, y: 300);
        StudioReviewItemsTests.AddComment(vm, "NOTE ONLY FOR TEST");
        TestAssert.True(await vm.FindTextAsync("Inkboard PDF") != null);
        vm.ApplyTextMark(PdfTextMarkKind.Highlight);
        vm.SelectPage(2);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        var q = (await vm.ReadTextPageAsync(2))!.Lines.First(l => l.Text.Contains("HELLO"));
        TestAssert.True(await vm.FindTextAsync(q.Text.Trim()) != null);
        vm.ApplyTextMark(PdfTextMarkKind.Underline);
        await InvokeButton(layout, "查看重点");
        await study.ActiveNotes;
        await Settle();
        var snapshot = vm.ReviewRevision;
        async Task Select(RadioButton button)
        {
            var peer = new RadioButtonAutomationPeer(button);
            ((ISelectionItemProvider)peer.GetPattern(PatternInterface.SelectionItem)!).Select();
            await Settle();
            TestAssert.True(button.IsChecked == true);
        }
        TestAssert.True(study.PickForReview.IsVisible && study.BeginRecall.ActualWidth >= 64 &&
            study.BeginRound.ActualWidth >= 64 && study.PickForReview.ActualWidth >= 40);
        Capture(layout, "picked-shortcut");
        await InvokeButton(study, "从重点挑题");
        TestAssert.True(study.QuestionList.IsVisible && study.QuestionList.Items.Count == 3 &&
            !study.HandoutOptions.IsVisible && vm.CurrentPageNumber == 2);
        var priorMark = vm.HasActiveMark;
        var remove = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(study.QuestionList)!, 0, Key.Delete)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        study.QuestionList.RaiseEvent(remove);
        await Settle();
        Console.WriteLine($"PICK KEY Delete active={priorMark}, now={vm.HasActiveMark} revision={snapshot}->{vm.ReviewRevision}, handled={remove.Handled}");
        TestAssert.True(remove.Handled && vm.ReviewRevision == snapshot && priorMark == vm.HasActiveMark &&
            study.QuestionList.IsVisible && study.QuestionList.SelectedItems.Count == 3, "Delete leaked into the document");
        void WithModifiers(Key key, ModifierKeys modifiers)
        {
            var pressed = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(study.QuestionList)!, 0, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent, Source = study.QuestionList };
            TestAssert.True(study.RouteStudyKey(pressed, modifiers) && pressed.Handled);
        }
        TestAssert.True(priorMark);
        WithModifiers(Key.A, ModifierKeys.Control | ModifierKeys.Shift);
        WithModifiers(Key.Enter, ModifierKeys.Control);
        TestAssert.True(study.QuestionList.SelectedItems.Count == 0 && !study.RecallQuestions.IsEnabled && vm.Recall == null);
        WithModifiers(Key.A, ModifierKeys.Control);
        TestAssert.True(study.QuestionList.SelectedItems.Count == 3 && vm.HasActiveMark);
        await InvokeButton(study,"取消全选练习题");
        var cancel = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(study.QuestionList)!, 0, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        study.QuestionList.RaiseEvent(cancel);
        await Settle();
        TestAssert.True(cancel.Handled && !study.QuestionBody.IsVisible && study.PickForReview.IsVisible &&
            !study.HandoutOptions.IsVisible && vm.CurrentPageNumber == 2);
        await InvokeButton(study, "从重点挑题");
        TestAssert.True(study.QuestionList.SelectedItems.Count == 3);
        await InvokeButton(study, "确认挑题");
        TestAssert.True(study.HandoutOptions.IsVisible && study.ExerciseMode.IsChecked == true &&
            study.ExerciseHeader.Text.Contains("已选 3 / 3 题") && study.CloseHandout());
        Console.WriteLine("PASS DIRECT PICK list, cancel, select again, confirm and close with viewport intact");
        await InvokeButton(study, "导出复习讲义");
        TestAssert.True(study.ReadingOptions.IsVisible);
        study.SearchableBody.IsChecked = true;
        await Select(study.ExerciseMode);
        TestAssert.True(study.SearchableBody.IsChecked == false && !study.AppendNotes.IsVisible && !study.ReviewHandoutText.IsVisible);
        TestAssert.True(study.ExerciseHeader.Text.Contains("3 条") && study.ExerciseHeader.Text.Contains("2 页练习") &&
            study.ExerciseHint.Text.Contains("不出题") && study.HandoutPages.Text.Contains("1–2"), study.ExerciseHeader.Text);
        Capture(layout, "workbook-options");
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } geometry)
        {
            var entries = study.Notes.Items.Cast<ReviewItem>().Where(RecallSet.Eligible).Select(item => new
            {
                page = item.PageNumber, marker = item.Highlighter, text = item.Quote,
                bands = item.Mask!.Bands.Select(q => new[] { q.TopLeft, q.TopRight, q.BottomRight, q.BottomLeft }
                    .Select(p => new[] { p.X, p.Y }).ToArray()).ToArray()
            }).ToArray();
            File.WriteAllText(Path.Combine(geometry, "exercises-areas.json"), System.Text.Json.JsonSerializer.Serialize(entries));
        }
        study.NoteQuery.Text = "NOTE ONLY";
        await Settle();
        TestAssert.True(!study.CreateExercises.IsEnabled && study.ExerciseHeader.Text.Contains("没有"));
        study.NoteQuery.Text = "识别中文";
        window.Width = 908;
        window.Height = 636;
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        await Settle();
        TestAssert.True(study.ExerciseHeader.Text.Contains("1 页练习") && study.CreateExercises.IsEnabled);
        Capture(layout, "workbook-filtered");
        var attempts = 0;
        vm.ShowExportDialog = dialog =>
        {
            TestAssert.True(dialog.FileName.EndsWith("遮字练习.pdf") && dialog.Title.Contains("原文") && dialog.OverwritePrompt);
            dialog.FileName = output;
            attempts++;
            if (attempts == 2) study.NoteQuery.Clear();
            if (attempts == 3) study.OrdinaryHandout.IsChecked = true;
            return attempts != 1;
        };
        async Task<bool> Export()
        {
            await InvokeButton(study, "导出遮字练习 PDF");
            var ok = await study.ActiveReviewExport;
            await Settle();
            return ok;
        }
        TestAssert.True(!await Export() && FileContent.Matches(output, target));
        TestAssert.True(!await Export() && FileContent.Matches(output, target) && study.ExerciseHeader.Text.Contains("2 页练习"));
        TestAssert.True(!await Export() && FileContent.Matches(output, target) && !study.CreateExercises.IsVisible);
        await Select(study.ExerciseMode);
        study.NoteQuery.Text = "识别中文";
        TestAssert.True(await Export() && !study.HandoutOptions.IsVisible, vm.RecognitionMessage);
        var filtered = File.ReadAllBytes(output);
        var narrow = CommercialPdfEngine.OpenSnapshot(output, filtered);
        TestAssert.True(narrow.PageCount == 2 && narrow.PageLayouts[0].Links.Single().Target.Page == 2);
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } result)
            File.Copy(output, Path.Combine(result, "exercises-filtered.pdf"), true);
        study.NoteQuery.Clear();
        var dialogBeforePicks = vm.ShowExportDialog;
        var bookmarkCount = study.ReviewFlags?.Count;
        var pickedFile = Path.ChangeExtension(path, "picked.pdf");
        File.WriteAllBytes(pickedFile, filtered);
        var dialogs = 0;
        vm.ShowExportDialog = dialog =>
        {
            dialogs++;
            dialog.FileName = pickedFile;
            if (dialogs == 1)
            {
                study.ChooseQuestions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                TestAssert.True(study.QuestionList.Items.Count == 3);
                study.QuestionList.SelectAll();
                study.ApplyQuestions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            return true;
        };
        await InvokeButton(study, "导出复习讲义");
        await Select(study.ExerciseMode);
        await InvokeButton(study, "挑选本次练习题");
        TestAssert.True(study.QuestionList.IsVisible && study.QuestionList.Items.Count == 3 &&
            study.QuestionList.SelectedItems.Count == 3 && !study.SelectAllQuestions.IsEnabled);
        var identical = study.QuestionList.Items.Cast<QuestionListBox.Choice>().First().Item;
        var repeated = Enumerable.Range(0, 20000).Select(_ => identical with { }).ToArray();
        var scale = new QuestionListBox { SelectionMode = SelectionMode.Multiple };
        var started = System.Diagnostics.Stopwatch.StartNew();
        scale.Present(repeated, null);
        TestAssert.Equal(20000, scale.SelectedItems.Count);
        var include = new HashSet<ReviewItem>([repeated[0], repeated[^1]], ReferenceEqualityComparer.Instance);
        scale.Present(repeated, include);
        TestAssert.True(scale.SelectedItems.Count == 2 && scale.Picked().SetEquals(include));
        scale.ItemsSource = null;
        Console.WriteLine($"PASS PICK WPF 20000 equal rows, first and last independently selected, elapsed {started.ElapsedMilliseconds} ms");
        await InvokeButton(study, "取消全选练习题");
        TestAssert.True(study.QuestionList.SelectedItems.Count == 0 && !study.ApplyQuestions.IsEnabled && !study.RecallQuestions.IsEnabled);
        await InvokeButton(study, "全选练习题");
        TestAssert.True(study.QuestionList.SelectedItems.Count == 3);
        TestAssert.True(study.CloseHandout() && study.HandoutOptions.IsVisible && study.ChooseQuestions.IsVisible);
        async Task ChooseMarker(bool first)
        {
            await InvokeButton(study, first ? "挑选本次练习题" : "修改本次出题范围");
            await InvokeButton(study, "取消全选练习题");
            var row = study.QuestionList.Items.Cast<QuestionListBox.Choice>().Single(item => item.Preview.Contains("识别中文"));
            study.QuestionList.SelectedItems.Add(row);
            await Settle();
            TestAssert.True(row.Item.Highlighter && study.QuestionCount.Text.Contains("1 / 3") &&
                study.ApplyQuestions.IsEnabled && vm.CurrentPageNumber == 2);
            if (first)
            {
                Capture(layout, "picked-question");
                TestAssert.True(study.RecallQuestions.ActualWidth >= 60 && study.ApplyQuestions.ActualWidth >= 44);
                await InvokeButton(study, "原页自测所选题目");
                await vm.EnsureCurrentPagePreviewLoadedAsync();
                await Settle();
                TestAssert.True(study.RoundBody.IsVisible && !study.QuestionBody.IsVisible &&
                    vm.Recall is { Revealed: false } frame && ReferenceEquals(frame.Active, row.Item) &&
                    frame.Set.Questions.Length == 1 && frame.Set.OnPage(1).Count == 1 && frame.Set.OnPage(2).Count == 0 &&
                    study.RoundIndex.Text == "1 / 1" && !study.RoundChoices.IsVisible);
                var locate = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(study.RevealRound)!, 0, Key.F3)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                study.RevealRound.RaiseEvent(locate);
                await Settle();
                TestAssert.True(locate.Handled && vm.Recall is { Revealed: false } located &&
                    ReferenceEquals(located.Active, row.Item) && vm.ReviewRevision == snapshot);
                Capture(layout, "picked-recall-marker");
                await InvokeButton(study, "揭晓原文");
                TestAssert.True(vm.Recall?.Revealed == true && study.RoundChoices.IsVisible);
                await InvokeButton(study, "记住了");
                TestAssert.True(vm.Recall == null && !study.RevealRound.IsVisible);
                await InvokeButton(study, "回到起点");
                await vm.EnsureCurrentPagePreviewLoadedAsync();
                await Settle();
                TestAssert.True(study.HandoutOptions.IsVisible && vm.CurrentPageNumber == 2 &&
                    study.ReviewFlags?.Count == bookmarkCount && vm.ReviewRevision == snapshot &&
                    !study.QuestionList.IsVisible && !study.RoundBody.IsVisible && FileContent.Matches(path,source));
            }
            else await InvokeButton(study, "确认挑题");
            TestAssert.True(study.HandoutPages.Text.Contains("原第 1 页") && study.ExerciseHeader.Text.Contains("已选 1 / 3 题"),
                study.ExerciseHeader.Text);
        }
        await ChooseMarker(true);
        await InvokeButton(study, "修改本次出题范围");
        TestAssert.True(study.QuestionList.SelectedItems.Count == 1);
        var onSecond = study.QuestionList.Items.Cast<QuestionListBox.Choice>().Single(c => c.Item.PageNumber == 2);
        study.QuestionList.SelectedItems.Add(onSecond);
        WithModifiers(Key.Enter, ModifierKeys.Control);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        TestAssert.True(vm.Recall?.Set.Questions.Length == 2 && vm.Recall.Active.Highlighter &&
            vm.Recall.Set.OnPage(1).Count == 1 && vm.Recall.Set.OnPage(2).Count == 1);
        await InvokeButton(study, "揭晓原文");
        await InvokeButton(study, "记住了");
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        TestAssert.True(vm.Recall is { Revealed: false } next && ReferenceEquals(next.Active,onSecond.Item) &&
            study.RoundIndex.Text == "2 / 2");
        Capture(layout, "picked-recall-next");
        await InvokeButton(study, "揭晓原文");
        await InvokeButton(study, "再看");
        TestAssert.True(vm.Recall == null && study.RepeatRound.IsVisible && study.BackRound.IsEnabled);
        var back = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(study.BackRound)!, 0, Key.Back)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        study.BackRound.RaiseEvent(back);
        await Settle();
        TestAssert.True(back.Handled && vm.ReviewRevision == snapshot);
        Console.WriteLine("PASS PICK KEYS protected active mark, Escape, F3, Ctrl+A, Ctrl+Shift+A, Ctrl+Enter, Backspace");
        TestAssert.True(vm.Recall is { Revealed: false } restored && ReferenceEquals(restored.Active, onSecond.Item) &&
            study.RoundIndex.Text == "2 / 2" && !study.RoundChoices.IsVisible);
        await InvokeButton(study, "回到起点");
        await Settle();
        TestAssert.True(vm.Recall == null && vm.CurrentPageNumber == 2 &&
            study.ExerciseHeader.Text.Contains("已选 2 / 3 题") && vm.ReviewRevision == snapshot &&
            study.ReviewFlags?.Count == bookmarkCount);
        await InvokeButton(study, "修改本次出题范围");
        TestAssert.True(study.QuestionList.SelectedItems.Count == 2);
        study.QuestionList.SelectedItems.Remove(study.QuestionList.Items.Cast<QuestionListBox.Choice>()
            .Single(c => c.Item.PageNumber == 2));
        await InvokeButton(study, "确认挑题");
        Console.WriteLine("PASS PICKED RECALL marker, cross-page two of three, reveal, remember, again, back, return, stable filtering and export choices");
        await InvokeButton(study, "修改本次出题范围");
        TestAssert.True(study.QuestionList.SelectedItems.Count == 1);
        await InvokeButton(study, "全选练习题");
        await InvokeButton(study, "取消挑题");
        TestAssert.True(study.ExerciseHeader.Text.Contains("已选 1 / 3 题"));
        study.NoteQuery.Text = "HELLO";
        TestAssert.True(!study.CreateExercises.IsEnabled && study.ChooseQuestions.IsVisible &&
            study.ExerciseHeader.Text.Contains("没有已选"));
        study.NoteQuery.Clear();
        TestAssert.True(study.CreateExercises.IsEnabled && study.ExerciseHeader.Text.Contains("已选 1 / 3 题"));
        TestAssert.True(!await Export() && FileContent.Matches(pickedFile,filtered) &&
            vm.RecognitionMessage.Contains("导出选项已更改"), vm.RecognitionMessage);
        await ChooseMarker(false);
        TestAssert.True(await Export() && dialogs == 2 && !study.HandoutOptions.IsVisible,vm.RecognitionMessage);
        vm.ShowExportDialog = dialogBeforePicks;
        TestAssert.True(study.ReviewFlags?.Count == bookmarkCount && study.Notes.Items.Count > 3 &&
            study.QuestionList.Items.Count == 0 && vm.CurrentPageNumber == 2);
        var pickedBook = CommercialPdfEngine.OpenSnapshot(pickedFile, File.ReadAllBytes(pickedFile));
        TestAssert.True(pickedBook.PageCount == 2 && pickedBook.PageLayouts[0].Links.Single().Target.Page == 2);
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } pickedDir)
            File.Copy(pickedFile, Path.Combine(pickedDir, "exercises-picked.pdf"), true);
        Console.WriteLine("PASS PICK WPF only eligible rows, one marker, all, clear, cancel, filter intersection, modal change, bookmarks and viewport untouched");
        await InvokeButton(study, "导出复习讲义");
        TestAssert.True(study.ReadingOptions.IsVisible && !study.ExerciseOptions.IsVisible && study.SearchableBody.IsChecked == false);
        await Select(study.ExerciseMode);
        TestAssert.True(await Export() && !study.HandoutOptions.IsVisible, vm.RecognitionMessage);
        study.Close();
        var bytes = File.ReadAllBytes(output);
        var doc = CommercialPdfEngine.OpenSnapshot(output, bytes);
        TestAssert.True(doc.PageCount == 4 && attempts == 5 && vm.CurrentPageNumber == 2 && vm.HasUnsavedChanges &&
            vm.ReviewRevision == snapshot && ReferenceEquals(job, vm.ActiveRecognition) && FileContent.Matches(path, source));
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } dir)
            File.Copy(output, Path.Combine(dir, "exercises-live.pdf"), true);
        Console.WriteLine("PASS WORKBOOK WPF cancel, filters, format changed during dialog, native, OCR, highlighter, ink and two sizes, old output preserved");

        var viewer = new EditorViewModel();
        using var tab = new DocumentTabViewModel(Guid.NewGuid(), viewer);
        layout.DataContext = viewer;
        viewer.OpenDocument(output);
        await viewer.EnsureCurrentPagePreviewLoadedAsync();
        viewer.SelectTool(EditorToolKind.Select);
        var initial = viewer.ActiveRecognition;
        var workspace = layout.Workspace;
        var scroll = workspace.PageScrollViewer;
        window.Width = 1250;
        window.Height = 850;
        var checks = 0;
        foreach (var mode in new[] { PageDisplayMode.SinglePage, PageDisplayMode.Continuous })
        {
            viewer.SetPageDisplayMode(mode);
            ThemeManager.Shared.SetMode(viewer.IsContinuousPageMode ? AppThemeMode.Light : AppThemeMode.Dark);
            viewer.ZoomToPageZoom(1.1);
            for (var i = 1; i <= 4; i++)
            {
                var info = doc.PageLayouts[i - 1];
                var link = info.Links.Single();
                var expected = i <= 2 ? i + 2 : i - 2;
                TestAssert.True(link.Target.Page == expected);
                viewer.SelectPage(i);
                await viewer.EnsureCurrentPagePreviewLoadedAsync();
                workspace.JumpToPage(i, remember: false);
                await Settle();
                FrameworkElement host = viewer.IsContinuousPageMode
                    ? Find<ContinuousPageSurface>(workspace).Single(c => c.IsVisible && c.IsLoaded &&
                        c.DataContext is ContinuousPageItemViewModel model && model.PageNumber == i)
                    : workspace;
                var paper = (FrameworkElement)host.FindName(viewer.IsContinuousPageMode ? "SurfaceRoot" : "PageStage");
                var bounds = info.Coordinates.ToView(link.Bounds, paper.RenderSize);
                var point = new Point(i % 2 == 0 ? bounds.Left + bounds.Width / 2 : bounds.Right - 10,
                    bounds.Top + bounds.Height/2);
                if (paper.TranslatePoint(bounds.TopRight, scroll).X >= scroll.ViewportWidth)
                {
                    scroll.ScrollToHorizontalOffset(scroll.ScrollableWidth);
                    await Settle();
                }
                var at = paper.TranslatePoint(point, scroll);
                TestAssert.True(at.X > 0 && at.X < scroll.ViewportWidth && at.Y > 0 && at.Y < scroll.ViewportHeight, $"outside {mode} {at}");
                Capture(layout, $"workbook-{mode}-{i}");
                TestAssert.True(workspace.ShowLinkHint(paper, i, point));
                await AreaPointer(host, paper, "DownAsync", point);
                TestAssert.True(paper.IsMouseCaptured && viewer.CurrentPageNumber == i);
                await AreaPointer(host, paper, "Move", point + new Vector(1, 1));
                await AreaPointer(host, paper, "UpAsync", point);
                await viewer.EnsureCurrentPagePreviewLoadedAsync();
                await Settle();
                TestAssert.True(viewer.CurrentPageNumber == expected && !viewer.HasTextRange,
                    $"jump {mode} {i} -> {viewer.CurrentPageNumber}, expected {expected}");
                checks++;
            }
        }
        TestAssert.True(!viewer.HasUnsavedChanges && ReferenceEquals(viewer.ActiveRecognition, initial) &&
            ReferenceEquals(vm.ActiveRecognition, job) && FileContent.Matches(path, source) && FileContent.Matches(output, bytes));
        Console.WriteLine($"PASS WORKBOOK WPF {checks} practice and answer links, same bytes after reopen, no new OCR");
    }
}
