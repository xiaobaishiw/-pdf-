using System.IO;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Services.Documents;

public sealed partial class PdfHandwritingPersistenceService
{
    private static bool SameInk(HandwritingStroke before, HandwritingStroke after) =>
        ReferenceEquals(before, after) ||
        before with { Points = after.Points } == after && before.Points.SequenceEqual(after.Points);

    // Strictly additive saves only. An eraser, move, recolour, text change or native content
    // rewrite goes through the normal writer, which also removes previous incremental revisions.
    private static bool TrySaveInkAdditions(string path, HandwritingDocumentState state, PdfFileRevision.SavePoint? point)
    {
        // The edited-content buffer can be older than the saved document. It may only
        // contribute a digest to the comparison. Append to the verified full PDF, and
        // require both that PDF and the last save to describe this exact native edit.
        if (state.RestoredLayout is not null || point is not { NoStampsOrMarks: true, Ink: { } pages } ||
            state.FileRevision?.Current is not { Base: { } original, Saved: { } current } file ||
            state.EditedContent is not null && !file.Written ||
            !current.Metadata.AsSpan().SequenceEqual(point.Metadata) ||
            !original.Point.Metadata.AsSpan().SequenceEqual(point.Metadata) || point.SameAs(current)) return false;

        var after = pages.ToDictionary(page => page.PageNumber);
        if (!IsExtension(current, after, out _) || !IsExtension(original.Point, after, out var offsets)) return false;

        // Only retain one small incremental section, even across many Ctrl+S operations.
        // Rebuild it from the tab's original input, never from the previous appended output.
        var count = pages.Sum(p => p.Strokes.Count - offsets.GetValueOrDefault(p.PageNumber));
        if (count is < 1 or > 128) return false;
        var payload = EncodePayload(state);
        var changed = new Dictionary<int, int>();
        try
        {
            PdfFileTransaction.Write(path, path,
                temp =>
                {
                    try
                    {
                        WriteAdditions(original, state, temp, offsets, payload, changed);
                    }
                    catch (iText.Kernel.Exceptions.PdfException error)
                    {
                        throw new InvalidDataException("此文档需要完整保存。", error);
                    }
                    if (new FileInfo(temp).Length - original.Bytes.Length > Math.Min(original.Bytes.Length / 5, 2 * 1024 * 1024))
                        throw new InvalidDataException("增量数据过大。");
                },
                pdf =>
                {
                    if (!payload.AsSpan().SequenceEqual(TryReadAssociatedPayload(pdf)))
                        throw new InvalidDataException("增量批注数据校验失败。");
                    foreach (var (page, expected) in changed)
                    {
                        if (pdf.GetPage(page).GetPdfObject().GetAsArray(PdfName.Annots)?.Size() != expected)
                            throw new InvalidDataException("增量笔迹未完整写入。");
                    }
                }, revision: state.FileRevision, savePoint: point, inkBase: original, recording: state.VersionWrite, progress: state.Progress);
            return true;
        }
        catch (InvalidDataException)
        {
            // The transaction has already discarded the temporary file. The full writer
            // repeats the concurrency and permission checks, and validates its own output.
            return false;
        }
    }

    private static bool IsExtension(PdfFileRevision.SavePoint before, Dictionary<int, HandwritingPageState> after,
        out Dictionary<int, int> offsets)
    {
        offsets = new();
        if (before.Ink is null) return false;
        foreach (var page in before.Ink)
        {
            if (!after.TryGetValue(page.PageNumber, out var next)) return false;
            offsets.Add(page.PageNumber, page.Strokes.Count);
            if (ReferenceEquals(page, next)) continue;
            if (next.LayoutWidth != page.LayoutWidth || next.LayoutHeight != page.LayoutHeight ||
                next.Strokes.Count < page.Strokes.Count) return false;
            for (var i = 0; i < page.Strokes.Count; i++)
                if (!SameInk(page.Strokes[i], next.Strokes[i])) return false;
        }
        return true;
    }

    private static void WriteAdditions(PdfFileRevision.InkBase original, HandwritingDocumentState state,
        string temp, Dictionary<int, int> offsets, byte[] payload, Dictionary<int, int> changed)
    {
        using var reader = PdfReaders.Open(original.Bytes);
        using var file = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,128*1024);
        using var writer = new PdfWriter(file,new WriterProperties().SetCompressionLevel(CompressionConstants.BEST_SPEED));
        using var pdf = new PdfDocument(reader, writer, new StampingProperties().UseAppendMode());
        if (pdf.GetTrailer().ContainsKey(PdfName.Prev) || reader.HasRebuiltXref() || reader.HasFixedXref() ||
            pdf.GetAssociatedFiles() is not { } files || files.Size() != 1 ||
            files.GetAsDictionary(0) is not { } spec || !PdfMarkupWriter.OwnerValue.Equals(spec.GetAsName(PdfMarkupWriter.Owner)) ||
            spec.GetAsDictionary(PdfName.EF) is not { } links || links.GetAsStream(PdfName.F) is not { } stream ||
            stream.GetIndirectReference() is null ||
            links.GetAsStream(PdfName.UF) is { } unicode && !ReferenceEquals(stream, unicode) ||
            pdf.GetCatalog().GetNameTree(PdfName.EmbeddedFiles).GetNames().Count != 1)
            throw new InvalidDataException("原附件不适合增量保存。");

        foreach (var page in state.Pages)
        {
            var number = page.PageNumber;
            var existing = offsets.GetValueOrDefault(number);
            if (number < 1 || number > pdf.GetNumberOfPages()) throw new InvalidDataException("批注页码无效。");
            var sheet = pdf.GetPage(number);
            var annotations = sheet.GetPdfObject().GetAsArray(PdfName.Annots)?.Size() ?? 0;
            if (annotations != existing) throw new InvalidDataException("存在额外批注。");
            if (NeedsInkUpdate(sheet, page, existing))
                throw new InvalidDataException("需要按可见页区域重写笔迹。");
            if (existing != page.Strokes.Count) changed.Add(number, page.Strokes.Count);
        }
        stream.SetData(payload);
        if (!PdfInkCompression.Pack(stream, metadata: true))
            stream.SetCompressionLevel(CompressionConstants.BEST_SPEED);
        var parameters = new PdfDictionary();
        parameters.Put(PdfName.Size, new PdfNumber(payload.Length));
        stream.Put(PdfName.Params, parameters);
        stream.SetModified();
        AddInkAnnotations(pdf, state, offsets);
    }
}
