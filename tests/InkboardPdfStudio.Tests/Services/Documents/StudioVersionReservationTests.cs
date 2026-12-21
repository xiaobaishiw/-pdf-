using System.IO;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioVersionReservationTests
{
    internal static void Run()
    {
        var scope = Directory.CreateTempSubdirectory("inkboard-version-transaction-");
        var prior = AppContext.GetData("Inkboard.VersionsPath");
        try
        {
            AppContext.SetData("Inkboard.VersionsPath", Path.Combine(scope.FullName, "vault"));
            var path = Path.Combine(scope.FullName, "lecture.pdf");
            var resource = new byte[4 * 1024 * 1024];
            new Random(8414).NextBytes(resource);
            byte[] Make(string title)
            {
                using var data = new MemoryStream();
                using (var pdf = new PdfDocument(new PdfWriter(data)))
                {
                    var stream = new PdfStream(resource);
                    stream.SetCompressionLevel(CompressionConstants.NO_COMPRESSION);
                    stream.MakeIndirect(pdf);
                    pdf.GetDocumentInfo().SetTitle(title);
                    pdf.AddNewPage().GetPdfObject().Put(new PdfName("LargeResource"), stream);
                }
                return data.ToArray();
            }

            var initial = Make("Before");
            File.WriteAllBytes(path, initial);
            var revision = new PdfFileRevision(initial, 1);
            var session = new LocalVersionSession(path, revision.Snapshot);
            var store = session.Store;
            session.EnableAsync(revision.Current, 1, 1).GetAwaiter().GetResult();
            var first = session.Journal!;
            string[] Files() => Directory.GetFiles(store.DirectoryPath, "*.ivp");
            var before = revision.Current;
            var next = Make("Saved");
            var failed = new LocalVersionStore.Reservation(store, first);
            try
            {
                PdfFileTransaction.Write(path, path, temp => File.WriteAllBytes(temp, next),
                    _ => throw new InvalidDataException("test output failure"), revision: revision, recording: failed);
                throw new Exception("Saved after verification failure.");
            }
            catch (InvalidDataException ex) when (ex.Message == "test output failure") { }
            failed.Completion.GetAwaiter().GetResult();
            TestAssert.Same(before, revision.Current);
            TestAssert.True(!failed.Used && FileContent.Matches(path, initial) && Files().Length == 1);
            TestAssert.True(store.ReadAsync(revision.Snapshot).GetAwaiter().GetResult()!.Head == first.Head);

            var pending = new LocalVersionStore.Reservation(store, first);
            var storage = new PdfHandwritingPersistenceService();
            var state = new HandwritingDocumentState(path, [])
            {
                FileRevision = revision, EditedContent = Task.FromResult(next), VersionWrite = pending,
                PictureAssets = new Dictionary<string, System.Windows.Media.Imaging.BitmapSource>()
            };
            storage.SaveEditableState(path, state);
            TestAssert.True(!pending.Used && Files().Length == 1 && first.Head == session.Journal!.Head);
            session.Saved(before, revision.Current, 1, 1, pending);
            var second = session.Journal!;
            var saved = File.ReadAllBytes(path);
            TestAssert.True(session.Enabled && pending.Used && Files().Length == 2 && second.Saved.Length == 2, session.Problem);
            TestAssert.True(!FileContent.Matches(Path.Combine(store.DirectoryPath, second.Head.Id.ToString("N") + ".ivp"), saved));
            byte[] Read(VersionJournal log, VersionPoint point) => store.ReadPointAsync(log, point).GetAwaiter().GetResult();
            TestAssert.True(saved.AsSpan().SequenceEqual(Read(second, second.Head)));
            TestAssert.True(initial.AsSpan().SequenceEqual(Read(second, first.Head)));

            // A second process has committed a recovery point. A stale reservation
            // cannot move that point or publish a PDF against the old head.
            var other = new LocalVersionStore(path);
            var entry = new LocalVersionStore.Reservation(store, second);
            var proposed = PdfFileRevision.Checkpoint.FromBytes(next, null);
            entry.Start(proposed);
            var draft = other.RecordAsync(second, initial, 1, 1, true).GetAwaiter().GetResult();
            entry.Completion.GetAwaiter().GetResult();
            try
            {
                store.RecordAsync(second, next, 1, 1, false, reservation: entry).GetAwaiter().GetResult();
                throw new Exception("Published against a stale journal.");
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("另一个窗口")) { }
            TestAssert.True(!entry.Used && Files().Length == 3 && Read(draft, draft.Recovery!).AsSpan().SequenceEqual(initial));

            // Even a buffer changed in-place with the exact same length must be
            // written from the current bytes, not a speculative protection result.
            var stale = new LocalVersionStore.Reservation(store, draft);
            var mutated = Make("AAAA");
            var different = Make("BBBB");
            TestAssert.Equal(mutated.Length, different.Length);
            stale.Start(PdfFileRevision.Checkpoint.FromBytes(mutated, null));
            stale.Completion.GetAwaiter().GetResult();
            different.CopyTo(mutated, 0);
            var last = store.RecordAsync(draft, mutated, 1, 1, false, keepExistingDraft: true, reservation: stale)
                .GetAwaiter().GetResult();
            TestAssert.True(!stale.Used && last.Recovery == draft.Recovery && Files().Length == 4);
            TestAssert.True(Read(last, last.Head).AsSpan().SequenceEqual(different));
            TestAssert.True(Read(last, draft.Recovery!).AsSpan().SequenceEqual(initial));
            TestAssert.True(Read(last, second.Head).AsSpan().SequenceEqual(saved));
            TestAssert.True(FileContent.Matches(path, saved) && !Directory.GetFiles(store.DirectoryPath, "*.writing").Any());
            Console.WriteLine("PASS VERSION parallel readback, deferred commit, reject failed save, changed bytes and stale writer, preserve draft and two previous PDFs");

            // Index replacement can fail after PDF replacement. Keep the PDF, report the
            // unavailable version, clean only the unpublished blob and retain prior history.
            var lockedPath = Path.Combine(scope.FullName, "locked-index.pdf");
            File.WriteAllBytes(lockedPath, initial);
            var disk = new PdfFileRevision(initial, 1);
            var locked = new LocalVersionSession(lockedPath, disk.Snapshot);
            locked.EnableAsync(disk.Current, 1, 1).GetAwaiter().GetResult();
            var priorHead = locked.Journal!;
            var home = locked.Store.DirectoryPath;
            var checkpoint = disk.Current;
            var job = new LocalVersionStore.Reservation(locked.Store, priorHead);
            storage.SaveEditableState(lockedPath, state with { SourcePath = lockedPath, FileRevision = disk, VersionWrite = job });
            var committed = File.ReadAllBytes(lockedPath);
            using (File.Open(Path.Combine(home, "timeline.ivx"), FileMode.Open, FileAccess.Read, FileShare.Read))
                locked.Saved(checkpoint, disk.Current, 1, 1, job);
            TestAssert.True(job.Used && !locked.Enabled && locked.Problem?.Contains("PDF 已保存") == true);
            TestAssert.True(!committed.AsSpan().SequenceEqual(initial) && FileContent.Matches(lockedPath, committed));
            TestAssert.True(Directory.GetFiles(home, "*.ivp").Length == 1 && !Directory.GetFiles(home, "*.writing").Any());
            TestAssert.True(initial.AsSpan().SequenceEqual(locked.Store.ReadPointAsync(priorHead, priorHead.Head).GetAwaiter().GetResult()));
            Console.WriteLine("PASS VERSION locked index, committed PDF retained, earlier checkpoint readable, no partial recording");
        }
        finally
        {
            AppContext.SetData("Inkboard.VersionsPath", prior);
            scope.Delete(true);
        }
    }
}
