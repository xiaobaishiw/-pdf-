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
    private static async Task ExerciseRecall(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        vm.StartRecognition([1, 2]);
        await vm.ActiveRecognition;
        TestAssert.True(await vm.SetRememberOcrAsync(true));
        var recognition = vm.ActiveRecognition;
        var page = (await vm.ReadTextPageAsync(1))!;
        var phrase = (await vm.FindTextAsync("离线识别中文"))!;
        vm.ClearTextRange();
        StudioHighlighterTests.Draw(vm, page, phrase.Quads.Single(), reverse: true);
        StudioHighlighterTests.Draw(vm, page, phrase.Quads.Single());
        StudioReviewItemsTests.AddInk(vm, true, 343);
        StudioReviewItemsTests.AddComment(vm, "普通批注作为对照");
        TestAssert.True(await vm.FindTextAsync("Inkboard PDF") != null);
        vm.ApplyTextMark(PdfTextMarkKind.Highlight);
        vm.SelectPage(2);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        var last = (await vm.ReadTextPageAsync(2))!.Lines.First(line => line.Text.Contains("HELLO"));
        TestAssert.True(await vm.FindTextAsync(last.Text.Trim()) != null);
        vm.ApplyTextMark(PdfTextMarkKind.Underline);
        vm.SelectPage(1);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        TestAssert.True(await vm.SaveDocumentAsync());
        await vm.ActiveOcrCache;
        var before = File.ReadAllBytes(path);
        var study = layout.Study;
        var scroll = layout.Workspace.PageScrollViewer;
        Point View() => new(scroll.HorizontalOffset, scroll.VerticalOffset);
        await InvokeButton(layout, "查看重点");
        await study.ActiveNotes;
        await Settle();

        void KeyOn(Button target, Key key)
        {
            var evt = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(study)!, 0, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            target.RaiseEvent(evt);
            TestAssert.True(evt.Handled, $"missed {key}");
        }

        int checks = 0;
        void Cover(bool visible, int number, ReviewItem? shared = null)
        {
            var frame = vm.Recall ?? throw new Exception("Missing page masks.");
            var item = frame.Active;
            TestAssert.True(item.PageNumber == number && frame.Revealed != visible && vm.CurrentPageNumber == number);
            TestAssert.True(study.RevealRound.IsVisible == visible && study.RoundChoices.IsVisible != visible &&
                !study.ReviewBody.IsVisible && !study.NoteQuery.IsVisible && !study.Notes.IsVisible);
            TestAssert.True(visible ? !study.RoundQuote.Text.Contains(item.Quote) && !study.RoundDetail.Text.Contains(item.Quote)
                : study.RoundQuote.Text == item.Quote);
            var surface = Find<RecallSurface>(layout).Single(s => s.Page == number && s.IsVisible);
            TestAssert.True(!surface.IsHitTestVisible && surface.ActualWidth > 0);
            var image = new RenderTargetBitmap((int)Math.Ceiling(surface.ActualWidth), (int)Math.Ceiling(surface.ActualHeight),
                96, 96, PixelFormats.Pbgra32);
            image.Render(surface);
            var sample = new byte[4];
            foreach (var question in frame.Set.OnPage(number))
            foreach (var q in question.Mask!.Bands)
            foreach (var u in new[] { .14, .34, .67, .85 })
            foreach (var v in new[] { .24, .72 })
            {
                var mark = q.TopLeft + q.Direction * u + (q.BottomLeft - q.TopLeft) * v;
                int x = (int)(mark.X * surface.ActualWidth), y = (int)(mark.Y * surface.ActualHeight);
                image.CopyPixels(new Int32Rect(x, y, 1, 1), sample, 4, 0);
                var hidden = visible || !(ReferenceEquals(question, item) || ReferenceEquals(question, shared));
                TestAssert.True(hidden ? sample[3] >= 248 : sample[3] == 0,
                    $"opacity at {x},{y} is {sample[3]}, expected hidden={hidden}");
                checks++;
            }
        }

        foreach (var mode in new[] { PageDisplayMode.Continuous, PageDisplayMode.SinglePage })
        {
            var wide = mode == PageDisplayMode.Continuous;
            window.Width = wide ? 1270 : 910;
            window.Height = wide ? 870 : 636;
            vm.SetPageDisplayMode(mode);
            ThemeManager.Shared.SetMode(wide ? AppThemeMode.Light : AppThemeMode.Dark);
            vm.SelectPage(1);
            vm.ZoomToPageZoom(1.65);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            if (!study.IsVisible) await InvokeButton(layout, "查看重点");
            await study.ActiveNotes;
            study.NoteQuery.Text = "普通批注";
            TestAssert.True(study.Notes.Items.Count == 1 && !study.BeginRecall.IsEnabled && study.BeginRound.IsEnabled);
            study.NoteQuery.Clear();
            TestAssert.True(study.BeginRecall.IsEnabled && !study.HandoutOptions.IsVisible);
            var available = study.Notes.Items.Cast<ReviewItem>().Where(RecallSet.Eligible).ToArray();
            TestAssert.True(available.Length == 3 && available[1].Strokes == 2 && available[2].PageNumber == 2,
                string.Join(" | ", available.Select(item => item.Description)));
            scroll.ScrollToHorizontalOffset(81);
            scroll.ScrollToVerticalOffset(322);
            await Settle();
            var origin = View();
            var paperBefore = new Size(vm.CurrentPageDisplayWidth, vm.CurrentPageDisplayHeight);
            var zoom = vm.PageZoom;
            var revision = vm.ReviewRevision;
            Capture(layout, $"recall-list-{mode}");
            await InvokeButton(study, "遮字自测");
            await Settle();
            TestAssert.True(study.RoundIndex.Text == "1 / 3" && vm.Recall?.Active.Quote == "Inkboard PDF");
            Cover(true, 1);
            Capture(layout, $"recall-first-{mode}");
            KeyOn(study.RevealRound, Key.D1);
            TestAssert.True(study.RoundProgress.Value == 0 && !study.BackRound.IsEnabled);
            var frozen = View();
            KeyOn(study.RevealRound, Key.Space);
            await Settle();
            Cover(false, 1);
            TestAssert.True((View() - frozen).Length < 1, "Reveal must not scroll.");
            Capture(layout, $"recall-first-answer-{mode}");
            // Duplicate annotations (e.g. an underline and a highlight on the
            // same phrase) must not leave one another visible on reveal.
            var revealed = vm.Recall!;
            var duplicate = revealed.Active with { Label = "下划线" };
            var doubled = new RecallSet(revealed.Set.Questions.Append(duplicate));
            vm.DisplayRecall(revealed with { Set = doubled });
            await Settle();
            Cover(false, 1, duplicate);
            vm.DisplayRecall(revealed);
            KeyOn(study.LocateRound, Key.D2);
            await Settle();
            TestAssert.True(vm.Recall!.Active.Quote == phrase.Text);
            Cover(true, 1);
            vm.ZoomToPageZoom(2.25);
            await Settle();
            await InvokeButton(study, "定位原文");
            Cover(true, 1);
            Capture(layout, $"recall-chinese-{mode}");
            await InvokeButton(study, "揭晓原文");
            Cover(false, 1);
            TestAssert.True(study.RoundDetail.Text.Contains("荧光笔"));
            Capture(layout, $"recall-chinese-answer-{mode}");
            await InvokeButton(study, "再看");
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            Cover(true, 2);
            Capture(layout, $"recall-second-page-{mode}");
            KeyOn(study.RevealRound, Key.Back);
            await Settle();
            Cover(true, 1);
            TestAssert.True(study.RoundIndex.Text == "2 / 3" && !study.ReviewFlags!.Contains(vm.Recall!.Active));
            await InvokeButton(study, "揭晓原文");
            await InvokeButton(study, "再看");
            await InvokeButton(study, "揭晓原文");
            Cover(false, 2);
            await InvokeButton(study, "记住了");
            TestAssert.True(vm.Recall == null && study.RepeatRound.IsVisible);
            await InvokeButton(study, "只看待复习重点");
            await Settle();
            Cover(true, 1);
            TestAssert.True(study.RoundIndex.Text == "1 / 1" && vm.Recall!.Active.Quote == phrase.Text);
            await InvokeButton(study, "揭晓原文");
            await InvokeButton(study, "记住了");
            await InvokeButton(study, "回到起点");
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            var error = (View() - origin).Length;
            TestAssert.True(vm.Recall == null && study.ReviewBody.IsVisible && vm.ReviewRevision == revision &&
                Math.Abs(vm.PageZoom - zoom) < .001 && error < 3 && !vm.HasUnsavedChanges, $"return {error:F2}");
            var paperAfter = new Size(vm.CurrentPageDisplayWidth, vm.CurrentPageDisplayHeight);
            TestAssert.True(Math.Abs(paperBefore.Height - paperAfter.Height) < 1 &&
                Math.Abs(paperBefore.Width - paperAfter.Width) < 1, $"Return changed page fit {paperBefore} -> {paperAfter}");
            Console.WriteLine($"PASS FIT WPF {mode} 600x800 via 520x96, {paperBefore} -> {paperAfter}, scroll delta {error:F2}");
            Console.WriteLine($"PASS RECALL WPF {mode} filtered, native, OCR, two markers, both zooms, overlapping annotations, no answer before reveal, back, retry, return={error:F2}");
        }

        study.NoteQuery.Text = "离线识别";
        await InvokeButton(study, "遮字自测");
        TestAssert.True(study.RoundIndex.Text == "1 / 1");
        Cover(true, 1);
        StudioReviewItemsTests.AddInk(vm, y: 372);
        await study.ActiveNotes;
        await Settle();
        Cover(true, 1);
        TestAssert.True(vm.Undo());
        await study.ActiveNotes;
        await Settle();
        Cover(true, 1);
        TestAssert.True(!vm.HasUnsavedChanges);
        KeyOn(study.RevealRound, Key.Escape);
        await Settle();
        TestAssert.True(vm.Recall == null && study.ReviewBody.IsVisible);
        study.NoteQuery.Clear();
        await InvokeButton(study, "开始复习");
        TestAssert.True(vm.Recall == null && !study.RevealRound.IsVisible && study.RoundChoices.IsVisible);
        await InvokeButton(study,"返回列表");
        await InvokeButton(study, "遮字自测");
        study.Close();
        TestAssert.True(vm.Recall == null);
        TestAssert.Same(recognition, vm.ActiveRecognition);
        TestAssert.True(FileContent.Matches(path, before));
        Console.WriteLine($"PASS RECALL WPF opacity points={checks}, writing, undo, Esc, ordinary review, close, PDF unchanged, no new OCR");
    }
}
