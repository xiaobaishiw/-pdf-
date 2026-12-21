using System.IO;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private sealed class SaveBarrier(string original, string scenario) : IHandwritingPersistenceService, IDisposable
    {
        private readonly PdfHandwritingPersistenceService _storage = new();
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly ManualResetEventSlim Resume = new();
        internal int Calls;
        public void Dispose() => Resume.Dispose();
        public HandwritingDocumentState LoadEditableState(string path) => _storage.LoadEditableState(path);
        public void MergeIntoPdf(string path, HandwritingDocumentState state) => _storage.MergeIntoPdf(path, state);
        public void SaveEditableState(string path, HandwritingDocumentState state)
        {
            if (Interlocked.Increment(ref Calls) == 1)
            {
                TestAssert.Equal(original, path);
                Started.SetResult();
                if (!Resume.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException();
                if (scenario == "retry") throw new InvalidOperationException("simulated");
                if (scenario is "relocate" or "stay") throw new UnauthorizedAccessException();
            }
            _storage.SaveEditableState(path, state);
        }
    }

    private static async Task ExerciseSaveQueue(string folder)
    {
        var failures = new List<string>();
        foreach (var scenario in new[] { "replace", "relocate", "stay", "again", "retry", "yield", "yield-same" })
        {
            try
            {
                await Exercise(scenario);
                Console.WriteLine($"PASS save queue {scenario}");
            }
            catch (Exception error)
            {
                failures.Add($"{scenario}: {error}");
            }
        }
        TestAssert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));

        async Task Exercise(string scenario)
        {
            var first = Path.Combine(folder, scenario + "-a.pdf");
            var next = Path.Combine(folder, scenario + "-b.pdf");
            var copy = Path.Combine(folder, scenario + "-copied.pdf");
            StudioTextTests.CreateDocument(first);
            StudioTextTests.CreateDocument(next);
            var oldBytes = File.ReadAllBytes(first);
            var untouched = File.ReadAllBytes(next);
            using var writer = new SaveBarrier(first, scenario);
            var editor = StudioReopenTests.Create(new(), writer);
            var yielding = scenario is "yield" or "yield-same";
            using var tab = yielding ? null : new DocumentTabViewModel(Guid.NewGuid(), editor);
            void AddInk()
            {
                editor.CurrentPageInkStrokes.Add(InkSample());
                editor.MarkCurrentPageInkEdited();
                TestAssert.True(editor.HasUnsavedChanges);
            }
            var notified = 0;
            editor.InaccessibleDocumentRelocator = path =>
            {
                File.Copy(path, copy);
                return copy;
            };
            editor.DocumentRelocatedCallback = (_, _) => notified++;

            if (yielding)
            {
                var library = new DocumentLibraryService(first + ".library", first + ".metadata");
                var shell = new MainWindowViewModel(new HomeViewModel(libraryService: library), editor,
                    sessionStore: new DocumentSessionStore(first + ".session"));
                try
                {
                    writer.Resume.Set();
                    editor.OpenDocument(first);
                    AddInk();
                    TestAssert.Same(editor, shell.ActiveTab!.Editor);
                    var pending = shell.SaveActiveDocumentAsync();
                    TestAssert.True(!pending.IsCompleted && shell.SaveFeedback == SaveFeedbackState.Saving);
                    editor.OpenDocument(scenario == "yield" ? next : first);
                    AddInk();
                    await pending;
                    TestAssert.True(editor.HasUnsavedChanges && writer.Calls == 0 &&
                        shell.SaveFeedback == SaveFeedbackState.None && FileContent.Matches(next, untouched) &&
                        FileContent.Matches(first, oldBytes),
                        "Save after a render pass targeted a different document.");
                }
                finally { foreach (var item in shell.DocumentTabs) item.Dispose(); }
                return;
            }

            editor.OpenDocument(first);
            AddInk();
            var save = editor.SaveDocumentAsync();
            Task<bool>? queued = null;
            var replace = scenario is "replace" or "relocate";
            try
            {
                await writer.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
                TestAssert.True(editor.IsSaving);
                if (scenario is not ("stay" or "relocate"))
                {
                    queued = editor.SaveDocumentAsync();
                    TestAssert.True(!queued.IsCompleted);
                }
                if (replace) editor.OpenDocument(next);
                if (scenario != "stay") AddInk();
            }
            finally { writer.Resume.Set(); }

            var accepted = false;
            try { accepted = await save; }
            catch (InvalidOperationException ex) when (scenario == "retry" && ex.Message == "simulated") { }
            var secondAccepted = queued is not null && await queued;
            TestAssert.True(!editor.IsSaving);
            if (replace)
            {
                TestAssert.True(!accepted && !secondAccepted && editor.DocumentPath == next &&
                    editor.HasUnsavedChanges && FileContent.Matches(next, untouched) && notified == 0,
                    $"Stale save reached new tab content. calls={writer.Calls}, returned={accepted}/{secondAccepted}, " +
                    $"dirty={editor.HasUnsavedChanges}, changedPath={editor.DocumentPath != next}, notices={notified}.");
                TestAssert.Equal(1, writer.LoadEditableState(scenario == "relocate" ? copy : first)
                    .Pages.Single().Strokes.Count);
                if (scenario == "relocate") TestAssert.True(FileContent.Matches(first, oldBytes));
                TestAssert.True(await editor.SaveDocumentAsync());
                TestAssert.Equal(1, writer.LoadEditableState(next).Pages.Single().Strokes.Count);
            }
            else if (scenario == "stay")
            {
                TestAssert.True(accepted && editor.DocumentPath == copy && notified == 1 &&
                    FileContent.Matches(first, oldBytes) && !editor.HasUnsavedChanges);
                TestAssert.Equal(1, writer.LoadEditableState(copy).Pages.Single().Strokes.Count);
            }
            else
            {
                TestAssert.True(accepted == (scenario == "again") && secondAccepted && writer.Calls == 2);
                TestAssert.Equal(2, writer.LoadEditableState(first).Pages.Single().Strokes.Count);
            }
            TestAssert.True(!editor.HasUnsavedChanges && !editor.IsSaving);
        }
    }
}
