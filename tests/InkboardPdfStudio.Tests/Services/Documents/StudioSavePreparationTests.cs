using System.IO;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using iText.Kernel.Pdf;
using Preparation = InkboardPdfStudio.Services.Documents.PdfHandwritingPersistenceService.Preparation;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioSavePreparationTests
{
    private static void BufferBoundaries()
    {
        const int unit = 512 * 1024;
        var input = new byte[3 * unit + 19];
        new Random(7128).NextBytes(input);
        Stream? retained = null;
        foreach (var length in new[] { 1, unit - 1, unit, unit + 1, 3 * unit, input.Length })
        {
            var data = PreparedPdfBuffer.Compose(writer =>
            {
                retained = writer;
                writer.WriteByte(input[0]);
                if (length > 2) writer.Write(input, 1, length - 2);
                if (length > 1) writer.Write(input.AsSpan(length - 1, 1));
                writer.Write(ReadOnlySpan<byte>.Empty);
                TestAssert.True(writer.Position == length && writer.Length == length);
            }, () => false);
            TestAssert.True(!retained!.CanWrite);
            try { retained.WriteByte(7); throw new Exception("Writable after completion"); }
            catch (ObjectDisposedException) { }
            var copy = data.Copy();
            TestAssert.True(copy.AsSpan().SequenceEqual(input.AsSpan(0, length)));
            copy[0] ^= 4;
            using var target = new MemoryStream();
            data.WriteTo(target);
            TestAssert.True(target.ToArray().AsSpan().SequenceEqual(input.AsSpan(0, length)));
        }
        try
        {
            var checks = 0;
            PreparedPdfBuffer.Compose(sink => sink.Write(input), () => ++checks >= 2);
            throw new Exception("Obsolete output accepted");
        }
        catch (OperationCanceledException) { }
        try
        {
            PreparedPdfBuffer.Compose(sink =>
            {
                for (var i = 0; i < PdfFileRevision.MaxComparisonBytes / unit; i++)
                    sink.Write(input.AsSpan(0, unit));
                TestAssert.True(sink.Length == PdfFileRevision.MaxComparisonBytes);
                sink.WriteByte(3);
            }, () => false);
            throw new Exception("Oversize preview accepted");
        }
        catch (NotSupportedException) { }
        var before = GC.GetAllocatedBytesForCurrentThread();
        var composed = PreparedPdfBuffer.Compose(sink =>
        {
            for (var i = 0; i < 32; i++) sink.Write(input.AsSpan(0, unit));
            sink.WriteByte(1);
        }, () => false);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        TestAssert.True(bytes < 17L * 1024 * 1024);
        var writes = GC.GetAllocatedBytesForCurrentThread();
        composed.WriteTo(Stream.Null);
        writes = GC.GetAllocatedBytesForCurrentThread() - writes;
        TestAssert.True(writes < 1024);
        Console.WriteLine($"PASS PREPARE BUFFER precise tails, discard, size limit, independent copy, synthetic length={32 * unit + 1} build={bytes} null-write={writes}");
    }

    internal static void Run()
    {
        BufferBoundaries();
        var directory = Directory.CreateTempSubdirectory("inkboard-save-preparation-");
        try
        {
            var path = Path.Combine(directory.FullName, "lecture.pdf");
            var tag = new PdfName("TestResource");
            var payload = new byte[4 * 1024 * 1024];
            new Random(16463).NextBytes(payload);
            byte[] Make(string title, int pages = 1)
            {
                using var output = new MemoryStream();
                using (var pdf = new PdfDocument(new PdfWriter(output)))
                {
                    var stream = new PdfStream(payload);
                    stream.SetCompressionLevel(CompressionConstants.NO_COMPRESSION);
                    stream.MakeIndirect(pdf);
                    pdf.GetDocumentInfo().SetTitle(title);
                    pdf.AddNewPage().GetPdfObject().Put(tag, stream);
                    if (pages == 2) pdf.AddNewPage();
                }
                return output.ToArray();
            }

            var original = Make("Before");
            File.WriteAllBytes(path, original);
            var input = Make("Moved");
            var strokes = new StrokeCollection();
            for (var i = 0; i < 100; i++)
                strokes.Add(new Stroke(new StylusPointCollection { new StylusPoint(40, 30 + i * 5), new StylusPoint(95, 36 + i * 5) }));
            var box = new PdfTextBox("box", 1, "NEW", 75, 82, 100, 18, PdfTextStyle.Default) { Modified = true };
            var revision = new PdfFileRevision(original, 1);
            var writer = new PdfHandwritingPersistenceService();
            HandwritingDocumentState Capture() => new(path, [InkSnapshotCache.Capture(strokes, 1, 595, 842)],
                Shapes: [new(1, 32, 51, 80, 12)], TextStudio: new([], [box]))
            {
                FileRevision = revision,
                EditedContent = Task.FromResult(input),
                PictureAssets = new Dictionary<string, System.Windows.Media.Imaging.BitmapSource>()
            };

            TestAssert.True(!InkSnapshotCache.CanShare(strokes, 1, 595, 842));
            var state = Capture();
            TestAssert.True(InkSnapshotCache.CanShare(strokes, 1, 595, 842) && !InkSnapshotCache.CanShare(strokes, 1, 600, 800));
            TestAssert.True(!Preparation.SuitableSize(4194303) && Preparation.SuitableSize(4194304) &&
                Preparation.SuitableSize(24 * 1024 * 1024) && !Preparation.SuitableSize(24 * 1024 * 1024 + 1));
            TestAssert.True(Preparation.Start(state, 2) == null);
            TestAssert.True(Preparation.Start(state with { Pages = [state.Pages[0] with { }] }, 1) == null);
            TestAssert.True(Preparation.Start(state with { FileRevision = new(original) }, 1) == null);
            TestAssert.True(Preparation.Start(state with { PictureAssets = null }, 1) == null);
            TestAssert.True(Preparation.Start(state with { EditedContent = Task.FromResult(new byte[2048]) }, 1) == null);
            TestAssert.True(Preparation.Start(state with
            {
                TextStudio = new([new("x", 1, PdfTextMarkKind.Highlight, Colors.Red, [])], [box])
            }, 1) == null);

            Preparation Start(HandwritingDocumentState source, bool success = true)
            {
                var prep = Preparation.Start(source, 1) ?? throw new Exception("preparation was not scheduled");
                prep.Completion.GetAwaiter().GetResult();
                TestAssert.True(prep.Ready == success);
                return prep;
            }
            Start(state with { EditedContent = Task.FromResult(Make("Wrong count", 2)) }, false);
            var rejected = Start(state);
            rejected.Discard();
            TestAssert.True(!rejected.Ready);

            CheckIdleVersion(directory.FullName, state, original);
            var job = Start(state);
            var candidate = Capture() with { PendingWrite = job };
            var draft = PdfHandwritingPersistenceService.RecoveryBytes(candidate, input, 1);
            var draftCopy = PdfHandwritingPersistenceService.RecoveryBytes(candidate, input, 1);
            TestAssert.True(!ReferenceEquals(draft, draftCopy) && draft.AsSpan().SequenceEqual(draftCopy));
            draftCopy[8] ^= 1;
            TestAssert.True(directory.GetFiles().Length == 1 && FileContent.Matches(path, original));

            // Identical lengths, timestamp, number of strokes and user-visible state
            // must not mask a concurrent write, even with a complete candidate.
            var other = original.ToArray();
            other[11] ^= 1;
            var utc = File.GetLastWriteTimeUtc(path);
            File.WriteAllBytes(path, other);
            File.SetLastWriteTimeUtc(path, utc);
            var ticket = revision.Current;
            try { writer.SaveEditableState(path, candidate); throw new Exception("external change was lost"); }
            catch (InvalidOperationException ex) when (ex.Message.Contains("其他程序")) { }
            TestAssert.Same(ticket, revision.Current);
            TestAssert.True(FileContent.Matches(path, other));
            File.WriteAllBytes(path, original);
            writer.SaveEditableState(path, candidate);
            TestAssert.True(FileContent.Matches(path, draft));
            using (var check = new PdfDocument(new PdfReader(path)))
            {
                TestAssert.Equal("Moved", check.GetDocumentInfo().GetTitle());
                TestAssert.True(!check.GetTrailer().ContainsKey(PdfName.Prev));
                var annotations = check.GetPage(1).GetAnnotations();
                TestAssert.Equal(101, annotations.Count);
                TestAssert.Equal(100, annotations.Count(a => PdfName.Ink.Equals(a.GetSubtype())));
                TestAssert.Equal(1, annotations.Count(InkboardPdfStudio.Services.Text.PdfMarkupWriter.IsShape));
                TestAssert.True(payload.AsSpan().SequenceEqual(check.GetPage(1).GetPdfObject().GetAsStream(tag).GetBytes()));
            }

            // The same token cannot be used for a later accepted checkpoint.
            TestAssert.True(!draft.AsSpan().SequenceEqual(PdfHandwritingPersistenceService.RecoveryBytes(candidate, input, 1)));
            var exact = Start(Capture());
            strokes[4].Transform(new Matrix(1, 0, 0, 1, 27, 0), false);
            TestAssert.True(!InkSnapshotCache.CanShare(strokes, 1, 595, 842));
            writer.SaveEditableState(path, Capture() with { PendingWrite = exact });
            var saved = writer.LoadEditableState(path);
            TestAssert.Equal(67d, saved.Pages[0].Strokes[4].Points[0].X);
            TestAssert.Equal(100, saved.Pages[0].Strokes.Count);

            var next = Start(Capture());
            box = box with { X = 82, Text = "NOW" };
            writer.SaveEditableState(path, Capture() with { PendingWrite = next, Shapes = [new(1, 60, 51, 80, 12)] });
            saved = writer.LoadEditableState(path);
            TestAssert.Equal("NOW", saved.TextStudio!.Boxes.Single().Text);
            TestAssert.Equal(82d, saved.TextStudio.Boxes.Single().X);
            TestAssert.Equal(60d, saved.Shapes!.Single().X);

            var moved = Start(Capture());
            input = Make("Final");
            writer.SaveEditableState(path, Capture() with { PendingWrite = moved });
            using (var check = new PdfDocument(new PdfReader(path)))
                TestAssert.Equal("Final", check.GetDocumentInfo().GetTitle());
            TestAssert.True(directory.GetFiles().Length == 1);
            Console.WriteLine("PASS PREPARE no speculative writes, exact draft, full rewrite, guarded external change, stale ink, text, shape, revision and input");
        }
        finally { directory.Delete(true); }
    }

    private static void CheckIdleVersion(string folder, HandwritingDocumentState capture, byte[] original)
    {
        var area = Directory.CreateDirectory(Path.Combine(folder, "isolated")).FullName;
        var previous = AppContext.GetData("Inkboard.VersionsPath");
        try
        {
            var home = Path.Combine(area, "history");
            AppContext.SetData("Inkboard.VersionsPath", home);
            var path = Path.Combine(area, "version.pdf");
            File.WriteAllBytes(path, original);
            var revision = new PdfFileRevision(original, 1);
            var session = new LocalVersionSession(path, revision.Snapshot);
            var store = session.Store;
            session.EnableAsync(revision.Current, 1, 1).GetAwaiter().GetResult();
            var before = revision.Current;
            var first = session.Journal!;
            var state = capture with { SourcePath = path, FileRevision = revision };
            var early = new LocalVersionStore.IdleCopy(store, first);
            var idle = Preparation.Start(state, 1, early)!;
            idle.Completion.GetAwaiter().GetResult();
            early.Completion.GetAwaiter().GetResult();
            idle.PreferReadback();
            TestAssert.True(idle.Ready && idle.VersionReady && early.Ready);
            TestAssert.True(FileContent.Matches(path, original) && first.Saved.Length == 1 &&
                Directory.GetFiles(store.DirectoryPath, "*.ivp").Length == 1 &&
                !Directory.GetFiles(store.DirectoryPath, "*.writing").Any());
            var hand = new LocalVersionStore.Reservation(store, first);
            var writer = new PdfHandwritingPersistenceService();
            writer.SaveEditableState(path, state with { PendingWrite = idle, VersionWrite = hand });
            TestAssert.True(!hand.Used && !hand.UsedIdle);
            session.Saved(before, revision.Current, 1, 1, hand);
            TestAssert.True(hand.Used && hand.UsedIdle && session.Enabled);
            var saved = File.ReadAllBytes(path);
            var after = session.Journal!;
            var contents = store.ReadPointAsync(after, after.Head).GetAwaiter().GetResult();
            TestAssert.True(contents.AsSpan().SequenceEqual(saved) && after.Saved.Length == 2);
            TestAssert.True(store.ReadPointAsync(after, first.Head).GetAwaiter().GetResult().AsSpan().SequenceEqual(original));

            var buffer = PreparedPdfBuffer.Compose(s => s.Write(original), () => false);
            var prompt = new LocalVersionStore.IdleCopy(store, after);
            prompt.PreferReadback();
            var inspected = 0;
            prompt.Start(buffer, () => { Interlocked.Increment(ref inspected); return false; });
            prompt.Completion.GetAwaiter().GetResult();
            TestAssert.True(inspected == 0 && !prompt.Ready && !prompt.Matches(store, after));
            var foreground = new LocalVersionStore.Reservation(store, after);
            foreground.Offer(prompt);
            var readback = PdfFileRevision.Checkpoint.FromBytes(original, null);
            foreground.Start(readback);
            foreground.Completion.GetAwaiter().GetResult();
            var exact = foreground.Take(store, after, original, LocalVersionStore.Digest(original));
            TestAssert.True(exact.HasValue && foreground.Used && !foreground.UsedIdle);
            TestAssert.True(foreground.Take(store, after, original, LocalVersionStore.Digest(original)) == null);
            TestAssert.True(FileContent.Matches(path,saved) && session.Journal == after);
            Console.WriteLine("PASS FOREGROUND first save uses readback once, late request keeps prepared version, no extra input copy");
            LocalVersionStore.IdleCopy Begin(bool obsolete = false)
            {
                var copy = new LocalVersionStore.IdleCopy(store, after);
                copy.Start(buffer, () => obsolete);
                copy.Completion.GetAwaiter().GetResult();
                TestAssert.True(copy.Ready == !obsolete);
                return copy;
            }
            var valid = Begin();
            TestAssert.True(!valid.Matches(new LocalVersionStore(path), after) && !valid.Matches(store, first));
            TestAssert.True(!Begin(true).Ready);
            var changed = (byte[])original.Clone();
            changed[changed.Length/2] ^= 1;
            var stale = new LocalVersionStore.Reservation(store, after);
            stale.Offer(valid);
            var checkpoint = PdfFileRevision.Checkpoint.FromBytes(changed, null);
            stale.Start(checkpoint);
            var digest = LocalVersionStore.Digest(changed);
            TestAssert.True(stale.Take(store, after, changed, digest) == null && !stale.Used && !stale.UsedIdle);
            var failed = new LocalVersionStore.Reservation(store, after);
            failed.Offer(valid);
            try
            {
                PdfFileTransaction.Write(path, path, temp => File.WriteAllBytes(temp, original),
                    _ => throw new InvalidDataException("stop at verification"), revision: revision, recording: failed);
                throw new Exception("File replacement despite failure");
            }
            catch (InvalidDataException ex) when (ex.Message == "stop at verification") { }
            failed.Completion.GetAwaiter().GetResult();
            TestAssert.True(!failed.Used && !failed.UsedIdle && FileContent.Matches(path,saved));
            var other = new LocalVersionStore(path);
            var draft = other.RecordAsync(after, original, 1, 1, true).GetAwaiter().GetResult();
            TestAssert.True(!valid.Matches(store,draft));
            var unclaimed = new LocalVersionStore.IdleCopy(store,draft);
            unclaimed.Start(buffer, () => false);
            unclaimed.Completion.GetAwaiter().GetResult();
            TestAssert.True(!unclaimed.Ready && Directory.GetFiles(store.DirectoryPath, "*.ivp").Length == 3);
            var denied = new LocalVersionStore.Reservation(store, after);
            denied.Offer(valid);
            denied.Start(PdfFileRevision.Checkpoint.FromBytes(original,null));
            try
            {
                store.RecordAsync(after, original, 1, 1, false, reservation: denied).GetAwaiter().GetResult();
                throw new Exception("Overwrote incompatible recovery");
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("另一个窗口")) { }
            TestAssert.True(!denied.Used && !denied.UsedIdle && !Directory.GetFiles(store.DirectoryPath,"*.writing").Any());
            TestAssert.True(store.ReadPointAsync(draft, draft.Recovery!).GetAwaiter().GetResult().AsSpan().SequenceEqual(original));
            Console.WriteLine("PASS IDLE VERSION no speculative disk writes, equivalent head, exact recovered bytes, obsolete, stale, mismatch, draft and verification failure");
        }
        finally { AppContext.SetData("Inkboard.VersionsPath",previous); }
    }
}
