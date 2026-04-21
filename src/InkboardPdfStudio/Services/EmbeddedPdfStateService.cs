using System.IO;
using System.Text;
using InkboardPdfStudio.Models;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Filespec;

namespace InkboardPdfStudio.Services;

public sealed class EmbeddedPdfStateService
{
    private const string BasePdfAttachmentName = "inkboard-base.pdf";
    private const string SessionAttachmentName = "inkboard-editable-state.json";

    private readonly SessionPersistenceService _sessionPersistenceService = new();

    public EmbeddedPdfStatePayload Load(string pdfPath)
    {
        if (!File.Exists(pdfPath))
        {
            return new EmbeddedPdfStatePayload();
        }

        try
        {
            var pdfBytes = File.ReadAllBytes(pdfPath);
            using var inputStream = new MemoryStream(pdfBytes, writable: false);
            using var pdfReader = new PdfReader(inputStream);
            using var pdfDocument = new PdfDocument(pdfReader);

            var sessionBytes = GetAttachmentBytes(pdfDocument, SessionAttachmentName);
            if (sessionBytes is null || sessionBytes.Length == 0)
            {
                return new EmbeddedPdfStatePayload();
            }

            var json = Encoding.UTF8.GetString(sessionBytes);
            var session = _sessionPersistenceService.Deserialize(json);

            return new EmbeddedPdfStatePayload
            {
                HasEditableState = true,
                Session = session,
                BasePdfBytes = GetAttachmentBytes(pdfDocument, BasePdfAttachmentName)
            };
        }
        catch
        {
            return new EmbeddedPdfStatePayload();
        }
    }

    public void Write(string annotatedPdfPath, string outputPdfPath, byte[] basePdfBytes, EditorSessionData session)
    {
        var outputDirectory = Path.GetDirectoryName(outputPdfPath);
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        var sessionJson = _sessionPersistenceService.Serialize(session);
        var sessionBytes = Encoding.UTF8.GetBytes(sessionJson);

        using var pdfReader = new PdfReader(annotatedPdfPath);
        using var pdfWriter = new PdfWriter(outputPdfPath);
        using var pdfDocument = new PdfDocument(pdfReader, pdfWriter);

        AddAttachment(pdfDocument, BasePdfAttachmentName, "Inkboard editable base PDF", basePdfBytes);
        AddAttachment(pdfDocument, SessionAttachmentName, "Inkboard editable overlay state", sessionBytes);

        var info = pdfDocument.GetDocumentInfo();
        info.SetMoreInfo("InkboardEditableState", "Embedded");
        info.SetMoreInfo("InkboardEditableStateVersion", "1");
    }

    private static void AddAttachment(PdfDocument pdfDocument, string attachmentName, string description, byte[] fileBytes)
    {
        var fileSpec = PdfFileSpec.CreateEmbeddedFileSpec(
            pdfDocument,
            fileBytes,
            description,
            attachmentName,
            PdfName.Unspecified);

        pdfDocument.AddFileAttachment(attachmentName, fileSpec);
    }

    private static byte[]? GetAttachmentBytes(PdfDocument pdfDocument, string attachmentName)
    {
        if (!pdfDocument.GetCatalog().NameTreeContainsKey(PdfName.EmbeddedFiles))
        {
            return null;
        }

        var nameTree = pdfDocument.GetCatalog().GetNameTree(PdfName.EmbeddedFiles);
        var fileSpecObject = nameTree.GetEntry(new PdfString(attachmentName));
        if (fileSpecObject is null)
        {
            return null;
        }

        var fileSpecDictionary = ResolveDictionary(fileSpecObject);
        var embeddedFilesDictionary = fileSpecDictionary?.GetAsDictionary(PdfName.EF);
        var stream = embeddedFilesDictionary?.GetAsStream(PdfName.F) ?? embeddedFilesDictionary?.GetAsStream(PdfName.UF);
        return stream?.GetBytes(false);
    }

    private static PdfDictionary? ResolveDictionary(PdfObject? pdfObject)
    {
        if (pdfObject is PdfDictionary dictionary)
        {
            return dictionary;
        }

        if (pdfObject is PdfIndirectReference indirectReference)
        {
            return indirectReference.GetRefersTo() as PdfDictionary;
        }

        return null;
    }
}
