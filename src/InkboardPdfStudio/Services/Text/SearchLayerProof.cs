using System.IO;
using System.Security.Cryptography;
using System.Text;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Data;
using iText.Kernel.Pdf.Canvas.Parser.Listener;

namespace InkboardPdfStudio.Services.Text;

/// <summary>Verify only the new layer, after writing and subsetting its fonts.</summary>
internal sealed class SearchLayerProof
{
    private readonly Dictionary<int, byte[]> _written = new();
    internal int Count => _written.Count;

    internal void Record(int original, StringBuilder text)
    {
        if (text.Length > 0) _written.Add(original, Digest(text));
    }

    internal void Verify(PdfDocument pdf, CancellationToken token)
    {
        foreach (var number in _written.Keys)
        {
            token.ThrowIfCancellationRequested();
            Verify(pdf.GetPage(number), number, token);
        }
    }

    private static byte[] Digest(StringBuilder text) => SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));

    // Inspect the actual output after font subsetting, before replacing the
    // destination. Only hash the newly appended stream. Older native text,
    // page graphics and pressure-sensitive strokes are outside this proof.
    internal void Verify(PdfPage page, int original, CancellationToken token)
    {
        if (!_written.TryGetValue(original, out var expected)) return;
        var reader = new Reader(token);
        var last = page.GetContentStream(page.GetContentStreamCount() - 1);
        new PdfCanvasProcessor(reader).ProcessContent(last.GetBytes(), page.GetResources());
        if (!Digest(reader.Value).AsSpan().SequenceEqual(expected))
            throw new InvalidDataException($"原第 {original} 页的可搜索文字核对失败，已保留目标文件。");
    }

    private sealed class Reader(CancellationToken token) : IEventListener
    {
        internal StringBuilder Value { get; } = new();
        public ICollection<EventType> GetSupportedEvents() => new[] { EventType.RENDER_TEXT };
        public void EventOccurred(IEventData data, EventType type)
        {
            token.ThrowIfCancellationRequested();
            if (data is not TextRenderInfo text) return;
            if (text.GetTextRenderMode() != 3) throw new InvalidDataException("搜索层出现意外的可见文字。");
            Value.Append(text.GetText());
        }
    }
}
