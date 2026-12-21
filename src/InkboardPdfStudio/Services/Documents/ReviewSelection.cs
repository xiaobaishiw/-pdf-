using System.IO;
using System.Text;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>Only rows visible under the current scope, in original page order.</summary>
internal sealed record ReviewSelection(ReviewItem[] Items, bool Filtered, bool Incomplete)
{
    internal int[] Pages { get; } = Items.Select(x => x.PageNumber).Distinct().Order().ToArray();
    internal string Summary => $"{Pages.Length} 页 · {Items.Length} 条";

    internal byte[] Markdown(string source, CancellationToken token)
    {
        if (Items.Length == 0) throw new InvalidOperationException("当前没有可导出的重点。");
        token.ThrowIfCancellationRequested();
        var text = new StringBuilder("# 讲义重点\n\n");
        text.Append("**来源**　").Append(Plain(Path.GetFileName(source))).Append("\n\n");
        text.Append(Filtered ? "当前筛选" : "全部重点").Append(" · ").Append(Summary);
        var strokes = Items.Sum(i => (long)i.Strokes);
        if (strokes > 0) text.Append($" · {strokes} 笔");
        text.Append("\n\n");
        if (Incomplete)
            text.Append("> 部分重点未能完整读取。请按页码核对原文件。\n\n");
        if (Items.Any(item => item.Strokes > 0 && item.Quote.Length > 0))
            text.Append("> 荧光笔摘录取自笔画下的文字，请对照原页核对。未匹配的笔迹按页计数。\n\n");
        else if (strokes > 0)
            text.Append("> 笔迹按页计数。请在原件中查看手写内容及荧光笔位置。\n\n");
        foreach (var group in Items.GroupBy(i => i.PageNumber).OrderBy(g => g.Key))
        {
            token.ThrowIfCancellationRequested();
            text.Append($"## 第 {group.Key} 页\n\n");
            foreach (var row in group)
            {
                token.ThrowIfCancellationRequested();
                text.Append("- **").Append(Plain(row.Label)).Append(row.External ? "（原有）" : "").Append("**　");
                if (row.Quote.Length > 0) text.Append(Plain(row.Quote));
                else if (row.Strokes > 0) text.Append($"{row.Strokes} 笔");
                else if (row.Text.Length == 0) text.Append("请查看原文位置");
                if (row.Strokes == 0 && row.Text.Length > 0 && row.Text != row.Quote)
                {
                    if (row.Quote.Length > 0) text.Append("  \n  备注　");
                    text.Append(Plain(row.Text));
                }
                text.Append('\n');
                if (text.Length > 16 * 1024 * 1024)
                    throw new InvalidDataException("摘录过长，请按关键词或类型筛选后分次导出。");
            }
            text.Append('\n');
        }
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    // Treat embedded documents' content and file names as literal prose.
    // No generated HTML, clickable targets, image references or local paths.
    private static string Plain(string value)
    {
        var result = new StringBuilder();
        foreach (var raw in value.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (result.Length > 0) result.Append("  \n  ");
            for (var i = 0; i < line.Length; i++)
            {
                var ch = line[i];
                switch (ch)
                {
                    case '&': result.Append("&amp;"); break;
                    case '<': result.Append("&lt;"); break;
                    case '>': result.Append("&gt;"); break;
                    case '\t': result.Append(' '); break;
                    case '\\' or '`' or '*' or '_' or '{' or '}' or '[' or ']' or '(' or ')' or
                        '!' or '#' or '~' or '|' or '$' or '^':
                        result.Append('\\').Append(ch);
                        break;
                    case '-' or '+' or '=' when i == 0:
                        result.Append('\\').Append(ch);
                        break;
                    case '.' when i > 0 && char.IsDigit(line[i - 1]) && (i + 1 == line.Length || line[i + 1] == ' '):
                        result.Append("\\.");
                        break;
                    case '@':
                        result.Append("&#64;");
                        break;
                    case '.' when i >= 3 && line.AsSpan(i - 3, 3).Equals("www", StringComparison.OrdinalIgnoreCase):
                        result.Append("&#46;");
                        break;
                    case ':' when line.AsSpan(i).StartsWith("://", StringComparison.Ordinal):
                        result.Append("&#58;");
                        break;
                    default:
                        if (!char.IsControl(ch) && ch is not (>= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069'))
                            result.Append(ch);
                        break;
                }
            }
        }
        return result.ToString();
    }
}
