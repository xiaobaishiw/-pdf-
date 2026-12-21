using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using InkboardPdfStudio.Converters;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

/// <summary>Dedicated STA process. No production startup, session restore, user files or visible windows.</summary>
public static partial class StudioInteractionTests
{
    public static int RunInIsolatedApplication()
    {
        var failed = false;
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            foreach (var dictionary in new[] { "LightColorTokens", "ControlStyles", "EditorChrome" })
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri($"/InkboardPdfStudio;component/Themes/{dictionary}.xaml", UriKind.Relative)
                });
            app.Resources["BooleanToVisibilityConverter"] = new BooleanToVisibilityConverter();
            app.Resources["RibbonTabSelectionConverter"] = new RibbonTabSelectionConverter();
            app.Resources["EditorToolIconConverter"] = new EditorToolIconConverter();
            app.Resources["StringToVisibilityConverter"] = new StringToVisibilityConverter();
            app.DispatcherUnhandledException += (_, e) =>
            {
                Console.WriteLine($"FAIL UI dispatcher {e.Exception}");
                failed = true;
                e.Handled = true;
                app.Shutdown(1);
            };
            app.Dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioSaveBenchmark")
                        await StudioSaveBenchmark.RunAsync();
                    else if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") is "RemotePenEntry" or "RemotePenPackets")
                        await ExercisePenEntry(app);
                    else
                        await ExerciseAsync();
                }
                catch (Exception ex) { Console.WriteLine($"FAIL UI {ex}"); failed = true; }
                finally { app.Shutdown(failed ? 1 : 0); }
            }));
            app.Run();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FAIL {ex}");
            return 1;
        }
        if (!failed) Console.WriteLine("ALL TESTS PASSED · WPF interaction");
        return failed ? 1 : 0;
    }

    private static IEnumerable<T> Find<T>(DependencyObject element) where T : DependencyObject
    {
        if (element is T match) yield return match;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            foreach (var item in Find<T>(VisualTreeHelper.GetChild(element, i))) yield return item;
    }

    private static async Task ExerciseAsync()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-test-window-");
        var path = Path.Combine(temp.FullName, "sample.pdf");
        StudioTextTests.CreateDocument(path);
        AppContext.SetData("Inkboard.ThemePreferencesPath", Path.Combine(temp.FullName, "theme.json"));
        AppContext.SetData("Inkboard.OcrCachePath", Path.Combine(temp.FullName, "cache"));
        ThemeManager.Shared.Initialize();
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        using var writer = Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioSaveInteraction"
            ? new StudioReopenTests.DelayedWriter() : null;
        var vm = writer == null ? new EditorViewModel() : StudioReopenTests.Create(new(), writer,
            new WhiteboardRecoveryService(Path.Combine(temp.FullName, "recovery")));
        var layout = new EditorLayout { DataContext = vm };
        var window = new Window
        {
            Width = 1200,
            Height = 840,
            Left = -18000,
            Top = -18000,
            WindowStyle = WindowStyle.None,
            ShowActivated = false,
            ShowInTaskbar = false,
            Content = layout,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        try
        {
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioDiagramInteraction")
            {
                await ExerciseDiagram(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioAnswerPaperInteraction")
            {
                await ExerciseAnswerPaper(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioWorkbookInteraction")
            {
                await ExerciseWorkbook(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioRecallInteraction")
            {
                await ExerciseRecall(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioProofSpaceInteraction")
            {
                await ExerciseProofSpaces(window,layout,path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioProofInteraction")
            {
                await ExerciseProof(window,layout,vm,path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioTypesetInteraction")
            {
                window.Show();
                await Settle();
                await ExerciseTypeset(layout,vm,temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioObjectInteraction")
            {
                window.Show();await Settle();
                await ExerciseObjects(layout,vm,temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioResourceInteraction")
            {
                window.Show();await Settle();
                await ExerciseResource(layout,vm,temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioSpeedInteraction")
            {
                window.Show();await Settle();
                await ExerciseSpeed(layout,vm,temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioVersionInteraction")
            {
                window.Show();await Settle();
                await ExerciseVersions(layout,vm,temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioFindResultsInteraction")
            {
                await ExerciseSearch(window, layout, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioSearchReference")
            {
                await ExerciseSearchReference(window, layout, vm, temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioHandoutLinksInteraction")
            {
                await ExerciseHandoutLinks(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioLinkInteraction")
            {
                await ExerciseLinks(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioContentsInteraction")
            {
                await ExerciseContents(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioNotesInteraction")
            {
                await ExerciseNotes(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioCopyInteraction")
            {
                await ExerciseCopy(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioCopyReference")
            {
                await ExerciseCopyReference(window, layout, vm, temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioExtractInteraction")
            {
                await ExerciseExtract(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioHandoutInteraction")
            {
                await ExerciseHandout(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioHandoutReference")
            {
                await ExerciseHandoutReference(window, layout, vm, temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioRoundInteraction")
            {
                await ExerciseRound(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioLectureInteraction")
            {
                await ExerciseLecture(vm, path, temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioHighlighterInteraction")
            {
                await ExerciseHighlighter(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioStudyWritingInteraction")
            {
                await ExerciseStudyWriting(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioSearchCopyInteraction")
            {
                await ExerciseSearchCopy(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioSearchCopyReference")
            {
                await ExerciseSearchCopyReference(window, layout, vm, temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioAgainInteraction")
            {
                await ExerciseAgain(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioAgainCacheInteraction")
            {
                await ExerciseAgainCache(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioGlyphInteraction")
            {
                await ExerciseGlyphDrag(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioReviewInteraction")
            {
                await ExerciseReview(window, layout, path, temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioPageInteraction")
            {
                window.Show();await Settle();
                await ExercisePageCommands(layout,vm,temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioProfileInteraction")
            {
                var sample = StudioProfileTests.WithSrgb(StudioScanFixtures.Market(true,true).Pdf);
                await ExerciseScanWindow(window,layout,vm,path,sample,StudioScanFixtures.Heading,
                    "WINTER FAIR",new Vector(40,137),"srgb-ui",desktop:true);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioShadingInteraction")
            {
                await ExerciseScanWindow(window,layout,vm,path,StudioScanFixtures.Market(true,true).Pdf,
                    StudioScanFixtures.Heading,"WINTER FAIR",new Vector(40,137),"paper-ui");
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioRotationInteraction")
            {
                await ExerciseScanWindow(window, layout, vm, path, StudioScanFixtures.Oriented(90).Pdf,
                    StudioScanFixtures.Heading, "COAST ROAD", new Vector(126,0), "turn-ui");
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioReverseInteraction")
            {
                await ExerciseScanWindow(window, layout, vm, path, StudioScanFixtures.Oriented(-90).Pdf,
                    StudioScanFixtures.Heading, "COAST ROAD", new Vector(-126,0), "reverse-ui", true);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioUpsideDownInteraction")
            {
                await ExerciseScanWindow(window, layout, vm, path, StudioScanFixtures.Oriented(180).Pdf,
                    StudioScanFixtures.Heading, "COAST ROAD", new Vector(0,126), "upside-ui", true);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioObliqueInteraction")
            {
                await ExerciseScanWindow(window, layout, vm, path, StudioScanFixtures.Oriented(-24,neighbour:true).Pdf,
                    StudioScanFixtures.Heading, "COAST ROAD", new Vector(-51,-115), "oblique-ui", true);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioNativeTurnInteraction")
            {
                await ExerciseScanWindow(window, layout, vm, path, StudioObliqueTests.Native(-24),
                    StudioScanFixtures.Heading, "COAST ROAD", new Vector(-51,-115), "native-ui", native:true);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioPageTurnInteraction")
            {
                await ExerciseScanWindow(window, layout, vm, path, StudioObliqueTests.TurnPage(StudioScanFixtures.Market(true,true).Pdf,90),
                    StudioScanFixtures.Heading, "WINTER FAIR", new Vector(-137,40), "page-turn-ui");
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioTypographyInteraction")
            {
                await ExerciseScanWindow(window, layout, vm, path, StudioTypographyTests.Typeset(new(StudioTypographyTests.Caption, "Arial", .085)).Pdf,
                    StudioTypographyTests.Caption, "NORTH PARK", new Vector(55,120), "tracking-ui");
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioComparisonInteraction")
            {
                await ExerciseScanWindow(window, layout, vm, path, StudioScanFixtures.Market(true,true).Pdf,
                    StudioScanFixtures.Heading, "WINTER FAIR", new Vector(40,137), "comparison-ui", desktop:true);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioComparisonNativeInteraction")
            {
                await ExerciseScanWindow(window, layout, vm, path, StudioObliqueTests.Native(-24),
                    StudioScanFixtures.Heading, "COAST ROAD", new Vector(-51,-115), "review-native-ui", native:true, desktop:true);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioTurnWordInteraction")
            {
                await ExerciseScanWindow(window, layout, vm, path, StudioScanFixtures.Oriented(90).Pdf,
                    StudioScanFixtures.Heading, "EAST", new Vector(126,0), "turn-word-ui", convert:true, desktop:true, wordStart:7);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioSlantWordInteraction")
            {
                await ExerciseScanWindow(window, layout, vm, path, StudioScanFixtures.Oriented(-24,neighbour:true).Pdf,
                    StudioScanFixtures.Heading, "EAST", new Vector(-51,-115), "slant-word-ui", convert:true, desktop:true, wordStart:7);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioReferenceInteraction")
            {
                await ExerciseReference(vm,temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioChineseTurnInteraction")
            {
                await ExerciseScanWindow(window,layout,vm,path,StudioScanFixtures.ChineseTitle("离线识别中文",90),
                    "离线识别中文","本地编辑中文",new Vector(120,0),"chinese-turn-ui",desktop:true);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioChineseSlantInteraction")
            {
                await ExerciseScanWindow(window,layout,vm,path,StudioScanFixtures.ChineseTitle("繁體中文圖片資訊",-24),
                    "繁體中文圖片資訊","編輯文字內容",new Vector(-51,-115),"chinese-slant-ui",convert:true,desktop:true);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioSaveQueueInteraction")
            {
                await ExerciseSaveQueue(temp.FullName);
                return;
            }
            if (writer != null)
            {
                await ExerciseSave(window, layout, vm, path, writer);
                return;
            }
            vm.OpenDocument(path);
            vm.SelectTool(EditorToolKind.Select);
            vm.SelectedRibbonTab = EditorRibbonTab.Start;
            window.Show();
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await vm.EnsureThumbnailPreviewsLoadedAsync();
            await Settle();
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "RemotePenInteraction")
            {
                await ExerciseRemotePen(window, layout, vm, path);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioWordInteraction")
            {
                vm.StartRecognition([1]);
                await vm.ActiveRecognition;
                var previous = vm.ActiveRecognition;
                var page = (await vm.ReadTextPageAsync(1))!;
                await CheckWordDrag(layout, vm, page, page.Lines.Single(l => l.Text.Contains("离线识别中文")));
                TestAssert.Same(previous, vm.ActiveRecognition);
                var slidePath = Path.Combine(temp.FullName, "title.pdf");
                StudioTextTests.CreateTitleSlide(slidePath, jpeg: true);
                await CheckTitleDrag(layout, vm, slidePath);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioParagraphInteraction")
            {
                await ExerciseParagraph(layout, vm, temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioTimelineInteraction")
            {
                await ExerciseTimeline(layout, vm, temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioHistoryInteraction")
            {
                await ExerciseHistory(layout, vm, temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioInlineInteraction")
            {
                await ExerciseInlineEditing(layout, vm, temp.FullName);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioLassoInteraction")
            {
                await ExerciseLasso(layout, vm);
                return;
            }
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioReopenInteraction")
            {
                await ExerciseReopen(layout, vm, path);
                return;
            }
            var ocr = Find<Button>(layout).First(b => b.IsVisible && AutomationProperties.GetName(b) == "识别文字");
            TestAssert.True(ocr.Command.CanExecute(null));
            ocr.Command.Execute(null);
            await vm.ActiveRecognition;
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_PACKAGED") == "1")
            {
                using var process = System.Diagnostics.Process.GetCurrentProcess();
                var modules = process.Modules.Cast<System.Diagnostics.ProcessModule>().ToArray();
                foreach (var dll in new[] { "onnxruntime.dll", "msvcp140.dll", "msvcp140_1.dll", "vcruntime140.dll", "vcruntime140_1.dll" })
                {
                    var module = modules.Single(m => string.Equals(m.ModuleName, dll, StringComparison.OrdinalIgnoreCase));
                    TestAssert.True(string.Equals(module.FileName, Path.Combine(AppContext.BaseDirectory, dll), StringComparison.OrdinalIgnoreCase),
                        $"Unexpected module location for {dll}: {module.FileName}");
                    Console.WriteLine($"PASS app-local {dll} {module.FileVersionInfo.FileVersion}");
                }
            }
            vm.CancelRecognition();
            if (Environment.GetEnvironmentVariable("INKBOARD_TEST_FILTER") == "StudioAreaInteraction")
            {
                await ExerciseAreaSelection(layout, vm);
                return;
            }
            var index = await vm.ReadTextPageAsync(1);
            var line = index!.Lines.First(l => l.Text.Contains("离线"));
            await vm.SelectTextAsync(1, line.Atoms.First().Quad.Center, line.Atoms.Last().Quad.Center, index.Space.Size);
            await Settle();
            Console.WriteLine("OCRTEST WPF selected " + vm.SelectedText);
            Capture(layout, "read");
            TestAssert.True(Find<TextActionBar>(layout).Single().IsVisible);
            var find = Find<PdfFindBar>(layout).Single();
            ApplicationCommands.Find.Execute(null, layout);
            await Settle();
            TestAssert.True(find.IsVisible);
            var query = Find<TextBox>(find).Single();
            TestAssert.Equal("离线识别中文", query.Text);
            query.Text = "offline";
            await find.SearchAsync(false);
            TestAssert.Equal("Offline", vm.SelectedText);
            await Settle();
            Capture(layout, "find");
            find.Close();
            await vm.SelectTextAsync(1, line.Atoms.First().Quad.Center, line.Atoms.Last().Quad.Center, index.Space.Size);
            await Settle();
            var button = Find<Button>(layout).Single(b => b.IsVisible && AutomationProperties.GetName(b) == "高亮");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            TestAssert.Equal(1, vm.Studio.Marks.Count);
            vm.ClearTextRange();
            var first = index.Lines[0].Atoms;
            await vm.SelectTextAsync(1, first[9].Quad.Center, first[11].Quad.Center, index.Space.Size);
            TestAssert.Equal("PDF", vm.SelectedText);
            vm.EditSelectedText();
            await vm.ActiveEditLoad;
            vm.CancelRecognition();
            await Settle();
            var surface = Find<PdfEditSurface>(layout).Single();
            TestAssert.True(surface.IsVisible);
            var input = Find<RichTextBox>(surface).Single();
            Console.WriteLine("OCRTEST WPF edit " + input.Selection.Text);
            TestAssert.Equal("PDF", input.Selection.Text);
            var bar = Find<PdfEditBar>(layout).Single();
            TestAssert.True(bar.IsVisible && ReferenceEquals(bar.Surface, surface));
            var bold = Find<Button>(bar).First(b => b.Name == "Bold");
            bold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, bold));
            surface.Toggle(Key.I);
            surface.Format(TextElement.BackgroundProperty, Brushes.LightGoldenrodYellow);
            var fontSize = Find<ComboBox>(bar).Single(b => b.Name == "SizeField");
            var family = Find<ComboBox>(bar).Single(b => b.Name == "Family");
            family.IsDropDownOpen = true;
            await Settle();
            TestAssert.True(family.ItemContainerGenerator.ContainerFromIndex(0) is ComboBoxItem);
            family.IsDropDownOpen = false;
            fontSize.IsDropDownOpen = true;
            await Settle();
            fontSize.SelectedItem = 18d;
            fontSize.IsDropDownOpen = false;
            await Settle();
            Capture(layout, "editing");
            Console.WriteLine("OCRTEST WPF spans " + string.Join("|", vm.BoxDraft!.Formatting.Select(s => $"{s.Start}+{s.Length} {s.Style}")));
            TestAssert.True(vm.BoxDraft.Formatting.Any(span => span is { Start: 9, Length: 3, Style.Bold: true, Style.Italic: true, Style.Size: 18 }));
            TestAssert.True(await vm.ApplyEditAsync(), vm.RecognitionMessage);
            await vm.ActiveEditLoad;
            await vm.ContentPreview;
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            window.Width = 900;
            vm.CancelRecognition();
            await Settle();
            Capture(layout, "blocks");
            await ExerciseEmptyBox(vm, surface, bar);
            vm.BeginAddText();
            vm.PlaceText(new Point(30, 540));
            await Settle();
            var fresh = Find<RichTextBox>(surface).Single();
            fresh.Selection.Text = "新增繁體文字 This is a test";
            await Settle();
            Capture(layout, "new");
            ThemeManager.Shared.SetMode(AppThemeMode.Dark);
            await Settle();
            Capture(layout, "dark-edit");
            ThemeManager.Shared.SetMode(AppThemeMode.Light);
            TestAssert.True(await vm.ApplyEditAsync(), vm.RecognitionMessage);
            vm.FinishEditing();
            await vm.ContentPreview;
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await vm.SaveDocumentAsync();
            vm.OpenDocument(path);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            Capture(layout, "reopen");
            vm.SelectTool(EditorToolKind.Select);
            vm.SelectedRibbonTab = EditorRibbonTab.Start;
            var after = await vm.ReadTextPageAsync(1);
            var title = after!.Lines[0].Atoms;
            await vm.SelectTextAsync(1, title[0].Quad.Center, title[^1].Quad.Center, after.Space.Size);
            ThemeManager.Shared.SetMode(AppThemeMode.Dark);
            await Settle();
            Capture(layout, "dark");
            TestAssert.Equal(2, vm.Studio.Boxes.Count);
            TestAssert.Equal(1, vm.Studio.Marks.Count);
            await ExerciseOcrControls(layout, vm, path);
        }
        finally
        {
            ThemeManager.Shared.Dispose();
            window.Close();
            await Task.Delay(75);
            temp.Delete(true);
        }
    }

    private static async Task Settle()
    {
        await Task.Delay(360);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static void Capture(FrameworkElement content, string suffix)
    {
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is not { Length: > 0 } folder) return;
        content.UpdateLayout();
        var capture = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        capture.Render(content);
        var image = new PngBitmapEncoder();
        image.Frames.Add(BitmapFrame.Create(capture));
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, $"wpf-{suffix}.png"));
        image.Save(file);
    }
}
