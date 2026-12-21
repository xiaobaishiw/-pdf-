using System.IO;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Services.Documents;

public sealed partial class PdfHandwritingPersistenceService
{
    internal static void ChangePages(string path, PdfFileRevision revision, PdfPageChange change,
        Action<string> mutate, HandwritingDocumentState annotations)
    {
        var source = revision.Current;
        var plan = PdfPagePlan.BeforeChange(path, source, change);
        var payload = EncodePayload(annotations);
        PdfFileTransaction.Write(path, path, stage =>
        {
            // All iText operations, including the attachment and the ink
            // appearances, complete on siblings of the destination. Even a
            // process exit mid-mutation cannot leave a half-remapped original.
            var working = stage + ".pages.pdf";
            File.Copy(path, working, overwrite:false);
            try
            {
                if (!source.Matches(working))
                    throw new IOException("原文件已在其他窗口修改，请重新打开。");
                mutate(working);
                using var reader = PdfReaders.Open(working, null);
                using var writer = new iText.Kernel.Pdf.PdfWriter(stage);
                using var pdf = new iText.Kernel.Pdf.PdfDocument(reader,writer);
                if (pdf.GetNumberOfPages() != change.NewCount || reader.IsEncrypted() ||
                    reader.HasFixedXref() || reader.HasRebuiltXref())
                    throw new InvalidDataException("页面操作结果不完整，已保留原文件。");
                change.RenameCopy(pdf);
                ApplyEditableState(pdf, annotations, searchable: false, payload);
            }
            finally
            {
                RemoveWorkingFile(working);
                RemoveWorkingFile(working + ".tmp");
            }
        }, pdf =>
        {
            if (!payload.AsSpan().SequenceEqual(TryReadAssociatedPayload(pdf)))
                throw new InvalidDataException("页面操作后的可编辑内容未通过核对，已保留原文件。");
            if (annotations.Images?.Count > 0)
            {
                var images = PdfPictureStore.Read(pdf,annotations);
                if (annotations.Images.Any(i => !images.ContainsKey(i.ImageId)))
                    throw new InvalidDataException("无法核对页面中的插图，已保留原文件。");
            }
        }, expectedHash:source.Digest.Value, revision:revision, layout:plan);

        static void RemoveWorkingFile(string name)
        {
            try { File.Delete(name); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
