using System.IO;
using InkboardPdfStudio.Models;
using InkboardPdfStudio.Services.PdfEngine;
using InkPdfDocumentInfo = InkboardPdfStudio.Models.PdfDocumentInfo;

namespace InkboardPdfStudio.Services.Documents;

public sealed class PdfDocumentService : IPdfDocumentService
{
    private readonly IPdfEngine _engine;
    private readonly string _samplePath;

    public PdfDocumentService()
        : this(new CommercialPdfEngine())
    {
    }

    public PdfDocumentService(IPdfEngine engine)
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "InkboardPdfStudio",
            "Samples",
            "inkboard-acceptance-sample-v2.pdf"), engine)
    {
    }

    internal PdfDocumentService(string samplePath)
        : this(samplePath, new CommercialPdfEngine())
    {
    }

    public PdfDocumentService(string samplePath, IPdfEngine engine)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(samplePath);
        ArgumentNullException.ThrowIfNull(engine);
        _samplePath = Path.GetFullPath(samplePath);
        _engine = engine;
    }

    public InkPdfDocumentInfo LoadInitialDocument()
    {
        var samplePath = SamplePdfGenerator.EnsureSamplePdf(_samplePath);
        return LoadDocumentCore(samplePath);
    }

    public InkPdfDocumentInfo LoadDocument(string path) => LoadDocumentCore(path);

    private InkPdfDocumentInfo LoadDocumentCore(string path)
    {
        var engineDocument = _engine.OpenDocument(path);
        var pageLayouts = GetPageLayouts(engineDocument);
        return new InkPdfDocumentInfo(
            engineDocument.FilePath,
            engineDocument.Title,
            engineDocument.PageCount,
            string.Equals(engineDocument.FilePath, _samplePath, StringComparison.OrdinalIgnoreCase),
            pageLayouts)
        {
            EngineDocument = engineDocument,
        };
    }

    private IReadOnlyList<PdfPageLayoutInfo> GetPageLayouts(PdfEngineDocument engineDocument)
    {
        var layouts = new List<PdfPageLayoutInfo>(engineDocument.PageCount);
        for (var pageNumber = 1; pageNumber <= engineDocument.PageCount; pageNumber++)
        {
            var layout = _engine.GetPageLayout(engineDocument, pageNumber);
            layouts.Add(new PdfPageLayoutInfo(layout.Width, layout.Height, layout.HasNativeText));
        }

        return layouts;
    }
}
