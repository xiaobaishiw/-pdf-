using System.IO;
using System.Text;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

/// <summary>The same verified byte stream backs the preview, clipboard, save and searchable export.</summary>
internal static class PdfContentEditor
{
    internal static IReadOnlySet<int> ChangedPages(PdfStudioState state) =>
        state.Boxes.Where(b => b.Modified).Select(b => b.PageNumber)
            .Concat(state.RemovedText.Select(d => d.Page))
            .Concat(state.ImagePlacements.Select(d => d.Page))
            .Concat(state.ScanChanges.Select(d => d.Page))
            .Concat(state.DeletedBoxes.Select(d => d.Page)).ToHashSet();

    internal static byte[] Apply(byte[] original, PdfStudioState state, CancellationToken token = default)
    {
        var pages = ChangedPages(state);
        if (pages.Count == 0) return original;
        using var output = new MemoryStream();
        using (var pdf = new PdfDocument(PdfReaders.Open(original), new PdfWriter(output)))
        {
            var fonts = new PdfEditFonts();
            foreach (var number in pages.OrderBy(n => n))
            {
                token.ThrowIfCancellationRequested();
                var page = pdf.GetPage(number);
                WritePage(pdf, page, number, state, fonts, token);
            }
        }
        var bytes = output.ToArray();
        using var check = new PdfDocument(PdfReaders.Open(bytes));
        foreach (var number in pages)
        {
            token.ThrowIfCancellationRequested();
            var page = check.GetPage(number);
            var parsed = PdfPageAnalysis.Read(page, token);
            var program = PdfContentProgram.Read(page, token, parsed);
            foreach (var box in state.Boxes.Where(b => b.PageNumber == number && b.Modified))
            {
                var actual = string.Concat(parsed.Runs.Where(r => program.Owner(r.Operator) == box.Id).Select(r => r.Text));
                if (Comparable(actual) != Comparable(box.Text))
                    throw new InvalidDataException("保存预检时发现缺字或字体编码错误，已保留原版。请更换字体再试。");
            }
        }
        return bytes;
    }

    // Generate a one-page preview without the active object. This preserves
    // gradients, image backgrounds, and the colour underneath light text. Never
    // return this temporary document to the saving, printing or undo paths.
    internal static byte[] Backdrop(byte[] original, PdfStudioState state, PdfEditBlock target, CancellationToken token)
    {
        using var input = new PdfDocument(PdfReaders.Open(original));
        using var output = new MemoryStream();
        using (var pageCopy = new PdfDocument(new PdfWriter(output)))
        {
            token.ThrowIfCancellationRequested();
            var page = pageCopy.AddPage(input.GetPage(target.Page).CopyTo(pageCopy));
            token.ThrowIfCancellationRequested();
            WritePage(pageCopy, page, target.Page, state, new PdfEditFonts(), token, target);
        }
        return output.ToArray();
    }

    private static void WritePage(PdfDocument pdf, PdfPage page, int number, PdfStudioState state, PdfEditFonts fonts,
        CancellationToken token, PdfEditBlock? omit = null)
    {
        var space = PageCoordinates.FromPage(page);
        var changed = state.Boxes.Where(b => b.PageNumber == number && b.Modified).ToArray();
        var deleted = state.DeletedBoxes.Where(x => x.Page == number).Select(x => x.Id).ToArray();
        var removals = state.RemovedText.Where(d => d.Page == number).ToArray();
        var images = state.ImagePlacements.Where(d => d.Page == number).ToArray();
        var program = PdfContentProgram.Read(page, token);
        var shows = changed.SelectMany(b => b.Replaces).Concat(removals.SelectMany(d => d.Operators)).ToHashSet();
        if (changed.Any(b => b.Replaces.Count > 0 && program.Fingerprint != b.SourceFingerprint) ||
            removals.Any(d => d.Fingerprint != program.Fingerprint) || images.Any(d => d.Fingerprint != program.Fingerprint))
            throw new InvalidDataException("页面已改变，无法安全应用本次编辑。请重新选择文字。");
        var owned = deleted.Concat(changed.Select(b => b.Id)).ToHashSet(StringComparer.Ordinal);
        if (omit?.TextBox is { } selected)
        {
            if (selected.Replaces.Count > 0 && selected.SourceFingerprint != program.Fingerprint) throw PdfContentProgram.Unsafe();
            shows.UnionWith(selected.Replaces);
            if (state.Boxes.Any(b => b.Id == selected.Id)) owned.Add(selected.Id);
            if (omit.JoinedIds is { } group)
                owned.UnionWith(state.Boxes.Where(b=>b.PageNumber==number && group.Contains(b.Id)).Select(b=>b.Id));
            changed = changed.Where(b => b.Id != selected.Id && omit.JoinedIds?.Contains(b.Id)!=true).ToArray();
        }
        var patches = state.ScanChanges.Where(c => c.Page == number).Concat(omit?.ScanPatches ?? []).ToArray();
        program.Rewrite(page, shows, images, owned, patches, token, omit?.Image?.Operator);
        if (changed.Length == 0) return;
        // Separate graphics contexts even if the original leaves a CTM or nondefault text parameters behind.
        page.NewContentStreamBefore().SetData("q\n"u8.ToArray());
        page.NewContentStreamAfter().SetData("\nQ\n"u8.ToArray());
        foreach (var box in changed)
        {
            token.ThrowIfCancellationRequested();
            var layout = PdfTextLayout.Create(box, fonts);
            var stream = page.NewContentStreamAfter();
            stream.Put(PdfContentProgram.BoxKey, new PdfString(box.Id));
            layout.Draw(new PdfCanvas(stream, page.GetResources(), pdf), space, box);
        }
    }

    private static string Comparable(string value) =>
        string.Concat(value.Where(c => !char.IsWhiteSpace(c))).Normalize(NormalizationForm.FormC);
}
