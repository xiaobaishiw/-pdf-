using System.IO;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;
using iText.Kernel.Pdf.Canvas;
using Path = System.IO.Path;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioSquareTests
{
    private static void Sample(string path, string name)
    {
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } dir)
            File.Copy(path, Path.Combine(dir, "square-" + name + ".pdf"), true);
    }

    private static void Check(string path, int own)
    {
        using var pdf = new PdfDocument(new PdfReader(path));
        TestAssert.Equal(4, pdf.GetNumberOfPages());
        for (int n = 1; n <= 4; n++)
        {
            var page = pdf.GetPage(n);
            TestAssert.Equal(90 * (n - 1), page.GetRotation());
            var items = page.GetAnnotations().ToArray();
            TestAssert.Equal(own + 1, items.Length);
            var foreign = items.Single(a => !PdfMarkupWriter.IsShape(a));
            TestAssert.Equal("External note", foreign.GetContents()!.ToUnicodeString());
            TestAssert.True(!AnnotationDisplay.Managed(foreign.GetPdfObject()));
            var squares = items.Where(PdfMarkupWriter.IsShape).ToArray();
            TestAssert.Equal(own, squares.Length);
            TestAssert.Equal(own, squares.Select(a => a.GetName().ToUnicodeString()).Distinct().Count());
            foreach (var a in squares)
            {
                var data = a.GetPdfObject();
                TestAssert.True(AnnotationDisplay.Managed(data));
                TestAssert.True((a.GetFlags() & PdfAnnotation.PRINT) != 0);
                TestAssert.True(data.GetAsNumber(PdfName.CA) == null);
                var form = data.GetAsDictionary(PdfName.AP)?.GetAsStream(PdfName.N);
                TestAssert.True(form != null && form.GetBytes().Length > 10);
                var rect = a.GetRectangle().ToRectangle();
                var space = PageCoordinates.FromPage(page);
                var area = new System.Windows.Rect(space.FromPdf(rect.GetLeft(), rect.GetBottom()),
                    space.FromPdf(rect.GetRight(), rect.GetTop()));
                TestAssert.True(area.Width == 123 && area.Height == 64 && area.Left == 35 &&
                    area.Top is 40 or 140 or 180);
            }
        }
    }

    public static void Run()
    {
        StudioDetachedTests.Run();
        var work = Path.Combine(Path.GetTempPath(), $"inkboard-square-{Guid.NewGuid():N}.pdf");
        var merged = work + ".merged.pdf";
        var copy = work + ".search.pdf";
        var service = new PdfHandwritingPersistenceService();
        try
        {
            using (var pdf = new PdfDocument(new PdfWriter(work)))
            {
                for (var i = 0; i < 4; i++)
                {
                    var page = pdf.AddNewPage(new PageSize(520, 420));
                    page.SetCropBox(new Rectangle(47, 62, 390, 300));
                    page.SetRotation(90 * i);
                    var note = new PdfSquareAnnotation(new Rectangle(55, 67, 15, 15));
                    note.SetContents("External note");
                    note.SetName(new PdfString(PdfMarkupWriter.ShapePrefix + "not-owned"));
                    note.SetColor(new iText.Kernel.Colors.DeviceRgb(27, 83, 54));
                    page.AddAnnotation(note);
                    // A pre-existing non-default CTM must not displace flattened objects.
                    new PdfCanvas(page).ConcatMatrix(1, 0, 0, 1, 14, -12);
                }
            }
            Sample(work, "original");
            var pages = Enumerable.Range(1, 4).Select(n => n % 2 != 0
                ? new HandwritingPageState(n, [], 780, 600) : new HandwritingPageState(n, [], 600, 780)).ToArray();
            var shapes = new List<HandwritingShapeState>();
            foreach (var page in pages)
            {
                shapes.Add(new(page.PageNumber, 70, 80, 246, 128, Color.FromArgb(204, 18, 70, 192),
                    Color.FromArgb(64, 235, 27, 66), 10));
                shapes.Add(new(page.PageNumber, 70, 280, 246, 128, Colors.DarkOrchid, Colors.Transparent, 6));
            }
            var state = new HandwritingDocumentState(work, pages, Shapes: shapes)
            {
                FileRevision = new PdfFileRevision(File.ReadAllBytes(work)), PictureAssets = new Dictionary<string, System.Windows.Media.Imaging.BitmapSource>()
            };
            service.SaveEditableState(work, state);
            Check(work, 2);
            var saved = File.ReadAllBytes(work);
            var restored = service.LoadEditableState(work);
            TestAssert.True(restored.Shapes!.SequenceEqual(shapes));
            service.SaveEditableState(work, state);
            TestAssert.True(saved.SequenceEqual(File.ReadAllBytes(work)));
            TestAssert.True(state.FileRevision.Current.Saved is { NoStampsOrMarks: false });
            Sample(work, "editable");
            PdfHandwritingPersistenceService.ExportSearchable(work, copy, state,
                new Dictionary<int, TextLine[]>(), default);
            Check(copy, 2);
            Sample(copy, "search");
            File.Copy(work, merged);
            service.MergeIntoPdf(merged, restored);
            Check(merged, 0);
            TestAssert.True(service.LoadEditableState(merged).Shapes is not { Count: > 0 });
            Sample(merged, "merged");
            var moved = state with { Shapes = shapes.Where(s => s.Y == 80).Select(s => s with { Y = 360 }).ToArray() };
            var background = PdfHandwritingPersistenceService.HandoutBackground(work, moved, [1, 2, 3, 4], default);
            TestAssert.True(background.WithAnnotations);
            File.WriteAllBytes(copy, background.Bytes);
            Check(copy, 0);
            Sample(copy, "background");
            TestAssert.True(saved.SequenceEqual(File.ReadAllBytes(work)));
            service.SaveEditableState(work, moved);
            Check(work, 1);
            Sample(work, "moved");
            service.SaveEditableState(work, moved with { Shapes = [] });
            Check(work, 0);
            Sample(work, "removed");
            service.SaveEditableState(work, state);
            Check(work, 2);
            Sample(work, "restored");
            Console.WriteLine("PASS SQUARE four crop rotations, two styles, preserved external annotations, move remove restore, search copy and merge");
        }
        finally
        {
            foreach (var path in new[] { work, merged, copy }) File.Delete(path);
        }
    }
}
