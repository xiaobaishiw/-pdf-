using System.IO;
using System.Security.Cryptography;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Services.Documents;

// Ordinary saves must preserve the page count. Only a verified full version
// or an explicit structural operation supplies a different expected layout.
internal sealed class PdfPagePlan
{
    private sealed record Expected(PageCoordinates Space, byte[]? Fingerprint = null, bool Margin = false);
    private readonly Expected?[] _pages;
    public int Count => _pages.Length;
    private PdfPagePlan(Expected?[] pages) => _pages = pages;

    internal static PdfPagePlan FromVersion(PdfEngineDocument version) =>
        new(version.PageLayouts.Select(p => new Expected(p.Coordinates)).ToArray());

    internal static PdfPagePlan BeforeChange(string path, PdfFileRevision.Checkpoint disk, PdfPageChange change)
    {
        using var reader = PdfReaders.Open(path, disk.Bytes);
        using var pdf = new PdfDocument(reader);
        if (pdf.GetNumberOfPages() != change.OldCount || reader.HasRebuiltXref() || reader.HasFixedXref())
            throw new InvalidDataException("当前 PDF 的页面或索引已变化，请重新打开。");
        var pages = new Expected?[change.NewCount];
        for (var n = 1; n <= change.OldCount; n++)
        {
            var destination = change.Destination(n);
            if (destination < 1) continue;
            var page = pdf.GetPage(n);
            var space = PageCoordinates.FromPage(page);
            var expand = change.Margin?.Pages.Contains(n) == true;
            if (expand)
            {
                var media = page.GetMediaBox();
                if (!Near(space.X,media.GetLeft()) || !Near(space.Y,media.GetBottom()) ||
                    !Near(space.Width,media.GetWidth()) || !Near(space.Height,media.GetHeight()))
                    throw new InvalidDataException("页面含隐藏的裁切区域，已停止加白边，以免显示原先隐藏的内容。");
                space = change.Margin!.Expand(space);
            }
            pages[destination - 1] = new(space, Fingerprint(page, 0), expand);
        }
        if (change.Duplicate is int original)
            pages[change.Inserted - 1] = pages[change.Destination(original) - 1];
        return new PdfPagePlan(pages);
    }

    private static byte[] Fingerprint(PdfPage page, int skip)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var count = page.GetContentStreamCount();
        if (skip > count) throw Changed();
        for (int i = skip; i < count; i++)
        {
            var bytes = page.GetContentStream(i).GetBytes();
            hash.AppendData(BitConverter.GetBytes(bytes.Length));
            hash.AppendData(bytes);
        }
        return hash.GetHashAndReset();
    }

    private static InvalidDataException Changed() => new("新页面顺序、原始内容或尺寸不符，已保留原文件。");
    private static bool Near(double x,double y) => Math.Abs(x-y) < .012;
    private static bool SameSpace(PageCoordinates a, PageCoordinates b) =>
        a.Rotation == b.Rotation && Near(a.UserUnit,b.UserUnit) && Near(a.X,b.X) && Near(a.Y,b.Y) &&
        Near(a.Width,b.Width) && Near(a.Height,b.Height);

    internal void Verify(PdfDocument pdf)
    {
        if (pdf.GetNumberOfPages() != Count) throw Changed();
        for (var i = 0; i < Count; i++)
        {
            if (_pages[i] is not { } expected) continue;
            var page = pdf.GetPage(i+1);
            if (!SameSpace(expected.Space, PageCoordinates.FromPage(page))) throw Changed();
            if (expected.Fingerprint is { } bytes &&
                !bytes.AsSpan().SequenceEqual(Fingerprint(page,expected.Margin ? 1 : 0))) throw Changed();
        }
    }
}

internal sealed record PdfMargin(IReadOnlySet<int> Pages, string Direction, double Amount)
{
    internal PageCoordinates Expand(PageCoordinates space) =>
        PageOperationService.MapVisibleDirectionToRawDirection(Direction, space.Rotation) switch
        {
            "left" => space with { X = space.X-Amount, Width = space.Width+Amount },
            "right" => space with { Width = space.Width+Amount },
            "top" => space with { Height = space.Height+Amount },
            "bottom" => space with { Y = space.Y-Amount, Height = space.Height+Amount },
            _ => throw new ArgumentOutOfRangeException(nameof(Direction))
        };
}
