using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    // Opt-in acceptance case. No path, document text, images or output PDF
    // leave the isolated test directory. Open a distinct copy for every run.
    private static async Task ExerciseReference(EditorViewModel vm, string folder)
    {
        var reference = Environment.GetEnvironmentVariable("INKBOARD_TEST_PDF")!;
        var pageNo = int.Parse(Environment.GetEnvironmentVariable("INKBOARD_TEST_PAGE")!,CultureInfo.InvariantCulture);
        var hit = Point.Parse(Environment.GetEnvironmentVariable("INKBOARD_TEST_AT")!);
        var destination = Point.Parse(Environment.GetEnvironmentVariable("INKBOARD_TEST_TO")!);
        bool scan = Environment.GetEnvironmentVariable("INKBOARD_TEST_OCR")=="1";
        bool history = Environment.GetEnvironmentVariable("INKBOARD_TEST_HISTORY")=="1";
        bool pair = Environment.GetEnvironmentVariable("INKBOARD_TEST_PAIR")=="1";
        AppContext.SetData("Inkboard.VersionsPath",Path.Combine(folder,"checkpoints"));
        AppContext.SetData("Inkboard.OcrCachePath",Path.Combine(folder,"recognition"));
        var file = Path.Combine(folder, "reference-copy.pdf");
        static string Hash(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        var hash = Hash(reference);
        File.Copy(reference, file, overwrite:false);
        var library = new DocumentLibraryService(file+".library",file+".metadata");
        var recent = new RecentDocumentsService(file+".recent",[]);
        vm.SetRecentDocumentsService(recent);
        var shell = new MainWindowViewModel(new HomeViewModel(recentDocumentsService:recent,libraryService:library),vm,
            sessionStore:new DocumentSessionStore(file+".session"));
        var window = new MainWindow(shell,new WindowPlacementStore(file+".placement"))
        {
            Left=-18000, Top=-18000, Width=1340, Height=932, ShowInTaskbar=false,
            ShowActivated=false, WindowStartupLocation=WindowStartupLocation.Manual
        };
        try
        {
            window.Show();
            async Task<EditorLayout> Open()
            {
                await shell.OpenExternalFilesAsync([file]);
                await WaitUntil(()=>shell.ActiveTab!=null && Find<EditorLayout>(window).Any(e=>e.IsVisible),"desktop open");
                vm = shell.ActiveTab!.Editor;
                vm.SetPageDisplayMode(PageDisplayMode.SinglePage);
                vm.SelectPage(pageNo);
                vm.SelectTool(EditorToolKind.Select);
                vm.SelectedRibbonTab=EditorRibbonTab.Start;
                await vm.EnsureCurrentPagePreviewLoadedAsync();
                await vm.ActiveOcrCache;
                await vm.ActiveVersions;
                await Settle();
                TestAssert.Equal(pageNo,vm.CurrentPageNumber);
                return Find<EditorLayout>(window).Single(e=>e.IsVisible);
            }
            var layout = await Open();
            var watch = Stopwatch.StartNew();
            if (scan)
            {
                await InvokeButton(layout,"识别文字");
                await vm.ActiveRecognition;
            }
            var index = (await vm.ReadTextPageAsync(pageNo))!;
            var row = index.Lines.Single(l=>l.HasOcr==scan && l.Bounds.Contains(hit));
            var selection = row.Atoms.ToArray();
            if (scan)
            {
                var at = Array.FindIndex(selection,a=>a.Quad.Contains(hit));
                TestAssert.True(at>=0 && !selection[at].IsSpace,"Word location is ambiguous");
                while (at>0 && !selection[at-1].IsSpace) at--;
                selection=selection.Skip(at).TakeWhile(a=>!a.IsSpace).ToArray();
            }
            var selected = new TextLine(selection);
            var fragment = scan ? ScanTextFragment.Create(row,selection) : null;
            var neighbours = fragment?.Remaining() ?? [];
            bool edge = Environment.GetEnvironmentVariable("INKBOARD_TEST_EDGE") == "1";
            var preserved = index.Lines.Where(l => l.HasOcr && l != row).ToArray();
            void CheckOtherLabels(PageTextIndex page, bool original)
            {
                if (!edge) return;
                var read = page.Lines.Where(l => l.HasOcr).ToArray();
                TestAssert.Equal(preserved.Length + (original ? 1 : 0), read.Length, "Unexpected OCR fragment");
                foreach (var line in preserved)
                    TestAssert.Equal(1, read.Count(r => r.Bounds == line.Bounds && r.Text == line.Text), "Changed OCR neighbour");
            }
            Console.WriteLine($"DESKTOP page={pageNo} OCR={scan} index ready {watch.ElapsedMilliseconds}ms, rows={index.Lines.Count}, selected={selection.Length} chars");
            if (history)
            {
                if (scan) TestAssert.True(await vm.SetRememberOcrAsync(true),vm.OcrCacheHint);
                TestAssert.True(await vm.SetLocalVersionsAsync(true),vm.VersionMessage);
            }
            var host = layout.Workspace;
            var stage = (FrameworkElement)host.FindName("PageStage");
            var first = index.Space.ToView(selection[0].Quad.Center,stage.RenderSize);
            var last = index.Space.ToView(selection[^1].Quad.Center,stage.RenderSize);
            if (scan)
            {
                await AreaPointer(host,stage,"DownAsync",first);
                await AreaPointer(host,stage,"Move",last);
                await AreaPointer(host,stage,"UpAsync",last);
            }
            else
            {
                TestAssert.True(await vm.HasTextAtAsync(new Rect(first.X-8,first.Y-8,16,16),stage.RenderSize));
                await vm.SelectTextAsync(pageNo,first,last,stage.RenderSize);
            }
            await Settle();
            // PDF producers often add a trailing positioning space. The reader
            // trims boundary whitespace when the visible line is selected.
            TestAssert.True(vm.SelectedText==selected.Text.Trim(), "Selected a different text range");
            var recognition = vm.ActiveRecognition;
            var companion = pair ? index.Lines.Single(l=>l!=row && l.HasOcr && l.Text==row.Text &&
                Math.Abs(l.Bounds.Y-row.Bounds.Y)<7 && Math.Abs(l.Bounds.X-row.Bounds.X)<42) : null;
            if (pair || edge)
            {
                if (pair) TestAssert.True(selected.Text=="ALU" && companion!.Text=="ALU");
                await InvokeButton(Find<TextActionBar>(layout).Single(b=>b.IsVisible),"校对");
                var proof=layout.Proof;
                await proof.Pending;
                await InvokeButton(proof,"分离预览");
                await proof.Inspection;
                await Settle();
                TestAssert.True(proof.PaperButton.IsVisible && proof.Layer.Source!=null,proof.Status.Text);
                await InvokeButton(proof,"查看底图");
                await InvokeButton(proof,"返回原图");
                await InvokeButton(proof,"确认识别无误");
                await vm.ActiveOcrCache;
                await Settle();
                TestAssert.Equal(selected.Text.Trim(),vm.SelectedText);
                Console.WriteLine(edge
                    ? "DESKTOP detached label selected, separation layer, paper preview and confirmed"
                    : "DESKTOP twin labels selected, separation layer, background inspection and confirmed without changing source");
            }
            await InvokeButton(Find<TextActionBar>(layout).Single(b=>b.IsVisible),scan?"转为文本框":"编辑文字");
            await vm.ActiveEditLoad;
            await Settle();
            TestAssert.True(vm.IsScanDraft==scan && vm.BoxDraft!=null,vm.RecognitionMessage);
            var edit = Find<PdfEditSurface>(layout).Single(s=>s.IsVisible);
            var bar = Find<PdfEditBar>(layout).Single(b=>b.IsVisible);
            var input = Find<RichTextBox>(edit).Single(r=>r.IsVisible);
            TestAssert.True(input.Selection.Text.Trim()==selected.Text.Trim(),"Inline caret selection");
            var initial = vm.BoxDraft!.Text;
            const string label = "Q7k";
            var replacement = initial.Remove(vm.InitialCharacter, vm.InitialLength).Insert(vm.InitialCharacter, label);
            TestAssert.True(replacement.Trim()==label, "Wrong initial selection offsets");
            var rotation = vm.BoxDraft!.Rotation;
            var composition = new TextCompositionEventArgs(Keyboard.PrimaryDevice,
                new TextComposition(InputManager.Current,input,label)) { RoutedEvent = TextCompositionManager.PreviewTextInputEvent };
            input.RaiseEvent(composition);
            if (!composition.Handled)
            {
                composition.RoutedEvent=TextCompositionManager.TextInputEvent;
                input.RaiseEvent(composition);
            }
            await Settle();
            TestAssert.True(vm.BoxDraft?.Text==replacement, "Replacement was not applied to the chosen block");
            // This case checks a free drag. Shift enables alignment guides
            // for a single object and is covered separately in StudioObjectTests.
            await WaitUntil(() => !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), "free drag without alignment");
            var before = vm.DraftBounds;
            var move = index.Space.ToView(destination,edit.RenderSize)-index.Space.ToView(before.TopLeft,edit.RenderSize);
            DragHandle(edit,"MoveBlock",move);
            await Settle();
            var after = vm.DraftBounds;
            Console.WriteLine($"DESKTOP free drag target={destination} actual={after.TopLeft} error={(after.TopLeft-destination).Length:F4}pt");
            TestAssert.True((after.TopLeft-destination).Length < .35,$"Unexpected destination {after}");
            await InvokeButton(bar,"撤回编辑");
            TestAssert.True(vm.DraftBounds==before && vm.BoxDraft?.Text==replacement);
            await InvokeButton(bar,"撤回编辑");
            TestAssert.True(vm.BoxDraft?.Text==initial);
            await InvokeButton(bar,"重做编辑");
            await InvokeButton(bar,"重做编辑");
            TestAssert.True(vm.DraftBounds==after && vm.BoxDraft?.Text==replacement);
            watch.Restart();
            await InvokeButton(bar,"对照");
            var review=layout.Comparison;
            await WaitUntil(()=>review.IsVisible && !review.Busy.IsIndeterminate,"rendering comparison");
            TestAssert.True(review.Commit.IsEnabled, review.Explanation.Text);
            Console.WriteLine($"DESKTOP pair ready {watch.ElapsedMilliseconds}ms, rotation {rotation:F2}");
            await InvokeButton(review,"定位原处");
            var location = review.Before.RenderTransform.Value;
            await InvokeButton(review,"定位新处");
            TestAssert.True(location != review.After.RenderTransform.Value);
            await InvokeButton(review,"应用修改");
            await vm.ContentPreview;
            await vm.ActiveEditLoad;
            await InvokeButton(bar,"完成编辑");
            vm.SelectedRibbonTab=EditorRibbonTab.Start;
            await Settle();
            async Task CheckDraft(bool original)
            {
                await vm.ContentPreview;
                var page=(await vm.ReadTextPageAsync(pageNo))!;
                var hasLabel = page.Lines.Any(l=>!l.HasOcr && l.Text.Trim()==label && l.Bounds.IntersectsWith(after));
                TestAssert.True(hasLabel!=original);
                CheckOtherLabels(page, original);
                if (original) TestAssert.True(page.Lines.Any(l=>l.Bounds==row.Bounds && l.Text==row.Text));
                else foreach (var neighbour in neighbours)
                    TestAssert.True(page.Lines.Any(l=>l.Text==neighbour.Text && l.Bounds==neighbour.Bounds),"A retained neighbour was lost");
            }
            await CheckDraft(false);
            await InvokeButton(layout,"撤回");
            await CheckDraft(true);
            await InvokeButton(layout,"重做");
            await CheckDraft(false);
            TestAssert.Same(recognition,vm.ActiveRecognition);
            TestAssert.Equal(hash,Hash(file));
            string? draftDigest = null;
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_PREPARE") == "1")
            {
                TestAssert.True(history && vm.HasUnsavedChanges && vm.Versions?.Recovery == null);
                await WaitUntil(() => vm.SavePreparationReady, "preparing edited PDF");
                await WaitUntil(() => vm.VersionPreparationReady, "preparing history without writing a version");
                TestAssert.True(vm.Versions?.Saved.Length == 1 && vm.Versions.Recovery == null);
                Console.WriteLine("PASS IDLE WPF prepared memory, no new saved or recovery point before user action");
                TestAssert.Equal(hash, Hash(file));
                TestAssert.True(vm.HasUnsavedChanges && vm.Versions?.Recovery == null && !vm.IsSaving);
                TestAssert.True(await vm.SaveRecoveryPointAsync(), vm.VersionMessage);
                draftDigest = vm.Versions!.Recovery!.Digest;
                TestAssert.Equal(hash, Hash(file));
                TestAssert.True(draftDigest != hash && vm.HasUnsavedChanges && vm.SavePreparationReady);
            }
            // Observe the real workspace on the UI dispatcher. Save calls,
            // phase changes and file I/O are never delayed by a test gate here.
            // A short phase can fall between samples. Never infer its duration.
            var toast = layout.SaveToast;
            var frames = new List<object>();
            var samples = 0;
            long firstBusy = -1, endBusy = -1, firstDetail = -1, previous = -1, maxInterval = 0;
            var previousView = "";
            void Observe()
            {
                if (!vm.IsSaving) return;
                var now = watch.ElapsedMilliseconds;
                var progress = vm.SaveProgress;
                var busy = toast.IsVisible && toast.Card.Opacity >= .5 && toast.Busy.Opacity >= .5;
                var timed = busy && toast.TimePanel.IsVisible && toast.TimePanel.Opacity >= .5;
                var label = busy ? toast.BusyLabel.Text : "";
                if (previous >= 0) maxInterval = Math.Max(maxInterval, now - previous);
                if (timed && firstDetail < 0) firstDetail = now;
                previous = now;
                samples++;
                var view = $"{progress.Step}/{label}/{timed}";
                if (view == previousView) return;
                previousView = view;
                frames.Add(new { ms = now, elapsed = (long)progress.Duration.TotalMilliseconds,
                    step = progress.Step.ToString(), label, clock = timed, width = Math.Round(toast.Card.ActualWidth, 1) });
            }
            void BusyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
            {
                if (e.PropertyName != nameof(EditorViewModel.IsSaving)) return;
                if (vm.IsSaving)
                {
                    firstBusy = watch.ElapsedMilliseconds;
                    Observe();
                }
                else endBusy = watch.ElapsedMilliseconds;
            }
            var probe = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
                { Interval = TimeSpan.FromMilliseconds(50) };
            probe.Tick += (_, _) => Observe();
            vm.PropertyChanged += BusyChanged;
            watch.Restart();
            probe.Start();
            try
            {
                await InvokeButton(layout,"保存");
                await WaitUntil(()=>!shell.SaveActiveDocumentCommand.IsExecuting && !vm.IsSaving,"saving desktop copy");
            }
            finally
            {
                probe.Stop();
                vm.PropertyChanged -= BusyChanged;
            }
            TestAssert.True(samples > 0 && firstBusy >= 0 && endBusy >= firstBusy &&
                vm.SaveProgress.Duration == TimeSpan.Zero && ReferenceEquals(toast.DataContext, vm));
            Console.WriteLine("SAVE-VIEW " + System.Text.Json.JsonSerializer.Serialize(
                new { firstBusy, endBusy, firstDetail, maxInterval, samples, frames }));
            TestAssert.True(!vm.HasUnsavedChanges && Hash(file)!=hash);
            Console.WriteLine($"DESKTOP save button and settling {watch.ElapsedMilliseconds}ms");
            if (draftDigest != null)
            {
                TestAssert.Equal(draftDigest, Hash(file));
                TestAssert.True(!vm.SavePreparationReady && vm.Versions?.Recovery == null &&
                    vm.Versions?.Head.Digest == draftDigest && vm.Versions.Saved.Length == 2);
                Console.WriteLine("PASS PREPARE WPF ready before save, disk unchanged, explicit draft, saved bytes and local head identical");
            }
            if (int.TryParse(Environment.GetEnvironmentVariable("INKBOARD_TEST_NOTES_AFTER_EDIT"), out var rounds))
            {
                await ExerciseNotesAfterEdit(shell, layout, Open, file, history, rounds,
                    content => content.Lines.Any(l => !l.HasOcr && l.Text.Trim() == label && l.Bounds.IntersectsWith(after)));
                return;
            }
            shell.CloseTab(shell.ActiveTab);
            TestAssert.True(shell.DocumentTabs.Count==0);
            var saved = Hash(file);
            if (edge)
            {
                // Compare the actual re-openable content streams. Annotation
                // replay and OCR text retention are tested independently.
                var original = await File.ReadAllBytesAsync(reference);
                var written = await File.ReadAllBytesAsync(file);
                int w = (int)Math.Round(index.Space.Size.Width * 2);
                int h = (int)Math.Round(index.Space.Size.Height * 2);
                var oldImage = await Services.Documents.StudioSeparationTests.Raster(original, pageNo, w, h);
                var newImage = await Services.Documents.StudioSeparationTests.Raster(written, pageNo, w, h);
                int removedPixels = 0, movedPixels = 0, elsewhere = 0, largest = 0, adjacent = 0;
                var from = row.Bounds;
                var to = after;
                from.Inflate(5, 5);
                to.Inflate(5, 5);
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int at = 4 * (y * w + x);
                    int diff = 0;
                    for (int c = 0; c < 3; c++)
                        diff = Math.Max(diff, Math.Abs(oldImage[at + c] - newImage[at + c]));
                    if (diff == 0) continue;
                    var point = new Point((x + .5) * index.Space.Size.Width / w, (y + .5) * index.Space.Size.Height / h);
                    if (preserved.Any(l => l.Bounds.Contains(point))) adjacent++;
                    if (from.Contains(point)) { if (diff > 64) removedPixels++; }
                    else if (to.Contains(point)) { if (diff > 64) movedPixels++; }
                    else { elsewhere++; largest = Math.Max(largest, diff); }
                }
                Console.WriteLine($"EDGE saved page without annotation overlay at {w}x{h}, removed={removedPixels} moved={movedPixels} adjacent={adjacent} elsewhere={elsewhere} peak={largest}");
                TestAssert.True(removedPixels > 20 && movedPixels > 20 && adjacent == 0 && largest <= 4);
            }
            layout=await Open();
            var reopened=(await vm.ReadTextPageAsync(pageNo))!;
            if (history)
            {
                TestAssert.True(vm.Versions?.Saved.Length==2 && (!scan || vm.RememberOcrResults));
                bool TwinPresent(PageTextIndex page) => companion==null ||
                    page.Lines.Any(l=>l.Text==companion.Text && l.Bounds==companion.Bounds && l.HasOcr);
                var cold = vm.ActiveRecognition;
                TestAssert.True(TwinPresent(reopened),"lost second label when reopening");
                CheckOtherLabels(reopened, false);
                await InvokeButton(layout,"撤回");
                TestAssert.True(await vm.ActiveVersionSwitch,vm.RecognitionMessage);
                await Settle();
                var oldPage=(await vm.ReadTextPageAsync(pageNo))!;
                CheckOtherLabels(oldPage, true);
                TestAssert.True(oldPage.Lines.Any(l=>l.HasOcr==scan && l.Text==row.Text && l.Bounds==row.Bounds &&
                    (!pair || l.Atoms.All(a=>a.Corrected))) && TwinPresent(oldPage),"wrong history after reopening");
                TestAssert.True(vm.HasUnsavedChanges && saved==Hash(file));
                await InvokeButton(layout,"重做");
                TestAssert.True(await vm.ActiveVersionSwitch,vm.RecognitionMessage);
                await Settle();
                reopened=(await vm.ReadTextPageAsync(pageNo))!;
                TestAssert.Same(cold,vm.ActiveRecognition);
                TestAssert.True(!vm.HasUnsavedChanges && TwinPresent(reopened) && saved==Hash(file));
                Console.WriteLine("DESKTOP cold undo and redo restored the corresponding saved page with matching geometry, no new OCR job, disk unchanged");
            }
            CheckOtherLabels(reopened, false);
            if (edge) Console.WriteLine($"EDGE preserved {preserved.Length} OCR lines through edit, undo, redo and cold reopen");
            var native = reopened.Lines.Single(l=>!l.HasOcr && l.Text.Trim()==label && l.Bounds.IntersectsWith(after));
            TestAssert.True(!reopened.Lines.Any(l=>l.Text==row.Text && l.Bounds.IntersectsWith(row.Bounds)));
            var dir = native.Atoms[0].Quad.Direction;
            TestAssert.True(Math.Abs(Math.IEEERemainder(Math.Atan2(dir.Y,dir.X)*180/Math.PI-rotation,360))<.1);
            await vm.SelectTextAsync(pageNo,native.Atoms[0].Quad.Center,native.Atoms[^1].Quad.Center,reopened.Space.Size);
            await Settle();
            TestAssert.True(vm.SelectedText==label);
            await InvokeButton(Find<TextActionBar>(layout).Single(b=>b.IsVisible),"编辑文字");
            await vm.ActiveEditLoad;
            await Settle();
            TestAssert.True(!vm.IsScanDraft && vm.BoxDraft?.Text==replacement);
            await InvokeButton(Find<PdfEditBar>(layout).Single(b=>b.IsVisible),"取消");
            TestAssert.True(!vm.HasUnsavedChanges && Hash(file)==saved);
            Console.WriteLine($"PASS DESKTOP p{pageNo} OCR={scan} real file copy, select, inline type, drag, history, compare, apply, undo redo, save, close tab, open again, select native, re-edit, cancel");
        }
        finally
        {
            window.DataContext = null;
            window.Close();
            foreach (var tab in shell.DocumentTabs) tab.Dispose();
            TestAssert.Equal(hash,Hash(reference));
        }
    }
}
