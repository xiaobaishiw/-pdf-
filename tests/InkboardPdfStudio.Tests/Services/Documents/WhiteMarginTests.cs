using System.IO;
using System.Windows.Media;
using System.Xml.Linq;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Documents;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;
using FilePath = System.IO.Path;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class WhiteMarginTests
{
    public static void Run()
    {
        AddWhiteMargin_ShouldExpandOnlyTheSelectedPageAndPreserveAnnotations();
        AddWhiteMarginToAll_ShouldHonorVisibleDirectionOnRotatedPages();
        AddWhiteMargin_ShouldRejectInvalidInputWithoutChangingTheSource();
        StateTransformer_ShouldKeepEditableContentAlignedWithTheOriginalPage();
        Overlay_ShouldExposePreviewPresetsValidationAndBusyFeedback();
        EditorViewModel_ShouldRestoreEditableStateOnWhiteMarginRollback();
    }

    private static void AddWhiteMargin_ShouldExpandOnlyTheSelectedPageAndPreserveAnnotations()
    {
        var path = CreatePdf();
        try
        {
            new PageOperationService().AddWhiteMargin(path, 1, 36, "left", Colors.White);

            using var reader = new PdfReader(path);
            using var pdf = new PdfDocument(reader);
            var first = pdf.GetPage(1);
            var second = pdf.GetPage(2);

            TestAssert.Equal(2, pdf.GetNumberOfPages());
            AssertClose(236, first.GetPageSize().GetWidth());
            AssertClose(300, first.GetPageSize().GetHeight());
            AssertClose(-36, first.GetPageSize().GetLeft());
            TestAssert.Equal(1, first.GetAnnotations().Count);
            AssertClose(200, second.GetPageSize().GetWidth());
            AssertClose(300, second.GetPageSize().GetHeight());
            TestAssert.True(!FindMarginTemporaryFiles(path).Any(), "The operation should not leave a stale margin temp file.");
        }
        finally
        {
            TryDelete(path);
        }
    }

    private static void AddWhiteMarginToAll_ShouldHonorVisibleDirectionOnRotatedPages()
    {
        var path = CreatePdf();
        try
        {
            new PageOperationService().AddWhiteMarginToAll(path, 72, "top", Colors.White);

            using var reader = new PdfReader(path);
            using var pdf = new PdfDocument(reader);
            var normal = pdf.GetPage(1).GetPageSizeWithRotation();
            var rotated = pdf.GetPage(2).GetPageSizeWithRotation();

            AssertClose(200, normal.GetWidth());
            AssertClose(372, normal.GetHeight());
            AssertClose(300, rotated.GetWidth());
            AssertClose(272, rotated.GetHeight());
            TestAssert.Equal(90, pdf.GetPage(2).GetRotation());
        }
        finally
        {
            TryDelete(path);
        }
    }

    private static void AddWhiteMargin_ShouldRejectInvalidInputWithoutChangingTheSource()
    {
        var path = CreatePdf();
        try
        {
            var before = File.ReadAllBytes(path);
            var threw = false;
            try
            {
                new PageOperationService().AddWhiteMargin(path, 1, double.NaN, "sideways", Colors.White);
            }
            catch (ArgumentOutOfRangeException)
            {
                threw = true;
            }

            TestAssert.True(threw, "Invalid margin input should be rejected.");
            TestAssert.True(before.SequenceEqual(File.ReadAllBytes(path)), "Rejected input must leave the source PDF byte-for-byte unchanged.");
        }
        finally
        {
            TryDelete(path);
        }
    }

    private static void StateTransformer_ShouldKeepEditableContentAlignedWithTheOriginalPage()
    {
        var state = new HandwritingDocumentState(
            "sample.pdf",
            new[]
            {
                new HandwritingPageState(1, new[]
                {
                    new HandwritingStroke(1, EditorToolKind.Pen, Colors.Black, 2, 1, true,
                        new[] { new HandwritingPoint(10, 20, 0.5, 123) }),
                }, 200, 300),
                new HandwritingPageState(2, Array.Empty<HandwritingStroke>(), 400, 500),
            },
            new[] { new HandwritingCommentState(1, 30, 40, "note") },
            new[] { new HandwritingShapeState(1, 50, 60, 70, 80) },
            new[] { new HandwritingImageState(1, 90, 100, 110, 120, "image") });

        var transformed = WhiteMarginStateTransformer.Transform(state, new[] { 1 }, 36, "left");

        AssertClose(236, transformed.Pages[0].LayoutWidth);
        AssertClose(300, transformed.Pages[0].LayoutHeight);
        AssertClose(46, transformed.Pages[0].Strokes[0].Points[0].X);
        AssertClose(20, transformed.Pages[0].Strokes[0].Points[0].Y);
        AssertClose(123, transformed.Pages[0].Strokes[0].Points[0].TimestampMs);
        AssertClose(66, transformed.Comments![0].X);
        AssertClose(86, transformed.Shapes![0].X);
        AssertClose(126, transformed.Images![0].X);
        AssertClose(400, transformed.Pages[1].LayoutWidth);

        var top = WhiteMarginStateTransformer.Transform(state, new[] { 1 }, 24, "top");
        AssertClose(324, top.Pages[0].LayoutHeight);
        AssertClose(44, top.Pages[0].Strokes[0].Points[0].Y);
        AssertClose(64, top.Comments![0].Y);
    }

    private static void Overlay_ShouldExposePreviewPresetsValidationAndBusyFeedback()
    {
        var path = FilePath.GetFullPath(FilePath.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "Views", "Controls", "WhiteMarginOverlay.xaml"));
        var document = XDocument.Load(path);
        var ns = document.Root?.Name.Namespace ?? XNamespace.None;
        var xNs = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");

        TestAssert.True(document.Descendants(ns + "Border").Any(item => (string?)item.Attribute(xNs + "Name") == "PreviewPage"));
        TestAssert.True(document.Descendants(ns + "ProgressBar").Any(item => (string?)item.Attribute("IsIndeterminate") == "True"));
        TestAssert.True(document.Descendants(ns + "TextBlock").Any(item => (string?)item.Attribute(xNs + "Name") == "ValidationText"));
        foreach (var preset in new[] { "36", "72", "144" })
        {
            TestAssert.True(document.Descendants(ns + "Button").Any(button => (string?)button.Attribute("Tag") == preset));
        }
    }

    private static void EditorViewModel_ShouldRestoreEditableStateOnWhiteMarginRollback()
    {
        var path = FilePath.GetFullPath(FilePath.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "InkboardPdfStudio", "ViewModels", "EditorViewModel.cs"));
        var source = File.ReadAllText(path);

        foreach (var requirement in new[]
        {
            "var originalState = CaptureCurrentHandwritingDocumentState()",
            "ExecutePageTransactionAsync(\"white-margin\"",
            "change.MoveAnnotations(originalState)",
            "await SaveDocumentAsync()",
            "PdfHandwritingPersistenceService.ChangePages(",
            "new PdfMargin(",

            "ReloadAfterPageChange()",
        })
        {
            TestAssert.True(source.Contains(requirement, StringComparison.Ordinal),
                $"White-margin rollback should restore both the PDF and editable annotation state for {requirement}.");
        }
    }

    private static string CreatePdf()
    {
        var path = FilePath.Combine(FilePath.GetTempPath(), $"inkboard-white-margin-{Guid.NewGuid():N}.pdf");
        using var writer = new PdfWriter(path);
        using var pdf = new PdfDocument(writer);
        var first = pdf.AddNewPage(new PageSize(200, 300));
        first.AddAnnotation(new PdfTextAnnotation(new Rectangle(20, 30, 40, 50)).SetContents("keep me"));
        var second = pdf.AddNewPage(new PageSize(200, 300));
        second.SetRotation(90);
        return path;
    }

    private static IEnumerable<string> FindMarginTemporaryFiles(string path)
        => Directory.EnumerateFiles(
            FilePath.GetDirectoryName(path) ?? FilePath.GetTempPath(),
            $".{FilePath.GetFileName(path)}.*.margin.tmp");

    private static void AssertClose(double expected, double actual)
        => TestAssert.True(Math.Abs(expected - actual) < 0.01, $"Expected {expected}, got {actual}.");

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
        }
    }
}
