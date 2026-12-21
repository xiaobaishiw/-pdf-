using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    // Extra measurements after an actual text replacement. Kept separate from the
    // normal scenario that traverses the original text edit through the version list.
    private static async Task ExerciseNotesAfterEdit(MainWindowViewModel shell, EditorLayout layout,
        Func<Task<EditorLayout>> reopen, string path, bool history, int rounds, Func<PageTextIndex, bool> hasEdit)
    {
        rounds = Math.Clamp(rounds, 2, 12);
        var vm = shell.ActiveTab!.Editor;
        var page = vm.CurrentPageNumber;
        var count = vm.CurrentPageInkStrokes.Count;
        var start = File.ReadAllBytes(path);
        var persistence = new PdfHandwritingPersistenceService();
        var saved = persistence.LoadEditableState(path);
        var total = saved.Pages.Sum(p => p.Strokes.Count);
        int AnnotationCount(PdfDocument pdf) =>
            pdf.GetPage(page).GetPdfObject().GetAsArray(PdfName.Annots)?.Size() ?? 0;
        int annotations;
        long startXref;
        using (var pdf = new PdfDocument(new PdfReader(path)))
        {
            annotations = AnnotationCount(pdf);
            startXref = pdf.GetReader().GetLastXref();
            TestAssert.True(!pdf.GetTrailer().ContainsKey(PdfName.Prev));
        }
        Console.WriteLine($"NOTES start={start.Length} ink={total} pageInk={count} pageAnnotations={annotations} " +
            $"history={history} images={saved.Images?.Count ?? 0} marks={saved.TextStudio?.Marks.Count ?? 0}");
        var timer = new Stopwatch();
        async Task Save(int number, string action)
        {
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var before = GC.GetTotalAllocatedBytes(false);
            timer.Restart();
            await InvokeButton(layout, "保存");
            await WaitUntil(() => !shell.SaveActiveDocumentCommand.IsExecuting && !vm.IsSaving, "saving again");
            timer.Stop();
            var allocated = GC.GetTotalAllocatedBytes(false) - before;
            TestAssert.True(!vm.HasUnsavedChanges && shell.SaveFeedback == SaveFeedbackState.Saved);
            Console.WriteLine($"NOTES {action} {number} ms={timer.ElapsedMilliseconds} bytes={new FileInfo(path).Length} allocated={allocated}");
        }

        for (int i = 1; i <= rounds; i++)
        {
            var stroke = InkSample();
            stroke.Transform(new Matrix(1, 0, 0, 1, 4 * i, 7 * i), false);
            vm.CurrentPageInkStrokes.Add(stroke);
            vm.MarkCurrentPageInkEdited();
            TestAssert.True(vm.HasUnsavedChanges);
            await Save(i, "write");
            var written = File.ReadAllBytes(path);
            var restored = persistence.LoadEditableState(path);
            TestAssert.Equal(total + i, restored.Pages.Sum(p => p.Strokes.Count));
            TestAssert.Equal(count + i, restored.Pages.Single(p => p.PageNumber == page).Strokes.Count);
            using (var pdf = new PdfDocument(new PdfReader(path)))
            {
                var oldXref = pdf.GetTrailer().GetAsNumber(PdfName.Prev);
                TestAssert.True(!pdf.GetReader().HasRebuiltXref() && !pdf.GetReader().HasFixedXref());
                TestAssert.Equal(annotations + i, AnnotationCount(pdf));
                if (oldXref != null)
                {
                    TestAssert.True(written.AsSpan().StartsWith(start));
                    TestAssert.Equal(startXref, oldXref.LongValue());
                }
                Console.WriteLine($"NOTES inspected {i} bounded={oldXref != null} total={total + i}");
            }
            if (i == 1 || i == rounds)
            {
                await Save(i, "repeat");
                TestAssert.True(FileContent.Matches(path, written));
            }
        }
        var snapshot = SHA256.HashData(File.ReadAllBytes(path));
        shell.CloseTab(shell.ActiveTab);
        TestAssert.Equal(0, shell.DocumentTabs.Count);
        layout = await reopen();
        vm = shell.ActiveTab!.Editor;
        TestAssert.Equal(count + rounds, vm.CurrentPageInkStrokes.Count);
        TestAssert.True(hasEdit((await vm.ReadTextPageAsync(page))!));
        if (history)
        {
            TestAssert.Equal(Math.Min(rounds + 2, LocalVersionStore.MaxPoints), vm.Versions!.Saved.Length);
            await InvokeButton(layout, "撤回");
            TestAssert.True(await vm.ActiveVersionSwitch);
            await Settle();
            TestAssert.Equal(count + rounds - 1, vm.CurrentPageInkStrokes.Count);
            TestAssert.True(vm.HasUnsavedChanges && hasEdit((await vm.ReadTextPageAsync(page))!));
            await InvokeButton(layout, "重做");
            TestAssert.True(await vm.ActiveVersionSwitch);
            await Settle();
            TestAssert.Equal(count + rounds, vm.CurrentPageInkStrokes.Count);
        }
        TestAssert.True(!vm.HasUnsavedChanges && hasEdit((await vm.ReadTextPageAsync(page))!));
        TestAssert.True(snapshot.AsSpan().SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))));
        Console.WriteLine("PASS NOTES saved text, every new stroke, unchanged repeat, reopen, version state and disk");
    }
}
