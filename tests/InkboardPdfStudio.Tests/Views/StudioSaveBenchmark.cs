using System.Diagnostics;
using System.IO;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Threading;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Tests.Views;

/// <summary>Opt-in, STA. Use the same inputs and release configuration on both sides of a change.</summary>
internal static class StudioSaveBenchmark
{
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("inkboard-save-bench-");
        AppContext.SetData("Inkboard.ThemePreferencesPath", Path.Combine(root.FullName, "theme.json"));
        AppContext.SetData("Inkboard.OcrCachePath", Path.Combine(root.FullName, "cache"));
        ThemeManager.Shared.Initialize();
        try
        {
            var iterations = int.TryParse(Environment.GetEnvironmentVariable("INKBOARD_BENCH_RUNS"), out var n)
                ? Math.Clamp(n, 1, 20) : 4;
            await Measure("warmup", 1, 1, 4);
            await Measure("lab", iterations, 1, 4, Environment.GetEnvironmentVariable("INKBOARD_BENCH_LAB"));
            await Measure("scan", iterations, 1, 4, Environment.GetEnvironmentVariable("INKBOARD_BENCH_SCAN"));
            await Measure("notes", iterations, 24, 25);
            await Measure("board", iterations, 1, 600);

            async Task Measure(string name, int runs, int pages, int strokesPerPage, string? source = null)
            {
                var board = name == "board";
                var target = Path.Combine(root.FullName, name + (board ? ".inkboard" : ".pdf"));
                var boards = new WhiteboardDocumentService();
                var hash = string.IsNullOrWhiteSpace(source) ? null : PdfFileTransaction.Hash(source);
                if (board) boards.Create(target);
                else if (hash is not null) File.Copy(source!, target);
                else if (pages == 1) StudioTextTests.CreateDocument(target);
                else
                {
                    using var pdf = new PdfDocument(new PdfWriter(target));
                    for (var page = 0; page < pages; page++) pdf.AddNewPage();
                }

                var editor = StudioReopenTests.Create(new(), new PdfHandwritingPersistenceService(),
                    new WhiteboardRecoveryService(Path.Combine(root.FullName, "recovery")));
                using var tab = new DocumentTabViewModel(Guid.NewGuid(), editor);
                editor.OpenDocument(target);
                if (hash is not null && Environment.GetEnvironmentVariable("INKBOARD_BENCH_CLEAN_FIRST") == "1")
                {
                    await Save("fresh");
                    Console.WriteLine($"PERF {name} fresh unchanged={FileContent.Matches(target, File.ReadAllBytes(source!))}");
                }
                var previous = editor.CurrentPageInkStrokes.Count;
                for (var page = 1; page <= pages; page++)
                {
                    if (page > 1) editor.SelectPage(page);
                    var strokes = new StrokeCollection();
                    for (var i = 0; i < strokesPerPage; i++) strokes.Add(StrokeAt(i));
                    editor.CurrentPageInkStrokes.Add(strokes);
                    editor.MarkCurrentPageInkEdited();
                }
                if (pages > 1) editor.SelectPage(1);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                async Task Save(string step)
                {
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    var bytes = GC.GetTotalAllocatedBytes(false);
                    var timer = Stopwatch.StartNew();
                    var job = editor.SaveDocumentAsync();
                    var prepare = timer.Elapsed.TotalMilliseconds;
                    TestAssert.True(await job);
                    timer.Stop();
                    var mb = (GC.GetTotalAllocatedBytes(false) - bytes) / 1048576d;
                    TestAssert.True(!editor.HasUnsavedChanges, name + " remained dirty");
                    Console.WriteLine(FormattableString.Invariant(
                        $"BENCH {name} {step} {timer.Elapsed.TotalMilliseconds:F2}ms prepare={prepare:F2}ms alloc={mb:F2}MiB bytes={new FileInfo(target).Length}"));
                }

                await Save("first");
                for (var i = 0; i < runs; i++)
                {
                    await Save("repeat");
                    editor.CurrentPageInkStrokes.Add(StrokeAt(strokesPerPage + i));
                    editor.MarkCurrentPageInkEdited();
                    await Save("edit");
                }
                var state = board ? boards.Load(target).Content : new PdfHandwritingPersistenceService().LoadEditableState(target);
                TestAssert.Equal(previous + strokesPerPage + runs, state.Pages.First(p => p.PageNumber == 1).Strokes.Count);
                if (pages > 1) TestAssert.Equal(strokesPerPage * pages + runs, state.Pages.Sum(p => p.Strokes.Count));
                if (hash is not null) TestAssert.True(PdfFileTransaction.Hash(source!).SequenceEqual(hash));
            }
        }
        finally
        {
            ThemeManager.Shared.Dispose();
            root.Delete(true);
        }
    }

    private static Stroke StrokeAt(int row)
    {
        var points = new StylusPointCollection();
        for (var j = 0; j < 90; j++)
            points.Add(new StylusPoint(25 + row % 4 * 90 + j * .8, 40 + row % 31 * 7 + Math.Sin(j * .2 + row) * 4));
        return new Stroke(points);
    }
}
