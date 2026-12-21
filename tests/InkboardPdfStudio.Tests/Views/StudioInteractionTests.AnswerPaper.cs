using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseAnswerPaper(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        var before = File.ReadAllBytes(path);
        var output = Path.ChangeExtension(path, "a4.pdf");
        var study = layout.Study;
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        vm.StartRecognition([1,2]);
        await vm.ActiveRecognition;
        var job = vm.ActiveRecognition;
        TestAssert.True(await vm.FindTextAsync("Inkboard PDF") != null);
        vm.ApplyTextMark(PdfTextMarkKind.Highlight);
        vm.ClearTextRange();
        vm.SelectPage(2);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        var line = (await vm.ReadTextPageAsync(2))!.Lines.First(row => row.Text.Contains("HELLO"));
        TestAssert.True(await vm.FindTextAsync(line.Text.Trim()) != null);
        vm.ApplyTextMark(PdfTextMarkKind.Underline);
        vm.ClearTextRange();
        await InvokeButton(layout, "查看重点");
        await study.ActiveNotes;
        await Settle();
        await InvokeButton(study, "导出复习讲义");
        study.ExerciseMode.IsChecked = true;
        await Settle();
        TestAssert.True(study.RuledPaper.IsVisible && study.RuledPaper.IsChecked == false);
        window.Width = 920;
        window.Height = 640;
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        study.RuledPaper.IsChecked = true;
        await Settle();
        TestAssert.True(study.ExerciseHint.Text.Contains("手写") && study.CreateExercises.Content.ToString()!.Contains("A4"));
        Capture(layout, "paper-options");
        var attempts = 0;
        vm.ShowExportDialog = d =>
        {
            TestAssert.True(d.Title.Contains("A4 作答纸") && d.FileName.EndsWith("A4 作答纸.pdf"));
            d.FileName = output;
            if (attempts++ == 0) study.RuledPaper.IsChecked = false;
            return true;
        };
        await InvokeButton(study, "导出 A4 作答纸");
        TestAssert.True(!await study.ActiveReviewExport && !File.Exists(output));
        study.RuledPaper.IsChecked = true;
        await InvokeButton(study, "导出 A4 作答纸");
        TestAssert.True(await study.ActiveReviewExport && File.Exists(output), vm.RecognitionMessage);
        await Settle();
        await InvokeButton(study, "导出复习讲义");
        study.ExerciseMode.IsChecked = true;
        TestAssert.True(study.RuledPaper.IsChecked == false && study.CreateExercises.Content.ToString() == "导出练习册…");
        TestAssert.True(study.OnlyQuestions.IsVisible && study.OnlyQuestions.IsChecked == false);
        var paired = File.ReadAllBytes(output);
        var soloPath = Path.ChangeExtension(path, "questions.pdf");
        File.Copy(output,soloPath);
        var calls = 0;
        vm.ShowExportDialog = d =>
        {
            TestAssert.True(d.Title.Contains("不附原文页") && d.FileName.EndsWith("题页.pdf"));
            d.FileName = soloPath;
            if (calls++ == 0) study.OnlyQuestions.IsChecked = false;
            return true;
        };
        study.OnlyQuestions.IsChecked = true;
        await Settle();
        await InvokeButton(study, "导出题页");
        TestAssert.True(!await study.ActiveReviewExport && FileContent.Matches(soloPath,paired));
        TestAssert.True(vm.RecognitionMessage.Contains("导出选项已更改"), vm.RecognitionMessage);
        foreach (bool ruled in new[] { true, false })
        {
            study.OnlyQuestions.IsChecked = true;
            study.RuledPaper.IsChecked = ruled;
            await Settle();
            TestAssert.True(study.ExerciseHeader.Text.Contains("2 页练习") &&
                study.ExerciseHeader.Text.Contains("不附原文页") && study.ExerciseHint.Text.Contains("未遮挡"));
            Capture(layout, ruled ? "questions-dark" : "questions-light");
            await InvokeButton(study, ruled ? "导出 A4 题页" : "导出题页");
            TestAssert.True(await study.ActiveReviewExport,vm.RecognitionMessage);
            await Settle();
            TestAssert.True(vm.RecognitionMessage.Contains(ruled ? "A4 题页" : "练习题页") &&
                vm.RecognitionMessage.Contains("共 2 页 · 不附原文页"), vm.RecognitionMessage);
            var questions = CommercialPdfEngine.OpenSnapshot(soloPath, File.ReadAllBytes(soloPath));
            TestAssert.True(questions.PageCount == 2 && questions.PageLayouts.All(p => p.Links.Length == 0));
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } soloDir)
                File.Copy(soloPath, Path.Combine(soloDir,ruled ? "questions-wpf-a4.pdf" : "questions-wpf.pdf"),true);
            ThemeManager.Shared.SetMode(AppThemeMode.Light);
            await InvokeButton(study, "导出复习讲义");
            study.ExerciseMode.IsChecked = true;
            await Settle();
            TestAssert.True(study.OnlyQuestions.IsChecked == false && study.RuledPaper.IsChecked == false);
        }
        TestAssert.True(FileContent.Matches(output,paired) && calls == 3);
        Console.WriteLine("PASS QUESTIONS WPF reject option change, two regular and two A4 pages, no broken links, reset, no source changes");
        await InvokeButton(study, "收起讲义选项");
        var origin = vm.CurrentPageNumber;
        await InvokeButton(study, "按页码筛选重点");
        TestAssert.True(study.ReviewPageQuery.IsVisible && study.ReviewPageQuery.Text == origin.ToString());
        TestAssert.Equal(1, study.Notes.Items.Count);
        foreach (var bad in new[] { "", "0", "1,3", "2-1", "1-" })
        {
            study.ReviewPageQuery.Text = bad;
            TestAssert.True(!study.ReviewActions.IsEnabled && !study.BeginRecall.IsEnabled &&
                !study.HandoutButton.IsEnabled && !study.ExportNotes.IsEnabled && study.Notes.Items.Count == 0);
            TestAssert.True(study.ReviewHint.Text.Contains("1 至 2"), study.ReviewHint.Text);
        }
        await Settle();
        Capture(layout, "review-pages-invalid");
        await InvokeButton(study, "清除页码筛选");
        // Two new text marks plus the original page-one ink and highlight.
        TestAssert.Equal(4, study.Notes.Items.Count);
        TestAssert.True(study.Notes.Items.Cast<ReviewItem>().Select(x => x.PageNumber)
            .SequenceEqual(new[] { 1, 1, 1, 2 }));
        await InvokeButton(study, "按页码筛选重点");
        study.ReviewPageQuery.Text = "１至２、２";
        // Two new text marks plus the original page-one ink and highlight.
        TestAssert.Equal(4, study.Notes.Items.Count);
        TestAssert.True(study.Notes.Items.Cast<ReviewItem>().Select(x => x.PageNumber)
            .SequenceEqual(new[] { 1, 1, 1, 2 }));
        study.NoteQuery.Text = "hello";
        TestAssert.Equal(1, study.Notes.Items.Count);
        study.ReviewPageQuery.Text = "1";
        TestAssert.Equal(0, study.Notes.Items.Count);
        study.ReviewPageQuery.Text = "２，2";
        TestAssert.Equal(1, study.Notes.Items.Count);
        await InvokeButton(study, "清除页码筛选");
        TestAssert.True(study.NoteQuery.Text == "hello" && study.Notes.Items.Count == 1);
        study.NoteQuery.Clear();
        await InvokeButton(study, "按页码筛选重点");
        study.ReviewPageQuery.Text = "1-2";
        await InvokeButton(study, "填入当前页");
        TestAssert.True(study.ReviewPageQuery.Text == origin.ToString() && study.Notes.Items.Count == 1);
        study.ReviewPageQuery.Text = "2";
        TestAssert.Equal(origin, vm.CurrentPageNumber);
        var md = Path.ChangeExtension(path, "filtered.md");
        vm.ShowExportDialog = d => { d.FileName = md; return true; };
        await InvokeButton(study, "导出重点摘录");
        TestAssert.True(await study.ActiveReviewExport, vm.RecognitionMessage);
        var rows = File.ReadAllText(md);
        TestAssert.True(rows.Contains("当前筛选 · 1 页 · 1 条") && rows.Contains("## 第 2 页") &&
            rows.Contains("HELLO") && !rows.Contains("## 第 1 页"), rows);
        await Settle();
        Capture(layout, "review-pages-light");
        await InvokeButton(study, "导出复习讲义");
        study.ExerciseMode.IsChecked = true;
        study.OnlyQuestions.IsChecked = true;
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        await Settle();
        TestAssert.True(study.HandoutPages.Text.Contains("原第 2 页") && study.ExerciseHeader.Text.Contains("1 页练习"));
        Capture(layout, "review-pages-dark");
        string Heights() => $"list={study.Notes.ActualHeight}, scroll={study.HandoutScroll.ScrollableHeight}, viewport={study.HandoutScroll.ViewportHeight}, options={study.HandoutOptions.ActualHeight}";
        TestAssert.True(study.Notes.ActualHeight > 50 && study.HandoutScroll.ScrollableHeight < 1, Heights());
        study.RuledPaper.IsChecked = true;
        foreach (string invalid in new[] { "", "2-", "0" })
        {
            study.ReviewPageQuery.Text = invalid;
            TestAssert.True(study.HandoutOptions.IsVisible && !study.CreateExercises.IsEnabled &&
                !study.CreateHandout.IsEnabled && !study.BeginRound.IsEnabled && !study.ExportNotes.IsEnabled);
            TestAssert.True(study.ExerciseHeader.Text.Contains("没有匹配") && study.ExerciseHint.Text.Contains("保留"));
        }
        study.ReviewPageQuery.Text = "2";
        TestAssert.True(study.OnlyQuestions.IsChecked == true && study.RuledPaper.IsChecked == true &&
            study.CreateExercises.IsEnabled && study.CreateExercises.Content.ToString()!.Contains("A4 题页"));
        window.Height = 528;
        await Settle();
        TestAssert.True(study.HandoutScroll.ScrollableHeight > 0 && study.HandoutScroll.ViewportHeight > 45, Heights());
        study.HandoutScroll.ScrollToBottom();
        await Settle();
        var target = study.CreateExercises.TranslatePoint(new Point(10, study.CreateExercises.ActualHeight - 1), layout);
        TestAssert.True(target.Y <= layout.ActualHeight && target.Y > 0 &&
            study.HandoutScroll.VerticalOffset >= study.HandoutScroll.ScrollableHeight - 1, target.ToString());
        Capture(layout, "review-pages-short");
        window.Height = 640;
        study.RuledPaper.IsChecked = false;
        await Settle();
        TestAssert.True(study.HandoutScroll.VerticalOffset < 1);
        Console.WriteLine("PASS REVIEW PAGES WPF paused empty range, preserved A4 and question format, short window scroll");
        var selectedOutput = Path.ChangeExtension(path, "filtered.pdf");
        File.Copy(soloPath, selectedOutput);
        var twoPages = File.ReadAllBytes(soloPath);
        var scopeAttempts = 0;
        vm.ShowExportDialog = d =>
        {
            TestAssert.True(d.Title.Contains("共 1 页"));
            d.FileName = selectedOutput;
            if (scopeAttempts++ == 0) study.ReviewPageQuery.Text = "1";
            return true;
        };
        await InvokeButton(study, "导出题页");
        TestAssert.True(!await study.ActiveReviewExport && FileContent.Matches(selectedOutput, twoPages));
        TestAssert.True(vm.RecognitionMessage.Contains("重点已更新"), vm.RecognitionMessage);
        TestAssert.True(study.HandoutPages.Text.Contains("原第 1 页"));
        study.ReviewPageQuery.Text = "２，2";
        await Settle();
        await InvokeButton(study, "导出题页");
        TestAssert.True(await study.ActiveReviewExport && scopeAttempts == 2, vm.RecognitionMessage);
        await Settle();
        var selectedBook = CommercialPdfEngine.OpenSnapshot(selectedOutput, File.ReadAllBytes(selectedOutput));
        TestAssert.True(selectedBook.PageCount == 1 && selectedBook.PageLayouts.Single().Links.Length == 0);
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } filteredDir)
        {
            File.Copy(selectedOutput, Path.Combine(filteredDir, "questions-filtered.pdf"), true);
            File.Copy(md, Path.Combine(filteredDir, "questions-filtered.md"), true);
        }
        TestAssert.Equal(origin, vm.CurrentPageNumber);
        study.Close();
        TestAssert.True(study.ReviewPageBar.Visibility == Visibility.Collapsed && study.ReviewPageQuery.Text == "");
        Console.WriteLine("PASS REVIEW PAGES WPF current, clear, keyword, invalid, ranges, exact MD and PDF, nested picker, no jump, close reset");
        TestAssert.True(FileContent.Matches(path,before) && vm.HasUnsavedChanges && ReferenceEquals(job,vm.ActiveRecognition));
        Console.WriteLine("PASS PAPER WPF choose A4, reject change in dialog, original untouched, no extra OCR");
        void Keep(string label)
        {
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } dir)
                File.Copy(output, Path.Combine(dir, "a4-" + label + ".pdf"), true);
        }
        void CheckLinks()
        {
            var book = CommercialPdfEngine.OpenSnapshot(output, File.ReadAllBytes(output));
            TestAssert.True(book.PageCount == 4);
            for (var i = 0; i < 4; i++)
                TestAssert.True(book.PageLayouts[i].Links.Single().Target.Page == (i + 2) % 4 + 1);
        }
        Keep("before");
        CheckLinks();
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        var library = new DocumentLibraryService(output + ".library", output + ".meta");
        var recent = new RecentDocumentsService(output + ".recent", []);
        var first = new EditorViewModel();
        first.SetRecentDocumentsService(recent);
        var shell = new MainWindowViewModel(new HomeViewModel(recentDocumentsService: recent, libraryService: library),
            first, sessionStore: new DocumentSessionStore(output + ".session"));
        var desktop = new MainWindow(shell, new WindowPlacementStore(output + ".placement"))
        {
            Left = -18000, Top = -18000, Width = 1260, Height = 928, ShowInTaskbar = false,
            ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual
        };
        try
        {
            desktop.Show();
            async Task<EditorViewModel> Open()
            {
                await shell.OpenExternalFilesAsync([output]);
                await WaitUntil(() => shell.ActiveTab != null && Find<EditorLayout>(desktop).Any(e => e.IsVisible), "open practice");
                layout = Find<EditorLayout>(desktop).Single(e => e.IsVisible);
                var editor = shell.ActiveTab!.Editor;
                TestAssert.Same(editor, layout.DataContext);
                editor.SetPageDisplayMode(PageDisplayMode.SinglePage);
                editor.SelectTool(EditorToolKind.Select);
                editor.SelectedRibbonTab = EditorRibbonTab.Start;
                await editor.EnsureCurrentPagePreviewLoadedAsync();
                await editor.ActiveOcrCache;
                await editor.ActiveVersions;
                await Settle();
                return editor;
            }
            var writer = await Open();
            var noJob = writer.ActiveRecognition;
            foreach (var number in new[] { 1, 4 })
            {
                writer.SelectPage(number);
                await writer.EnsureCurrentPagePreviewLoadedAsync();
                await Settle();
                TestAssert.Equal(0, writer.CurrentPageInkStrokes.Count);
                var y = writer.CurrentPageLayoutHeight * .925;
                StudioReviewItemsTests.AddInk(writer, y: y);
                TestAssert.Equal(1, writer.CurrentPageInkStrokes.Count);
                await InvokeButton(layout, "撤回");
                TestAssert.Equal(0, writer.CurrentPageInkStrokes.Count);
                await InvokeButton(layout, "重做");
                TestAssert.Equal(1, writer.CurrentPageInkStrokes.Count);
                await Settle();
                Capture(layout, "paper-notes-" + number);
            }
            await InvokeButton(layout, "保存");
            await WaitUntil(() => !shell.SaveActiveDocumentCommand.IsExecuting && !writer.IsSaving, "save written A4 paper");
            TestAssert.True(!writer.HasUnsavedChanges && ReferenceEquals(writer.ActiveRecognition, noJob));
            Keep("notes");
            CheckLinks();
            var saved = File.ReadAllBytes(output);
            shell.CloseTab(shell.ActiveTab);
            TestAssert.Equal(0, shell.DocumentTabs.Count);
            var reader = await Open();
            for (int n = 1; n <= 4; n++)
            {
                reader.SelectPage(n);
                await reader.EnsureCurrentPagePreviewLoadedAsync();
                await Settle();
                TestAssert.Equal(n is 1 or 4 ? 1 : 0, reader.CurrentPageInkStrokes.Count);
                if (n == 4) Capture(layout, "paper-reopened");
            }
            TestAssert.True(FileContent.Matches(path, before) && vm.HasUnsavedChanges && !reader.HasUnsavedChanges);
            TestAssert.True(FileContent.Matches(output, saved));
            Console.WriteLine("PASS PAPER WPF two pen strokes on practice and correction, ribbon undo, redo, save, reopen, 4 links retained, four page counts 1 0 0 1");
        }
        finally
        {
            desktop.DataContext = null;
            desktop.Close();
            foreach (var tab in shell.DocumentTabs) tab.Dispose();
        }
    }
}
