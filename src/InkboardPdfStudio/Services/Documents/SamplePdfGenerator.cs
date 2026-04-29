using System.Globalization;
using System.IO;
using System.Text;

namespace InkboardPdfStudio.Services.Documents;

internal static class SamplePdfGenerator
{
    public static string EnsureSamplePdf(string destinationPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);

        if (!File.Exists(destinationPath))
        {
            File.WriteAllBytes(destinationPath, BuildPdfBytes());
        }

        return destinationPath;
    }

    private static byte[] BuildPdfBytes()
    {
        var pages = new[]
        {
            new[]
            {
                "Inkboard PDF Studio",
                "\u81EA\u52A8\u751F\u6210\u7684\u9A8C\u6536\u793A\u4F8B\u6587\u6863",
                "\u5F53\u672A\u624B\u52A8\u6253\u5F00 PDF \u65F6\uFF0C\u5C06\u4F18\u5148\u52A0\u8F7D\u8FD9\u4EFD\u6587\u6863\u3002"
            },
            new[]
            {
                "\u67E5\u9605\u6D41\u7A0B",
                "\u9875\u9762\u7F29\u7565\u56FE\u3001\u6807\u9898\u548C\u9875\u7801\u7EDF\u8BA1\u90FD\u6765\u81EA\u771F\u5B9E\u6587\u6863\u72B6\u6001\u3002",
                "\u53EF\u4EE5\u4F7F\u7528\u5DE6\u4FA7\u680F\u6216\u5E95\u90E8\u6309\u94AE\u5728\u9875\u9762\u95F4\u5207\u6362\u3002"
            },
            new[]
            {
                "\u7F16\u8F91\u5DE5\u4F5C\u533A",
                "\u4E2D\u95F4\u753B\u5E03\u4F1A\u76F4\u63A5\u663E\u793A\u771F\u5B9E\u7684 PDF \u9875\u9762\u56FE\u7247\u3002",
                "\u8FD9\u6837\u53EF\u4EE5\u5728\u4FDD\u7559\u73B0\u6709\u58F3\u5C42\u7684\u540C\u65F6\uFF0C\u8BA9\u663E\u793A\u5C42\u66F4\u7B80\u6D01\u3002"
            },
            new[]
            {
                "\u9A8C\u6536\u68C0\u67E5\u9879",
                "\u53EF\u4EE5\u901A\u8FC7\u201C\u6253\u5F00 PDF\u201D\u9009\u62E9\u5176\u4ED6\u6587\u6863\u6765\u66FF\u6362\u8FD9\u4EFD\u793A\u4F8B\u3002",
                "\u5728\u6BCF\u6B21\u5168\u65B0\u8FD0\u884C\u65F6\uFF0C\u7CFB\u7EDF\u90FD\u4F1A\u81EA\u52A8\u51C6\u5907\u8FD9\u4EFD\u793A\u4F8B\u3002"
            }
        };

        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Join(" ", Enumerable.Range(0, pages.Length).Select(index => $"{3 + (index * 2)} 0 R"))}] /Count {pages.Length} >>"
        };

        for (var index = 0; index < pages.Length; index++)
        {
            var pageObjectId = 3 + (index * 2);
            var contentObjectId = pageObjectId + 1;
            objects.Add(
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 {3 + (pages.Length * 2)} 0 R >> >> /Contents {contentObjectId} 0 R >>");
            objects.Add(BuildContentStream(pages[index], index + 1, pages.Length));
        }

        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");

        var builder = new StringBuilder();
        var offsets = new List<int> { 0 };
        builder.AppendLine("%PDF-1.4");

        for (var index = 0; index < objects.Count; index++)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(builder.ToString()));
            builder.AppendLine(FormattableString.Invariant($"{index + 1} 0 obj"));
            builder.AppendLine(objects[index]);
            builder.AppendLine("endobj");
        }

        var xrefOffset = Encoding.ASCII.GetByteCount(builder.ToString());
        builder.AppendLine("xref");
        builder.AppendLine(FormattableString.Invariant($"0 {objects.Count + 1}"));
        builder.AppendLine("0000000000 65535 f ");

        foreach (var offset in offsets.Skip(1))
        {
            builder.AppendLine(FormattableString.Invariant($"{offset:0000000000} 00000 n "));
        }

        builder.AppendLine("trailer");
        builder.AppendLine(FormattableString.Invariant($"<< /Size {objects.Count + 1} /Root 1 0 R >>"));
        builder.AppendLine("startxref");
        builder.AppendLine(xrefOffset.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine("%%EOF");

        return Encoding.ASCII.GetBytes(builder.ToString());
    }

    private static string BuildContentStream(IReadOnlyList<string> lines, int pageNumber, int totalPages)
    {
        var streamBuilder = new StringBuilder();
        streamBuilder.AppendLine("BT");
        streamBuilder.AppendLine("/F1 28 Tf");
        streamBuilder.AppendLine("56 760 Td");
        streamBuilder.AppendLine(FormattableString.Invariant($"({Escape(lines[0])}) Tj"));
        streamBuilder.AppendLine("0 -42 Td");
        streamBuilder.AppendLine("/F1 16 Tf");
        streamBuilder.AppendLine(FormattableString.Invariant($"({Escape(lines[1])}) Tj"));
        streamBuilder.AppendLine("0 -26 Td");
        streamBuilder.AppendLine(FormattableString.Invariant($"({Escape(lines[2])}) Tj"));
        streamBuilder.AppendLine("0 -56 Td");
        streamBuilder.AppendLine(FormattableString.Invariant($"(\u7B2C {pageNumber} / \u5171 {totalPages} \u9875) Tj"));
        streamBuilder.AppendLine("ET");

        var stream = streamBuilder.ToString();
        return FormattableString.Invariant($"<< /Length {Encoding.ASCII.GetByteCount(stream)} >>\nstream\n{stream}endstream");
    }

    private static string Escape(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);
}
