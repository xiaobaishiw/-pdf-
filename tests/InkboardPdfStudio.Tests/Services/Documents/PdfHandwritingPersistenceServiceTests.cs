using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class PdfHandwritingPersistenceServiceTests
{
    public static void Run()
    {
        SaveEditableState_ShouldRoundTripTheHandwritingPayload();
        SaveEditableState_ShouldRoundTripTheCommentPayload();
        SaveEditableState_ShouldRoundTripTheShapePayload();
        StudioSquareTests.Run();
        StudioInkSpaceTests.Run();
        SaveEditableState_ShouldWriteInkAnnotationsForOtherPdfReaders();
        SaveEditableState_ShouldWriteInkAppearanceStreamForOtherPdfReaders();
        SaveEditableState_ShouldApplyInkOpacityOnlyInTheAppearanceStream();
        SaveEditableState_ShouldWriteInkAnnotationsInPdfCoordinateSpace();
        SaveEditableState_ShouldRespectPageRotationWhenWritingInkAnnotations();
        MergeIntoPdf_ShouldStripTheEditablePayloadFromTheFile();
        MergeIntoPdf_ShouldWriteSmoothVectorInkIntoPageContent();
    }

    private static void SaveEditableState_ShouldRoundTripTheHandwritingPayload()
    {
        var service = new PdfHandwritingPersistenceService();
        var pdfPath = CreateTempPdfCopy();
        var state = CreateState(pdfPath);

        try
        {
            service.SaveEditableState(pdfPath, state);

            var restored = service.LoadEditableState(pdfPath);

            TestAssert.Equal(pdfPath, restored.SourcePath);
            TestAssert.Equal(2, restored.Pages.Count);
            TestAssert.Equal(1, restored.Pages[0].PageNumber);
            TestAssert.Equal(1, restored.Pages[0].Strokes.Count);
            TestAssert.Equal(EditorToolKind.Pen, restored.Pages[0].Strokes[0].Tool);
            TestAssert.Equal(Colors.DarkBlue, restored.Pages[0].Strokes[0].Color);
            TestAssert.Equal(2, restored.Pages[0].Strokes[0].Points.Count);
            TestAssert.Equal(1000d, restored.Pages[0].LayoutWidth);
            TestAssert.Equal(1500d, restored.Pages[0].LayoutHeight);
            TestAssert.Equal(3, restored.Pages[1].PageNumber);
            TestAssert.Equal(0, restored.Pages[1].Strokes.Count);
            TestAssert.Equal(800d, restored.Pages[1].LayoutWidth);
            TestAssert.Equal(1200d, restored.Pages[1].LayoutHeight);
            TestAssert.Equal(1, restored.Comments?.Count ?? 0);
            TestAssert.Equal("This page needs a note.", restored.Comments![0].Text);
            TestAssert.Equal(1, restored.Shapes?.Count ?? 0);
            TestAssert.Equal(24d, restored.Shapes![0].X);
            TestAssert.Equal(36d, restored.Shapes[0].Y);
        }
        finally
        {
            TryDelete(pdfPath);
        }
    }

    private static void SaveEditableState_ShouldRoundTripTheCommentPayload()
    {
        var service = new PdfHandwritingPersistenceService();
        var pdfPath = CreateTempPdfCopy();
        var state = CreateState(pdfPath);

        try
        {
            service.SaveEditableState(pdfPath, state);

            var restored = service.LoadEditableState(pdfPath);

            TestAssert.Equal(1, restored.Comments?.Count ?? 0);
            TestAssert.Equal(1, restored.Comments![0].PageNumber);
            TestAssert.Equal(36d, restored.Comments[0].X);
            TestAssert.Equal(52d, restored.Comments[0].Y);
            TestAssert.Equal("This page needs a note.", restored.Comments[0].Text);
        }
        finally
        {
            TryDelete(pdfPath);
        }
    }

    private static void SaveEditableState_ShouldRoundTripTheShapePayload()
    {
        var service = new PdfHandwritingPersistenceService();
        var pdfPath = CreateTempPdfCopy();
        var state = CreateState(pdfPath);

        try
        {
            service.SaveEditableState(pdfPath, state);

            var restored = service.LoadEditableState(pdfPath);

            TestAssert.Equal(1, restored.Shapes?.Count ?? 0);
            TestAssert.Equal(3, restored.Shapes![0].PageNumber);
            TestAssert.Equal(800d, restored.Pages[1].LayoutWidth);
            TestAssert.Equal(1200d, restored.Pages[1].LayoutHeight);
            TestAssert.Equal(24d, restored.Shapes[0].X);
            TestAssert.Equal(36d, restored.Shapes[0].Y);
            TestAssert.Equal(180d, restored.Shapes[0].Width);
            TestAssert.Equal(96d, restored.Shapes[0].Height);
        }
        finally
        {
            TryDelete(pdfPath);
        }
    }

    private static void SaveEditableState_ShouldWriteInkAnnotationsForOtherPdfReaders()
    {
        var service = new PdfHandwritingPersistenceService();
        var pdfPath = CreateTempPdfCopy();
        var state = CreateState(pdfPath);

        try
        {
            service.SaveEditableState(pdfPath, state);

            using var reader = new PdfReader(pdfPath);
            using var document = new PdfDocument(reader);
            var annotations = document.GetPage(1).GetAnnotations();

            TestAssert.True(
                annotations.Any(annotation => annotation.GetSubtype().Equals(PdfName.Ink)),
                "Saving handwriting should create a standard Ink annotation so other PDF readers can display it.");
        }
        finally
        {
            TryDelete(pdfPath);
        }
    }

    private static void SaveEditableState_ShouldWriteInkAppearanceStreamForOtherPdfReaders()
    {
        var service = new PdfHandwritingPersistenceService();
        var pdfPath = CreateTempPdfCopy();
        var state = CreateState(pdfPath);

        try
        {
            service.SaveEditableState(pdfPath, state);

            using var reader = new PdfReader(pdfPath);
            using var document = new PdfDocument(reader);
            var annotation = document.GetPage(1).GetAnnotations().First(item => item.GetSubtype().Equals(PdfName.Ink));
            var appearanceDictionary = annotation.GetPdfObject().GetAsDictionary(PdfName.AP);

            TestAssert.True(
                appearanceDictionary is not null,
                "Saving handwriting should create a standard appearance dictionary so other PDF readers can draw the ink vector.");

            var normalAppearance = appearanceDictionary!.GetAsStream(PdfName.N);
            TestAssert.True(
                normalAppearance is not null,
                "Saving handwriting should provide a normal appearance stream so other PDF readers can display pressure-sensitive ink.");

            var appearanceText = Encoding.ASCII.GetString(normalAppearance!.GetBytes());
            TestAssert.True(
                Regex.IsMatch(appearanceText, @"\bf\b"),
                "Pressure-sensitive ink should be written as a filled vector path, not a stroked line strip.");
            TestAssert.True(
                Regex.IsMatch(appearanceText, @"\bc\b"),
                "Pressure-sensitive ink should be written from smooth vector curves so the outline stays rounded.");
            TestAssert.True(
                !Regex.IsMatch(appearanceText, @"\bw\b"),
                "Pressure-sensitive ink should not depend on variable line-width stroke operators in the appearance stream.");

            var border = annotation.GetPdfObject().GetAsArray(PdfName.Border);
            TestAssert.True(border is not null, "Expected the ink annotation to include a border array.");
            var borderWidth = border!.GetAsNumber(2);
            TestAssert.True(borderWidth is not null, "Expected the ink annotation border width to be present.");
            TestAssert.True(
                Math.Abs(borderWidth!.GetValue()) < 0.001,
                "Ink annotations should not rely on a fallback border width when a vector appearance stream is present.");
        }
        finally
        {
            TryDelete(pdfPath);
        }
    }

    private static void SaveEditableState_ShouldApplyInkOpacityOnlyInTheAppearanceStream()
    {
        var service = new PdfHandwritingPersistenceService();
        var pdfPath = CreateTempPdfCopy();
        var state = CreateState(pdfPath);

        try
        {
            service.SaveEditableState(pdfPath, state);

            using var reader = new PdfReader(pdfPath);
            using var document = new PdfDocument(reader);
            var annotation = document.GetPage(1).GetAnnotations().First(item => item.GetSubtype().Equals(PdfName.Ink));
            var annotationDictionary = annotation.GetPdfObject();
            var appearanceDictionary = annotationDictionary.GetAsDictionary(PdfName.AP);
            var normalAppearance = appearanceDictionary?.GetAsStream(PdfName.N);

            TestAssert.True(
                annotationDictionary.GetAsNumber(PdfName.CA) is null,
                "Ink annotation opacity must not be applied a second time outside its appearance stream.");
            var appearanceResources = normalAppearance?.GetAsDictionary(PdfName.Resources);
            TestAssert.True(
                appearanceResources?.GetAsDictionary(PdfName.ExtGState) is not null,
                "The vector appearance stream should retain the single source of ink opacity.");
        }
        finally
        {
            TryDelete(pdfPath);
        }
    }

    private static void MergeIntoPdf_ShouldWriteSmoothVectorInkIntoPageContent()
    {
        var service = new PdfHandwritingPersistenceService();
        var pdfPath = CreateTempPdfCopy();
        var state = CreateState(pdfPath);

        try
        {
            service.MergeIntoPdf(pdfPath, state);

            using var reader = new PdfReader(pdfPath);
            using var document = new PdfDocument(reader);
            var pageText = Encoding.ASCII.GetString(document.GetPage(1).GetContentBytes());

            TestAssert.True(
                Regex.IsMatch(pageText, @"\bf\b"),
                "Merged handwriting should be written as a filled vector path in the page content stream.");
            TestAssert.True(
                Regex.IsMatch(pageText, @"\bc\b"),
                "Merged handwriting should keep the vector outline smooth in the page content stream.");
            TestAssert.True(
                !Regex.IsMatch(pageText, @"\bw\b"),
                "Merged handwriting should not rely on line-width stroke operators in the page content stream.");
        }
        finally
        {
            TryDelete(pdfPath);
        }
    }

    private static void SaveEditableState_ShouldWriteInkAnnotationsInPdfCoordinateSpace()
    {
        var service = new PdfHandwritingPersistenceService();
        var pdfPath = CreateTempPdfCopy();
        var state = CreateState(pdfPath);

        try
        {
            service.SaveEditableState(pdfPath, state);

            using var reader = new PdfReader(pdfPath);
            using var document = new PdfDocument(reader);
            var page = document.GetPage(1);
            var pageHeight = page.GetPageSize().GetHeight();
            var annotation = page.GetAnnotations().First(item => item.GetSubtype().Equals(PdfName.Ink));
            var inkList = annotation.GetPdfObject().GetAsArray(PdfName.InkList);
            if (inkList is null)
            {
                throw new InvalidOperationException("Expected the ink annotation to include an ink list.");
            }

            var stroke = inkList.GetAsArray(0);
            TestAssert.True(stroke is not null);

            var x0 = stroke!.GetAsNumber(0)!.GetValue();
            var y0 = stroke.GetAsNumber(1)!.GetValue();
            var x1 = stroke.GetAsNumber(2)!.GetValue();
            var y1 = stroke.GetAsNumber(3)!.GetValue();

            TestAssert.True(Math.Abs(4d - x0) < 0.001);
            TestAssert.True(Math.Abs((pageHeight - 6d) - y0) < 0.001);
            TestAssert.True(Math.Abs(9.6d - x1) < 0.001);
            TestAssert.True(Math.Abs((pageHeight - 12.8d) - y1) < 0.001);
        }
        finally
        {
            TryDelete(pdfPath);
        }
    }

    private static void SaveEditableState_ShouldRespectPageRotationWhenWritingInkAnnotations()
    {
        var service = new PdfHandwritingPersistenceService();

        foreach (var rotation in new[] { 90, 180, 270 })
        {
            var pdfPath = CreateRotatedTempPdfCopy(rotation);
            var state = CreateState(pdfPath);

            try
            {
                service.SaveEditableState(pdfPath, state);

                using var reader = new PdfReader(pdfPath);
                using var document = new PdfDocument(reader);
                var annotation = document.GetPage(1).GetAnnotations().First(item => item.GetSubtype().Equals(PdfName.Ink));
                var inkList = annotation.GetPdfObject().GetAsArray(PdfName.InkList);
                TestAssert.True(inkList is not null);

                var stroke = inkList!.GetAsArray(0);
                if (stroke is null)
                {
                    throw new InvalidOperationException("Expected the ink list to contain a stroke.");
                }

                var expectedPoints = rotation switch
                {
                    90 => new[]
                    {
                        (X: 4d, Y: 6d),
                        (X: 8.533333333333333d, Y: 14.4d),
                    },
                    // A half-turn maps a top-left view point to the lower right
                    // in PDF coordinates. The previous test mirrored Y twice.
                    180 => new[]
                    {
                        (X: 196d, Y: 6d),
                        (X: 190.4d, Y: 12.8d),
                    },
                    270 => new[]
                    {
                        (X: 196d, Y: 294d),
                        (X: 191.46666666666667d, Y: 285.6d),
                    },
                    _ => throw new InvalidOperationException("Unexpected rotation under test."),
                };

                for (var index = 0; index < expectedPoints.Length; index++)
                {
                    var actualXNumber = stroke.GetAsNumber(index * 2);
                    if (actualXNumber is null)
                    {
                        throw new InvalidOperationException("Expected ink X coordinate.");
                    }

                    var actualYNumber = stroke.GetAsNumber(index * 2 + 1);
                    if (actualYNumber is null)
                    {
                        throw new InvalidOperationException("Expected ink Y coordinate.");
                    }

                    var actualX = actualXNumber.GetValue();
                    var actualY = actualYNumber.GetValue();

                    TestAssert.True(Math.Abs(expectedPoints[index].X - actualX) < 0.01);
                    TestAssert.True(Math.Abs(expectedPoints[index].Y - actualY) < 0.01);
                }
            }
            finally
            {
                TryDelete(pdfPath);
            }
        }
    }

    private static void MergeIntoPdf_ShouldStripTheEditablePayloadFromTheFile()
    {
        var service = new PdfHandwritingPersistenceService();
        var pdfPath = CreateTempPdfCopy();
        var state = CreateState(pdfPath);

        try
        {
            service.SaveEditableState(pdfPath, state);
            service.MergeIntoPdf(pdfPath, state);

            var restored = service.LoadEditableState(pdfPath);

            TestAssert.Equal(0, restored.Pages.Count);

            using var reader = new PdfReader(pdfPath);
            using var document = new PdfDocument(reader);
            var annotations = document.GetPage(1).GetAnnotations();
            TestAssert.True(
                !annotations.Any(annotation => annotation.GetSubtype().Equals(PdfName.Ink)),
                "Merged PDFs should not keep editable Ink annotations.");
        }
        finally
        {
            TryDelete(pdfPath);
        }
    }

    private static HandwritingDocumentState CreateState(string pdfPath)
    {
        return new HandwritingDocumentState(
            pdfPath,
            new[]
            {
                new HandwritingPageState(
                    1,
                    new[]
                    {
                        new HandwritingStroke(
                            1,
                            EditorToolKind.Pen,
                            Colors.DarkBlue,
                            3.5,
                            0.85,
                            true,
                            new[]
                            {
                                new HandwritingPoint(20, 30, 0.4, 0),
                                new HandwritingPoint(48, 64, 0.55, 18),
                            })
                    },
                    1000,
                    1500),
                new HandwritingPageState(
                    3,
                    Array.Empty<HandwritingStroke>(),
                    800,
                    1200),
            },
            new[]
            {
                new HandwritingCommentState(1, 36, 52, "This page needs a note."),
            },
            new[]
            {
                new HandwritingShapeState(3, 24, 36, 180, 96),
            });
    }

    private static string CreateTempPdfCopy()
    {
        var tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"inkboard-handwriting-persistence-{Guid.NewGuid():N}.pdf");

        using (var writer = new PdfWriter(tempPath))
        using (var document = new PdfDocument(writer))
        {
            for (var index = 0; index < 3; index++)
            {
                document.AddNewPage(new PageSize(200, 300));
            }
        }

        return tempPath;
    }

    private static string CreateRotatedTempPdfCopy(int rotation)
    {
        var tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"inkboard-handwriting-rotation-{rotation}-{Guid.NewGuid():N}.pdf");

        using (var writer = new PdfWriter(tempPath))
        using (var document = new PdfDocument(writer))
        {
            var page = document.AddNewPage(new PageSize(200, 300));
            page.SetRotation(rotation);
        }

        return tempPath;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // Best effort only.
        }
    }
}
