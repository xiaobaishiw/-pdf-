using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task InvokeButton(FrameworkElement root, string name)
    {
        CommandManager.InvalidateRequerySuggested();
        await Task.Delay(60);
        var b = Find<Button>(root).FirstOrDefault(b => b.IsVisible &&
            (AutomationProperties.GetName(b) == name || Equals(b.Content,name)));
        TestAssert.True(b is {IsEnabled:true}, $"Invisible or disabled button: {name}");
        ((IInvokeProvider)new ButtonAutomationPeer(b!)).Invoke();
        await Settle();
    }

    private static async Task WaitUntil(Func<bool> ready, string activity)
    {
        var watch=Stopwatch.StartNew();
        while (!ready() && watch.Elapsed < TimeSpan.FromSeconds(25)) await Task.Delay(30);
        TestAssert.True(ready(), "Timeout "+activity);
    }

    private static void DragHandle(PdfEditSurface surface, string name, Vector delta)
    {
        var grip=Find<Thumb>(surface).Single(t => t.Name == name && t.IsVisible);
        grip.RaiseEvent(new DragStartedEventArgs(0,0){RoutedEvent=Thumb.DragStartedEvent});
        grip.RaiseEvent(new DragDeltaEventArgs(delta.X,delta.Y){RoutedEvent=Thumb.DragDeltaEvent});
        grip.RaiseEvent(new DragCompletedEventArgs(delta.X,delta.Y,false){RoutedEvent=Thumb.DragCompletedEvent});
    }

    private static async Task ExerciseScanWindow(Window window, EditorLayout layout, EditorViewModel vm,
        string path, byte[] original, string source, string replacement, Vector move, string tag, bool convert = false, bool native = false,
        bool desktop = false, int? wordStart = null)
    {
        var library = new DocumentLibraryService(path+".library",path+".metadata");
        var shell = new MainWindowViewModel(new HomeViewModel(libraryService:library), vm,
            sessionStore:new DocumentSessionStore(path+".session"));
        if (desktop)
        {
            window = new MainWindow(shell, new WindowPlacementStore(path+".placement"))
            {
                Left = -18000, Top = -18000, Width = 1200, Height = 840,
                ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual
            };
        }
        else window.DataContext = shell;
        File.WriteAllBytes(path,original);
        StudioScanFixtures.Sample(tag+"-source",original);
        try
        {
            if (desktop)
            {
                window.Show();
                await shell.OpenExternalFilesAsync([path]);
                await WaitUntil(() => Find<EditorLayout>(window).Any(e => e.IsVisible), "opening desktop tab");
                layout = Find<EditorLayout>(window).Single(e => e.IsVisible);
                TestAssert.Same(vm, shell.ActiveTab!.Editor);
                TestAssert.Same(vm, layout.DataContext);
            }
            else vm.OpenDocument(path);
            vm.SelectTool(EditorToolKind.Select);
            vm.SelectedRibbonTab=EditorRibbonTab.Start;
            vm.SetPageDisplayMode(PageDisplayMode.SinglePage);
            if (!desktop) window.Show();
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await vm.EnsureThumbnailPreviewsLoadedAsync();
            await Settle();
            if (!native)
            {
                await InvokeButton(layout,"识别文字");
                await vm.ActiveRecognition;
            }
            var firstRecognition = vm.ActiveRecognition;
            var page = (await vm.ReadTextPageAsync(1))!;
            Console.WriteLine($"SCAN UI {tag} read "+string.Join(" | ",page.Lines.Select(l=>l.Text)));
            var full = page.Lines.Single(l => l.HasOcr != native && l.Text == source);
            var part = wordStart is int at ? ScanTextFragment.Create(full,full.Atoms.Skip(at).TakeWhile(a=>!a.IsSpace).ToArray()) : null;
            var row = part?.Selected ?? full;
            var neighbours = page.Lines.Where(l => l != full && l.HasOcr).ToArray();
            if (tag == "oblique-ui")
                TestAssert.True(neighbours.Any(l => l.Text == "KEEP" && row.Bounds.Contains(l.Atoms[1].Quad.Center)),
                    "Expected neighbouring OCR inside the envelope but outside the tilted rectangle");
            async Task CheckNeighbours(bool undone = false)
            {
                if (neighbours.Length == 0 && part == null) return;
                var current = (await vm.ReadTextPageAsync(1))!;
                var remaining = !undone && part != null ? part.Remaining() : [];
                foreach (var l in neighbours.Concat(remaining))
                    TestAssert.True(current.Lines.Any(n => n.Text == l.Text && n.Bounds == l.Bounds) &&
                        current.Hit(l.Atoms[0].Quad.Center, .1), "An adjacent OCR line was lost");
            }
            var workspace = layout.Workspace;
            var stage = (FrameworkElement)workspace.FindName("PageStage");
            var begin = page.Space.ToView(row.Atoms[0].Quad.Center,stage.RenderSize);
            var end = page.Space.ToView(row.Atoms[^1].Quad.Center,stage.RenderSize);
            if (native)
            {
                TestAssert.True(await vm.HasTextAtAsync(new Rect(begin.X-8,begin.Y-8,16,16),stage.RenderSize));
                await vm.SelectTextAsync(1,begin,end,stage.RenderSize);
            }
            else
            {
                await AreaPointer(workspace,stage,"DownAsync",begin);
                await AreaPointer(workspace,stage,"Move",end);
                await AreaPointer(workspace,stage,"UpAsync",end);
            }
            await Settle();
            TestAssert.Equal(row.Text,vm.SelectedText);
            if (desktop)
                await AnnotateComparison(vm,stage,begin,end);
            Capture(layout,tag+"-selected");
            await InvokeButton(Find<TextActionBar>(layout).Single(b=>b.IsVisible),convert ? "转为文本框" : "编辑文字");
            await vm.ActiveEditLoad;
            await Settle();
            TestAssert.True(vm.IsScanDraft != native && vm.BoxDraft?.Text==row.Text, vm.RecognitionMessage);
            var surface = Find<PdfEditSurface>(layout).Single(s=>s.IsVisible);
            var bar = Find<PdfEditBar>(layout).Single(b=>b.IsVisible);
            var input=Find<RichTextBox>(surface).Single(r=>r.IsVisible);
            TestAssert.Equal(row.Text,input.Selection.Text);
            if (part != null) TestAssert.True(vm.EditTarget!.ScanChange?.Fragment != null);
            if (tag == "tracking-ui")
            {
                var originalSpacing = vm.BoxDraft!.TrackingEm;
                TestAssert.True(originalSpacing is > .055 and < .112 && vm.BoxDraft.Style.Family == "Arial");
                async Task Tracking(string preset)
                {
                    await InvokeButton(bar,"段落");
                    await WaitUntil(() => bar.ParagraphPopup.IsOpen, "opening typography choices");
                    await bar.UpdateParagraphInfoAsync();
                    var menu = (FrameworkElement)bar.ParagraphPopup.Child;
                    if (preset == "标准") Capture(menu,"tracking-menu");
                    await InvokeButton(menu,preset);
                    await Settle();
                    TestAssert.Equal(source,input.Selection.Text);
                }
                await Tracking("标准");
                TestAssert.True(vm.HasDraftChanges && vm.BoxDraft!.TrackingEm == 0, "Tracking-only edit was ignored");
                await InvokeButton(bar,"撤回编辑");
                TestAssert.Equal(originalSpacing,vm.BoxDraft!.TrackingEm);
                await InvokeButton(bar,"重做编辑");
                TestAssert.Equal(0d,vm.BoxDraft!.TrackingEm);
                await Tracking("紧凑");
                TestAssert.Equal(-.02,vm.BoxDraft!.TrackingEm);
                await Tracking("宽松");
                TestAssert.Equal(.06,vm.BoxDraft!.TrackingEm);
                await Tracking("加宽");
                TestAssert.Equal(.12,vm.BoxDraft!.TrackingEm);
                await Tracking("原字距");
                TestAssert.Equal(originalSpacing,vm.BoxDraft!.TrackingEm);
            }
            var matchedSpacing = vm.BoxDraft!.TrackingEm;
            var direction = row.Atoms[0].Quad.Direction;
            var expected = Math.Atan2(direction.Y, direction.X)*180/Math.PI;
            var turn = vm.BoxDraft!.Rotation;
            TestAssert.True(Math.Abs(Math.IEEERemainder(expected - turn,360)) < 3.1, "Draft direction");
            var origin = input.TranslatePoint(new(0,0),surface);
            var axis = input.TranslatePoint(new(30,0),surface) - origin;
            TestAssert.True(Math.Abs(Math.IEEERemainder(Math.Atan2(axis.Y,axis.X)*180/Math.PI - turn,360)) < .1,
                "Text field and scan direction differ");
            var text = new TextCompositionEventArgs(Keyboard.PrimaryDevice,
                new TextComposition(InputManager.Current,input,replacement))
                { RoutedEvent=TextCompositionManager.PreviewTextInputEvent };
            input.RaiseEvent(text);
            if (!text.Handled)
            {
                // A plain, single run is entered by the normal WPF text editor.
                text.RoutedEvent = TextCompositionManager.TextInputEvent;
                input.RaiseEvent(text);
            }
            await Settle();
            TestAssert.True(vm.BoxDraft!.Text==replacement,$"Input stayed {vm.BoxDraft.Text} ({text.Handled})");
            var originalFrame=vm.DraftBounds;
            var delta = page.Space.ToView(new Point(move.X,move.Y),surface.RenderSize) -
                page.Space.ToView(new Point(0,0),surface.RenderSize);
            DragHandle(surface,"MoveBlock",delta);
            await Settle();
            var moved = vm.DraftBounds;
            TestAssert.True(((moved.TopLeft-originalFrame.TopLeft)-move).Length<.3,
                $"Expected {move}, got {moved.TopLeft-originalFrame.TopLeft}");
            Capture(layout,tag+"-moving");
            await InvokeButton(bar,"撤回编辑");
            TestAssert.Equal(originalFrame,vm.DraftBounds);
            await InvokeButton(bar,"撤回编辑");
            TestAssert.Equal(row.Text,vm.BoxDraft!.Text);
            await InvokeButton(bar,"重做编辑");
            TestAssert.Equal(replacement,vm.BoxDraft!.Text);
            await InvokeButton(bar,"重做编辑");
            TestAssert.Equal(moved,vm.DraftBounds);
            if (desktop)
                await ReviewAndApply(layout,vm,bar,input,path,original,tag);
            else await InvokeButton(bar,"应用");
            await WaitUntil(()=>!vm.IsApplyingEdit,"applying scan");
            await vm.ContentPreview;
            await vm.ActiveEditLoad;
            TestAssert.True(vm.Studio.Boxes.SingleOrDefault()?.Text==replacement,vm.RecognitionMessage);
            await CheckNeighbours();
            await InvokeButton(bar,"完成编辑");
            vm.SelectedRibbonTab=EditorRibbonTab.Start;
            await Settle();
            await InvokeButton(layout,"撤回");
            await vm.ContentPreview;
            TestAssert.True((await vm.ReadTextPageAsync(1))!.Lines.Any(l=>l.HasOcr != native && l.Text==source));
            await CheckNeighbours(undone:true);
            await InvokeButton(layout,"重做");
            await vm.ContentPreview;
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            await CheckNeighbours();
            TestAssert.Same(firstRecognition,vm.ActiveRecognition);
            TestAssert.True(File.ReadAllBytes(path).SequenceEqual(original),"Unsaved edit touched the file");
            await InvokeButton(layout,"保存");
            await WaitUntil(()=>!shell.SaveActiveDocumentCommand.IsExecuting,"saving scan");
            TestAssert.True(!vm.HasUnsavedChanges);
            StudioScanFixtures.Sample(tag+"-saved",File.ReadAllBytes(path));
            if (tag is "chinese-turn-ui" or "chinese-slant-ui")
                StudioShadingTests.VerifyChineseFill(original,File.ReadAllBytes(path),tag=="chinese-turn-ui"?90:-24);
            vm.OpenDocument(path);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await vm.EnsureThumbnailPreviewsLoadedAsync();
            await Settle();
            var reopened=(await vm.ReadTextPageAsync(1))!;
            var printed=reopened.Lines.Single(l=>!l.HasOcr && l.Text==replacement);
            TestAssert.True(!reopened.Lines.Any(l=>l.Text==source));
            TestAssert.True(printed.Bounds.IntersectsWith(moved));
            TestAssert.Equal(turn,vm.Studio.Boxes.Single().Rotation);
            TestAssert.Equal(matchedSpacing,vm.Studio.Boxes.Single().TrackingEm);
            var saved = printed.Atoms[0].Quad.Direction;
            TestAssert.True(Math.Abs(Math.IEEERemainder(Math.Atan2(saved.Y,saved.X)*180/Math.PI - turn,360)) < .1,
                "Printed direction after save");
            TestAssert.True((vm.Studio.Boxes.Single().Bounds.TopLeft-moved.TopLeft).Length<.25);
            if (desktop)
            {
                TestAssert.Equal(1,vm.Studio.Marks.Count);
                TestAssert.Equal(1,vm.CurrentPageInkStrokes.Count);
                TestAssert.True(vm.Studio.Marks[0].Quads(reopened.Space).Any(q=>q.Bounds.IntersectsWith(moved)),
                    "Highlight stayed behind");
            }
            Capture(layout,tag+"-reopened");

            // A saved conversion is an editable PDF block on the next open.
            // Drag the trailing handle along the reading direction, undo the
            // resize, then leave without touching the newly saved file.
            var savedBytes = File.ReadAllBytes(path);
            vm.SelectTool(EditorToolKind.Select);
            vm.SetPageDisplayMode(PageDisplayMode.SinglePage);
            await Settle();
            var freshStage = (FrameworkElement)workspace.FindName("PageStage");
            var first = reopened.Space.ToView(printed.Atoms[0].Quad.Center,freshStage.RenderSize);
            var last = reopened.Space.ToView(printed.Atoms[^1].Quad.Center,freshStage.RenderSize);
            // The cold native hit-test checks the physical mouse state after
            // its await. Exercise its two endpoints without moving the OS mouse.
            TestAssert.True(vm.CurrentPageHasSelectableText &&
                await vm.HasTextAtAsync(new Rect(first.X-8,first.Y-8,16,16),freshStage.RenderSize));
            await vm.SelectTextAsync(1,first,last,freshStage.RenderSize);
            await Settle();
            TestAssert.True(replacement == vm.SelectedText,
                $"After reopening expected '{replacement}', got '{vm.SelectedText}' (tool {vm.SelectedTool}, stage {freshStage.RenderSize}, drag {first} to {last}).");
            await InvokeButton(Find<TextActionBar>(layout).Single(b=>b.IsVisible),"编辑文字");
            await vm.ActiveEditLoad;
            await Settle();
            TestAssert.True(!vm.IsScanDraft && vm.BoxDraft?.Text==replacement,vm.RecognitionMessage);
            var opened=vm.BoxDraft!;
            TestAssert.Equal(turn, opened.Rotation);
            var grip = turn switch { 90 => "ResizeBlock5", -90 => "ResizeBlock1", 180 or -180 => "ResizeBlock7",
                _ => "ResizeBlock3" };
            var fresh = Find<PdfEditSurface>(layout).Single(s=>s.IsVisible);
            var edge = opened.Axes.Project(new Point(16,0));
            var step = reopened.Space.ToView(edge,fresh.RenderSize)-new Point();
            DragHandle(fresh,grip,step);
            await Settle();
            TestAssert.True(Math.Abs(vm.BoxDraft!.Width-opened.Width-16) < .3 &&
                (vm.BoxDraft.Origin-opened.Origin).Length<.3, "Reading width or anchor changed on resize");
            var controls = Find<PdfEditBar>(layout).Single(b=>b.IsVisible);
            await InvokeButton(controls,"撤回编辑");
            TestAssert.Equal(opened.Bounds,vm.DraftBounds);
            await InvokeButton(controls,"重做编辑");
            TestAssert.True(Math.Abs(vm.BoxDraft!.Width-opened.Width-16) < .3);
            if (desktop)
            {
                if (tag == "comparison-ui")
                {
                    var typing = Find<RichTextBox>(fresh).Single(r=>r.IsVisible);
                    typing.SelectAll();
                    typing.Selection.Text="";
                    await Settle();
                    TestAssert.True(string.IsNullOrWhiteSpace(vm.BoxDraft?.Text));
                    await InvokeButton(controls,"对照");
                    var blocked = layout.Comparison;
                    TestAssert.True(blocked.IsVisible && !blocked.Commit.IsEnabled && !blocked.Busy.IsIndeterminate);
                    TestAssert.True(blocked.Explanation.Text.Contains("删除") && blocked.After.Source == null);
                    TestAssert.True(File.ReadAllBytes(path).SequenceEqual(savedBytes));
                    await InvokeButton(blocked,"继续编辑");
                    await InvokeButton(controls,"撤回编辑");
                    TestAssert.Equal(replacement,vm.BoxDraft!.Text);
                    TestAssert.True(Math.Abs(vm.BoxDraft.Width-opened.Width-16) < .3);
                    Console.WriteLine("PASS UI empty draft blocked, returned to typing, undo restores text without losing width");
                }
                await InvokeButton(controls,"对照");
                await WaitUntil(()=>layout.Comparison.Commit.IsEnabled || !layout.Comparison.Busy.IsIndeterminate, "second review");
                TestAssert.True(layout.Comparison.Commit.IsEnabled,layout.Comparison.Explanation.Text);
                await InvokeButton(layout.Comparison,"放弃修改");
            }
            else await InvokeButton(controls,"取消");
            TestAssert.True(!vm.HasEditTarget && !vm.HasUnsavedChanges && File.ReadAllBytes(path).SequenceEqual(savedBytes));
            var entry = native ? "native hit test and selection" : "toolbar OCR, mouse selection";
            Console.WriteLine($"PASS UI {tag} {entry}, in-place typing, handle drag, draft and document undo/redo, ribbon save, reopened native selection, resize, undo/redo, cancel");
        }
        finally
        {
            if (desktop) { window.DataContext = null; window.Close(); }
            foreach (var tab in shell.DocumentTabs) tab.Dispose();
        }
    }
}
