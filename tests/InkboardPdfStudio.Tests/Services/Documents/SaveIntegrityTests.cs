using System.IO;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Views.Controls;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class SaveIntegrityTests
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("inkboard-save-integrity-");
        try
        {
            ChangedStrokesInvalidateSaveAndHistorySnapshots();
            SaveAndCheckExternalChanges(Path.Combine(folder.FullName, "ink.pdf"));
            CheckNativeContent(Path.Combine(folder.FullName, "text.pdf"));
            CheckNotesAfterContentChanges(Path.Combine(folder.FullName, "after.pdf"));
            CheckBoundedInkAdditions(Path.Combine(folder.FullName, "additions.pdf"));
            CheckTransactionRollback(Path.Combine(folder.FullName, "rollback.pdf"));
            CheckWhiteboard(Path.Combine(folder.FullName, "board.inkboard"));
            TestAssert.True(!folder.EnumerateFiles().Any(f => f.Name.Contains(".tmp", StringComparison.Ordinal)));
        }
        finally { folder.Delete(true); }
    }

    private static Stroke Line(double x) => new(new StylusPointCollection
    {
        new StylusPoint(x, 80, .4f), new StylusPoint(x + 35, 100, .65f), new StylusPoint(x + 72, 84, .9f)
    });

    private static void ChangedStrokesInvalidateSaveAndHistorySnapshots()
    {
        var strokes = new StrokeCollection { Line(50), Line(120) };
        HandwritingPageState Capture() => InkSnapshotCache.Capture(strokes, 1, 595, 842);
        var initial = Capture();
        TestAssert.Same(initial, Capture());
        TestAssert.Same(initial.SerializedInk!, InkSnapshotCache.Encode(strokes)!);
        void CheckMutation(Action mutate)
        {
            var before = Capture();
            mutate();
            var after = Capture();
            TestAssert.True(!ReferenceEquals(before, after));
            TestAssert.Equal(HandwritingInkCodec.Encode(strokes), after.SerializedInk);
            TestAssert.Equal(strokes.Count, after.SerializedInkStrokeCount);
            TestAssert.Equal(strokes.Sum(s => s.StylusPoints.Count), after.SerializedInkPointCount);
        }

        CheckMutation(() => strokes[0].Transform(new Matrix(1, 0, 0, 1, 11, 16), false));
        TestAssert.Equal(61d, Capture().Strokes[0].Points[0].X);
        TestAssert.Equal(50d, initial.Strokes[0].Points[0].X, "A live gesture mutated an in-flight save.");
        CheckMutation(() => strokes[0].StylusPoints[1] = new StylusPoint(87, 125, .15f));
        CheckMutation(() => strokes[0].StylusPoints = Line(220).StylusPoints);
        CheckMutation(() => strokes[0].DrawingAttributes.Width = 12);
        CheckMutation(() => strokes[0].DrawingAttributes = new DrawingAttributes { Color = Colors.Red });
        CheckMutation(() => HandwritingLayer.SetStrokeAuthoredColor(strokes[0], Colors.DarkGreen));
        TestAssert.Equal(Colors.DarkGreen, Capture().Strokes[0].Color);
        CheckMutation(() => strokes[0] = Line(242));
        CheckMutation(() => strokes.Add(Line(388)));
        CheckMutation(() => strokes.RemoveAt(1));
        CheckMutation(() => strokes.AddPropertyData(Guid.NewGuid(), "collection"));
        TestAssert.Equal(2, InkSnapshotCache.Capture(strokes, 2, 300, 460).Strokes[0].PageNumber);
        TestAssert.Equal(595d, Capture().LayoutWidth);
        CheckMutation(strokes.Clear);
        TestAssert.True(InkSnapshotCache.Encode(strokes) is null);
        CheckMutation(() => strokes.Add(Line(42)));
    }

    private static void SaveAndCheckExternalChanges(string path)
    {
        using (var pdf = new PdfDocument(new PdfWriter(path)))
        {
            var page = pdf.AddNewPage();
            var foreign = new PdfTextAnnotation(new(1, 2, 5, 6));
            foreign.SetName(new PdfString("foreign"));
            page.AddAnnotation(foreign);
            pdf.AddNewPage();
        }
        var service = new PdfHandwritingPersistenceService();
        var revision = new PdfFileRevision(File.ReadAllBytes(path));
        var strokes = new StrokeCollection();
        var next = new StrokeCollection { Line(128) };
        HandwritingDocumentState State() => new(path, strokes.Count == 0 ? [] :
            [InkSnapshotCache.Capture(strokes, 1, 595, 842), InkSnapshotCache.Capture(next, 2, 595, 842)])
            { FileRevision = revision };

        string[] Names(int page)
        {
            using var pdf = new PdfDocument(new PdfReader(path));
            var all = pdf.GetPage(page).GetAnnotations();
            if (page == 1) TestAssert.True(all.Any(a => a.GetName()?.ToUnicodeString() == "foreign"));
            return all.Where(a => PdfMarkupWriter.Owned(a, PdfMarkupWriter.InkPrefix))
                .Select(a => a.GetName().ToUnicodeString()).ToArray();
        }

        void Save() => service.SaveEditableState(path, State());
        void NoWrite()
        {
            var unchanged = File.ReadAllBytes(path);
            var stamp = DateTime.UtcNow.AddYears(-1);
            File.SetLastWriteTimeUtc(path, stamp);
            var actual = File.GetLastWriteTimeUtc(path);
            Save();
            TestAssert.Equal(actual, File.GetLastWriteTimeUtc(path), "Unchanged save rewrote the PDF.");
            TestAssert.True(FileContent.Matches(path, unchanged));
            TestAssert.True(PdfFileTransaction.Hash(path).AsSpan().SequenceEqual(revision.Expected));
        }

        NoWrite();
        strokes.Add(Line(30));
        Save();
        var original = Names(1).Single();
        var other = Names(2).Single();
        NoWrite();
        strokes.Add(Line(130));
        Save();
        var names = Names(1);
        TestAssert.Equal(2, names.Length);
        TestAssert.Equal(original, names[0], "An unchanged stroke was regenerated.");
        TestAssert.Equal(other, Names(2).Single(), "An unchanged page was regenerated.");
        strokes[1].DrawingAttributes.Color = Colors.Blue;
        strokes[1].Transform(new Matrix(1, 0, 0, 1, 60, 0), false);
        Save();
        TestAssert.Equal(original, Names(1)[0]);
        TestAssert.True(names[1] != Names(1)[1]);
        var changed = service.LoadEditableState(path).Pages[0].Strokes[1];
        TestAssert.Equal(Colors.Blue, changed.Color);
        TestAssert.Equal(190d, changed.Points[0].X);
        strokes.RemoveAt(0);
        Save();
        TestAssert.Equal(1, Names(1).Length);
        strokes.Clear();
        Save();
        TestAssert.Equal(0, Names(1).Length);
        TestAssert.Equal(0, Names(2).Length);
        NoWrite();

        var modified = File.ReadAllBytes(path);
        var timestamp = File.GetLastWriteTimeUtc(path);
        modified[10] ^= 1;
        File.WriteAllBytes(path, modified);
        File.SetLastWriteTimeUtc(path, timestamp);
        ExpectConflict(Save);
        TestAssert.True(FileContent.Matches(path, modified), "A repeated save overwrote an external edit.");
        strokes.Add(Line(42));
        ExpectConflict(Save);
        TestAssert.True(FileContent.Matches(path, modified));
    }

    private static void CheckBoundedInkAdditions(string path)
    {
        var bytes = new byte[4 * 1024 * 1024];
        new Random(92117).NextBytes(bytes);
        var key = new PdfName("UnrelatedTestResource");
        using (var pdf = new PdfDocument(new PdfWriter(path)))
        {
            var resource = new PdfStream(bytes);
            resource.SetCompressionLevel(CompressionConstants.NO_COMPRESSION);
            resource.MakeIndirect(pdf);
            pdf.AddNewPage().GetPdfObject().Put(key, resource);
            pdf.AddNewPage();
        }
        var writer = new PdfHandwritingPersistenceService();
        var first = new StrokeCollection { Line(53), Line(139) };
        var initial = new HandwritingDocumentState(path, [InkSnapshotCache.Capture(first, 1, 595, 842)]);
        writer.SaveEditableState(path, initial);
        var source = File.ReadAllBytes(path);
        var revision = new PdfFileRevision(source);
        var restored = writer.LoadEditableState(path);
        PdfHandwritingPersistenceService.RecordOpened(revision, restored);
        var additions = new StrokeCollection();
        HandwritingDocumentState State() => restored with
        {
            FileRevision = revision,
            Pages = [restored.Pages[0], InkSnapshotCache.Capture(additions, 2, 595, 842)]
        };
        long originalXref;
        using (var pdf = new PdfDocument(new PdfReader(path))) originalXref = pdf.GetReader().GetLastXref();
        for (var i = 0; i < 4; i++)
        {
            additions.Add(Line(33 + 42 * i));
            writer.SaveEditableState(path, State());
            var size = new FileInfo(path).Length;
            writer.SaveEditableState(path, State());
            TestAssert.Equal(size, new FileInfo(path).Length);
            TestAssert.True(File.ReadAllBytes(path).AsSpan().StartsWith(source));
            TestAssert.Equal(i + 1, writer.LoadEditableState(path).Pages[1].Strokes.Count);
            using var pdf = new PdfDocument(new PdfReader(path));
            TestAssert.Equal(originalXref, pdf.GetTrailer().GetAsNumber(PdfName.Prev)?.LongValue() ?? -1L,
                "Incremental saves chained older revisions.");
            TestAssert.Equal(2, pdf.GetPage(1).GetAnnotations().Count);
            TestAssert.Equal(i + 1, pdf.GetPage(2).GetAnnotations().Count);
            TestAssert.Equal(1, pdf.GetAssociatedFiles().Size());
            TestAssert.Equal(1, pdf.GetCatalog().GetNameTree(PdfName.EmbeddedFiles).GetNames().Count);
            TestAssert.True(!pdf.GetReader().HasRebuiltXref());
        }
        additions.RemoveAt(0);
        writer.SaveEditableState(path, State());
        using (var pdf = new PdfDocument(new PdfReader(path)))
        {
            TestAssert.True(!pdf.GetTrailer().ContainsKey(PdfName.Prev), "Eraser left previous PDF revisions.");
            TestAssert.Equal(3, pdf.GetPage(2).GetAnnotations().Count);
            TestAssert.True(bytes.AsSpan().SequenceEqual(pdf.GetPage(1).GetPdfObject().GetAsStream(key).GetBytes()));
        }
        TestAssert.Equal(75d, writer.LoadEditableState(path).Pages[1].Strokes[0].Points[0].X);
    }

    private static void CheckNotesAfterContentChanges(string path)
    {
        var payload = new byte[4 * 1024 * 1024];
        new Random(17294).NextBytes(payload);
        var key = new PdfName("IndependentResource");
        byte[] Make(string title, bool external = false)
        {
            using var output = new MemoryStream();
            using (var pdf = new PdfDocument(new PdfWriter(output)))
            {
                var keep = new PdfStream(payload);
                keep.SetCompressionLevel(CompressionConstants.NO_COMPRESSION);
                keep.MakeIndirect(pdf);
                pdf.GetDocumentInfo().SetTitle(title);
                var page = pdf.AddNewPage();
                page.GetPdfObject().Put(key, keep);
                if (external) page.AddAnnotation(new PdfTextAnnotation(new iText.Kernel.Geom.Rectangle(10, 20, 30, 30))
                    .SetContents("Other application"));
            }
            return output.ToArray();
        }

        var original = Make("Before");
        File.WriteAllBytes(path, original);
        var revision = new PdfFileRevision(original);
        var strokes = new StrokeCollection { Line(41) };
        var service = new PdfHandwritingPersistenceService();
        byte[]? full = null;
        long xref = -1;
        var content = Make("After");
        string title = "After";
        bool external = false;
        void Save() => service.SaveEditableState(path, new(path, [InkSnapshotCache.Capture(strokes, 1, 595, 842)])
        {
            FileRevision = revision,
            EditedContent = Task.FromResult(content),
            PictureAssets = new Dictionary<string, System.Windows.Media.Imaging.BitmapSource>()
        });
        void Verify(bool append)
        {
            Save();
            var bytes = File.ReadAllBytes(path);
            using var pdf = new PdfDocument(new PdfReader(path));
            TestAssert.True(!pdf.GetReader().HasRebuiltXref() && !pdf.GetReader().HasFixedXref());
            TestAssert.Equal(title, pdf.GetDocumentInfo().GetTitle());
            var page = pdf.GetPage(1);
            TestAssert.True(payload.AsSpan().SequenceEqual(page.GetPdfObject().GetAsStream(key).GetBytes()));
            var annotations = page.GetAnnotations();
            TestAssert.Equal(strokes.Count + (external ? 1 : 0), annotations.Count);
            if (external) TestAssert.True(annotations.Any(a => a.GetContents()?.ToUnicodeString() == "Other application"));
            var saved = service.LoadEditableState(path);
            TestAssert.Equal(strokes.Count, saved.Pages.Single().Strokes.Count);
            TestAssert.Equal(strokes[0].StylusPoints[0].X, saved.Pages.Single().Strokes[0].Points[0].X);
            if (append)
            {
                TestAssert.True(full != null && bytes.AsSpan().StartsWith(full));
                TestAssert.Equal(xref, pdf.GetTrailer().GetAsNumber(PdfName.Prev)?.LongValue() ?? -1);
            }
            else
            {
                TestAssert.True(!pdf.GetTrailer().ContainsKey(PdfName.Prev), "A destructive edit kept the previous revision.");
                full = bytes;
                xref = pdf.GetReader().GetLastXref();
            }
            TestAssert.True(full!.AsSpan().SequenceEqual(revision.Current.Base!.Bytes));
        }

        Verify(false);
        for (int i = 0; i < 3; i++)
        {
            strokes.Add(Line(130 + 43 * i));
            Verify(true);
            var repeat = File.ReadAllBytes(path);
            Save();
            TestAssert.True(FileContent.Matches(path, repeat));
        }
        // Simultaneously change PDF content and add ink. Even with identical geometry the
        // new title must survive a later addition, without leaking an old PDF revision.
        content = Make(title = "Second edit");
        strokes.Add(Line(310));
        Verify(false);
        strokes.Add(Line(350));
        Verify(true);
        strokes.RemoveAt(2);
        Verify(false);
        strokes[0].Transform(new Matrix(1, 0, 0, 1, 4, 5), false);
        strokes.Add(Line(44));
        Verify(false);
        strokes[0].DrawingAttributes.Color = Colors.Blue;
        strokes.Add(Line(45));
        Verify(false);
        for (int i = 0; i < 129; i++) strokes.Add(Line(70 + i));
        Verify(false);
        strokes.Add(Line(355));
        Verify(true);
        content = Make(title = "Other annotation", external = true);
        Verify(false);
        strokes.Add(Line(359));
        Verify(false);
        content = original;
        title = "Before";
        external = false;
        Verify(false);
        strokes.Add(Line(360));
        Verify(true);
        var previous = File.GetLastWriteTimeUtc(path);
        var modified = File.ReadAllBytes(path);
        modified[19] ^= 1;
        File.WriteAllBytes(path, modified);
        File.SetLastWriteTimeUtc(path, previous);
        strokes.Add(Line(399));
        ExpectConflict(Save);
        TestAssert.True(FileContent.Matches(path, modified));
        Console.WriteLine("PASS NOTES bounded PDF additions after edits, content, colour, move, erase, limits, foreign annotation and conflict");
    }

    private static void CheckNativeContent(string path)
    {
        byte[] Create(string title)
        {
            using var stream = new MemoryStream();
            using (var pdf = new PdfDocument(new PdfWriter(stream)))
            {
                pdf.GetDocumentInfo().SetTitle(title);
                pdf.AddNewPage();
            }
            return stream.ToArray();
        }
        var original = Create("Original");
        File.WriteAllBytes(path, original);
        var service = new PdfHandwritingPersistenceService();
        var state = new HandwritingDocumentState(path, []) { FileRevision = new(original) };
        void Save(byte[] bytes, string title)
        {
            service.SaveEditableState(path, state with { EditedContent = Task.FromResult(bytes) });
            using var pdf = new PdfDocument(new PdfReader(path));
            TestAssert.Equal(title, pdf.GetDocumentInfo().GetTitle());
        }
        var edited = Create("Edited");
        Save(edited, "Edited");
        Save(original, "Original");
        Save(edited, "Edited");
    }

    private static void CheckTransactionRollback(string path)
    {
        StudioTextTests.CreateDocument(path);
        var original = File.ReadAllBytes(path);
        var revision = new PdfFileRevision(original);
        var before = revision.Snapshot;
        try
        {
            var tracker = new DocumentSaveProgress();
            try
            {
                PdfFileTransaction.Write(path, path, temp =>
                {
                    TestAssert.Equal(DocumentSaveStep.Document, tracker.Step);
                    File.WriteAllBytes(temp, original);
                }, _ =>
                {
                    TestAssert.Equal(DocumentSaveStep.Verifying, tracker.Step);
                    TestAssert.True(FileContent.Matches(path, original));
                    throw new InvalidDataException("verification failure");
                }, revision: revision, progress: tracker);
            }
            finally { TestAssert.Equal(DocumentSaveStep.Document, tracker.Step); }
            throw new InvalidOperationException("Failed validation unexpectedly saved.");
        }
        catch (InvalidDataException error) when (error.Message == "verification failure") { }
        TestAssert.True(FileContent.Matches(path, original));
        TestAssert.Same(before, revision.Snapshot);
        var external = original.ToArray();
        external[10] ^= 1;
        ExpectConflict(() => PdfFileTransaction.Write(path, path, temp =>
        {
            File.WriteAllBytes(temp, original);
            File.WriteAllBytes(path, external);
        }, revision: revision));
        TestAssert.True(FileContent.Matches(path, external));
        TestAssert.Same(before, revision.Snapshot);
        Console.WriteLine("PASS SAVE VERIFY phase during PDF validation, rollback, status cleared, foreign edit preserved");
    }

    private static void ExpectConflict(Action action)
    {
        try { action(); }
        catch (InvalidOperationException error) when (error.Message.Contains("其他程序")) { return; }
        throw new InvalidOperationException("A stale tab must detect a conflicting edit.");
    }

    private static void CheckWhiteboard(string path)
    {
        var service = new WhiteboardDocumentService();
        var document = service.Create(path);
        var bytes = File.ReadAllBytes(path);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddYears(-1));
        var stamp = File.GetLastWriteTimeUtc(path);
        service.Save(path, document);
        TestAssert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        var moved = document with { Viewport = document.Viewport with { OffsetX = 123 } };
        try
        {
            service.SaveVerified(path, moved, (_, _) => throw new IOException("invalid round-trip"));
            throw new InvalidOperationException("An invalid whiteboard replaced the original.");
        }
        catch (IOException error) when (error.Message == "invalid round-trip") { }
        TestAssert.True(FileContent.Matches(path, bytes));
        service.Save(path, moved);
        TestAssert.Equal(123d, service.Load(path).Viewport.OffsetX);
    }
}
