using System.IO;
using System.Text;
using System.Windows;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioVersionTests
{
    private sealed class Prompt(UnsavedChangesDecision decision) : IUnsavedChangesPromptService
    {
        public UnsavedChangesDecision ConfirmClose(string title) => decision;
    }

    internal static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-versions-");
        var prior = AppContext.GetData("Inkboard.VersionsPath");
        try
        {
            var home = Path.Combine(temp.FullName, "vault");
            AppContext.SetData("Inkboard.VersionsPath", home);
            var path = Path.Combine(temp.FullName, "private lesson.pdf");
            StudioObjectTests.Make(path);
            var original = File.ReadAllBytes(path);
            var editor = new EditorViewModel();
            void Wait() { editor.ContentPreview.GetAwaiter().GetResult(); editor.ActiveEditLoad.GetAwaiter().GetResult(); }
            void Open()
            {
                editor = new EditorViewModel();
                editor.OpenDocument(path);
                editor.ActiveVersions.GetAwaiter().GetResult();
                editor.SelectTool(EditorToolKind.Select);
                editor.EnterPdfEditing();
                Wait();
            }
            void Change(string from, string to, bool apply = true)
            {
                var target = editor.EditBlocks.Single(b => b.TextBox?.Text == from);
                TestAssert.True(editor.SelectEditBlock(target));
                editor.UpdateDraft(to, editor.BoxDraft!.Style);
                if (!apply) return;
                TestAssert.True(editor.ApplyEditAsync().GetAwaiter().GetResult(), editor.RecognitionMessage);
                Wait();
            }
            bool Restore(VersionPoint point)
            {
                var ok = editor.RestoreVersionAsync(point).GetAwaiter().GetResult();
                Wait();
                return ok;
            }
            void Step(bool undo, string text)
            {
                TestAssert.True(undo ? editor.CanUndo && editor.Undo() : editor.CanRedo && editor.Redo(), editor.RecognitionMessage);
                TestAssert.True(editor.ActiveVersionSwitch.GetAwaiter().GetResult(), editor.RecognitionMessage);
                Wait();
                TestAssert.True(editor.EditBlocks.Any(b => b.TextBox?.Text == text), "missing " + text);
            }
            void AssertDisk(byte[] expected) => TestAssert.True(expected.SequenceEqual(File.ReadAllBytes(path)), "history changed disk");
            Open();
            TestAssert.True(editor.CanShowLocalVersions && !editor.HasLocalVersions && !Directory.Exists(home));
            TestAssert.True(editor.SetLocalVersionsAsync(true).GetAwaiter().GetResult(), editor.RecognitionMessage);
            TestAssert.True(editor.Versions?.Saved.Length == 1);
            var start = editor.Versions!.Head;
            Change("Original A", "Middle");
            editor.SaveDocument();
            var middle = editor.Versions!.Head;
            TestAssert.True(editor.Versions.Saved.Length == 2, editor.RecognitionMessage);
            editor.SaveDocument();
            TestAssert.True(editor.Versions.Head == middle);
            Change("Middle", "Latest");
            editor.SaveDocument();
            Wait();
            var latest = File.ReadAllBytes(path);
            TestAssert.True(editor.Versions.Saved.Length == 3);
            TestAssert.True(Restore(start) && editor.HasUnsavedChanges && editor.Studio.Boxes.Count == 0, editor.RecognitionMessage);
            AssertDisk(latest);
            Step(true, "Latest");
            TestAssert.True(!editor.HasUnsavedChanges);
            Step(false, "Original A");
            Step(true, "Latest");
            Step(true, "Middle");
            Step(false, "Latest");
            AssertDisk(latest);
            // MainWindow reuses its first editor after closing the last tab.
            TestAssert.True(editor.TryCloseDocument(new Prompt(UnsavedChangesDecision.Cancel)));
            editor.OpenDocumentDeferredAsync(path).GetAwaiter().GetResult();
            editor.ActiveVersions.GetAwaiter().GetResult();
            editor.SelectTool(EditorToolKind.Select);
            editor.EnterPdfEditing();
            Wait();
            Step(true, "Middle");
            Step(false, "Latest");
            AssertDisk(latest);
            Open();
            TestAssert.True(editor.Versions?.Saved.Length == 3 && !editor.HasUnsavedChanges);
            Step(true, "Middle");
            Step(true, "Original A");
            TestAssert.True(!editor.CanUndo && editor.HasUnsavedChanges);
            Step(false, "Middle");
            Step(false, "Latest");
            TestAssert.True(!editor.CanRedo && !editor.HasUnsavedChanges);
            AssertDisk(latest);

            Change("Latest", "Draft", false);
            TestAssert.True(editor.SaveRecoveryPointAsync().GetAwaiter().GetResult(), editor.VersionMessage);
            TestAssert.True(editor.HasDraftChanges && editor.BoxDraft?.Text == "Draft" && editor.Studio.Boxes.Single().Text == "Latest");
            TestAssert.True(!Restore(middle) && editor.HasDraftChanges);
            var draft = editor.Versions!.Recovery!;
            var folder = new LocalVersionStore(path).DirectoryPath;
            foreach (var file in Directory.GetFiles(folder))
            {
                var raw = File.ReadAllBytes(file);
                TestAssert.True(raw.AsSpan().IndexOf("%PDF-"u8) < 0 && raw.AsSpan().IndexOf("Draft"u8) < 0
                    && raw.AsSpan().IndexOf("private lesson"u8) < 0 && !file.Contains("private lesson"));
            }
            AssertDisk(latest);
            Open();
            TestAssert.True(editor.HasPendingRecovery && editor.Studio.Boxes.Single().Text == "Latest");
            editor.SaveDocument();
            TestAssert.True(editor.Versions?.Recovery == draft && editor.HasPendingRecovery);
            TestAssert.True(editor.TryCloseDocument(new Prompt(UnsavedChangesDecision.DontSave)));
            Open();
            TestAssert.True(editor.HasPendingRecovery && Restore(draft) && editor.HasUnsavedChanges, editor.RecognitionMessage);
            TestAssert.True(editor.EditBlocks.Any(b => b.TextBox?.Text == "Draft"));
            AssertDisk(latest);
            Step(true, "Latest");
            Step(false, "Draft");
            editor.SaveDocument();
            TestAssert.True(editor.Versions!.Recovery == null && !editor.HasUnsavedChanges);
            Open();
            TestAssert.True(editor.Studio.Boxes.Single().Text == "Draft");
            Step(true, "Latest");
            editor.SaveDocument();
            Open();
            TestAssert.True(editor.Studio.Boxes.Single().Text == "Latest" && editor.Versions?.Saved.Length == 5);
            var reversed = File.ReadAllBytes(path);
            Change("Latest", "Discard", false);
            TestAssert.True(editor.SaveRecoveryPointAsync().GetAwaiter().GetResult());
            TestAssert.True(!editor.TryCloseDocument(new Prompt(UnsavedChangesDecision.Cancel)) && editor.Versions!.Recovery != null);
            TestAssert.True(editor.TryCloseDocument(new Prompt(UnsavedChangesDecision.DontSave)));
            Open();
            TestAssert.True(editor.Versions!.Recovery == null);
            AssertDisk(reversed);
            File.WriteAllBytes(path, original);
            TestAssert.True(!Restore(middle), "external file replacement must block restore");
            AssertDisk(original);
            Open();
            TestAssert.True(!editor.CanUndo && editor.VersionMessage != null && editor.Versions == null && editor.HasLocalVersions);
            File.WriteAllBytes(path, reversed);
            Open();
            string blob = Path.Combine(folder, middle.Id.ToString("N") + ".ivp");
            var damaged = File.ReadAllBytes(blob);
            damaged[^4] ^= 0x2D;
            File.WriteAllBytes(blob, damaged);
            TestAssert.True(!Restore(middle) && !editor.HasUnsavedChanges && editor.EditBlocks.Any(b => b.TextBox?.Text == "Latest"));
            AssertDisk(reversed);
            var userFile = Path.Combine(folder, "keep.txt");
            File.WriteAllText(userFile, "unrelated");
            TestAssert.True(editor.SetLocalVersionsAsync(false).GetAwaiter().GetResult());
            TestAssert.True(File.ReadAllText(userFile) == "unrelated" && Directory.GetFiles(folder).Length == 1);
            Open();
            TestAssert.True(!editor.HasLocalVersions && editor.Versions == null && !editor.CanUndo);
            var store = new LocalVersionStore(path);
            VersionJournal? journal = null;
            for (var i=0; i<12; i++)
                journal = store.RecordAsync(journal, Encoding.UTF8.GetBytes("bounded-" + i), 1, 1, false).GetAwaiter().GetResult();
            TestAssert.True(journal?.Saved.Length == LocalVersionStore.MaxPoints &&
                Directory.GetFiles(folder, "*.ivp").Length == LocalVersionStore.MaxPoints);
            TestAssert.True(!Directory.GetFiles(folder, "*.writing").Any());
            var shared = journal!;
            var another = new LocalVersionStore(path);
            var race = new[]
            {
                store.RecordAsync(shared, Encoding.UTF8.GetBytes("window one"), 1, 1, true),
                another.RecordAsync(shared, Encoding.UTF8.GetBytes("window two"), 1, 1, true)
            };
            int committed = 0, blocked = 0;
            foreach (var attempt in race)
            {
                try { _ = attempt.GetAwaiter().GetResult(); committed++; }
                catch (InvalidOperationException) { blocked++; }
            }
            TestAssert.True(committed == 1 && blocked == 1 && Directory.GetFiles(folder, "*.ivp").Length == 9,
                "a stale window replaced a newer draft");
            bool tooLarge = false;
            try
            {
                _ = store.RecordAsync(shared, new byte[LocalVersionStore.Limit + 1], 1, 1, false).GetAwaiter().GetResult();
            }
            catch (InvalidDataException) { tooLarge = true; }
            TestAssert.True(tooLarge);
            AssertDisk(reversed);
            Console.WriteLine("VERSIONS encrypted opt-in, original + 2 saves, live/cold undo and redo, pending text recovery, discard, conflict, corruption and retention OK");
        }
        finally
        {
            AppContext.SetData("Inkboard.VersionsPath", prior);
            temp.Delete(true);
        }
    }
}
