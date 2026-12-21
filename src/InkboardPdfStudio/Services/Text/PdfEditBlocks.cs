using System.IO;
using System.Windows;
using System.Windows.Media;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

public enum PdfBlockKind { Text, Picture, Scan, Recognized }

public sealed record PdfEditBlock(string Id, int Page, Rect Bounds, PdfBlockKind Kind, PdfTextBox? TextBox,
    string? ReadOnlyReason = null, string? FontNote = null)
{
    public bool Editable => string.IsNullOrEmpty(ReadOnlyReason);
    internal NativeImagePlacement? Image { get; init; }
    internal IReadOnlyList<ScanLineChange> ScanPatches { get; init; } = [];
    internal ScanLineChange? ScanChange => ScanPatches.FirstOrDefault();
    internal bool ConvertOnApply { get; init; }
    internal Rect? SourceClip { get; init; }
    internal IReadOnlySet<string>? JoinedIds { get; init; }
    internal bool Includes(PdfEditBlock other) => other.Id == Id || JoinedIds?.Contains(other.Id) == true;
    internal IReadOnlyList<TextLine> SourceLines { get; init; } = [];
    public bool IsRecognition => Kind == PdfBlockKind.Recognized;
    // A wide text frame may be almost entirely empty. Preserve the original line
    // positions for native/OCR blocks and use the PDF writer's metrics for our boxes.
    internal IReadOnlyList<Rect>? TextAreas { get; init; }
    internal IReadOnlyList<Rect> Occupied => TextAreas is { Count: > 0 } ? TextAreas : [Bounds];
    internal TextQuad? Orientation
    {
        get
        {
            if (TextBox is { IsOblique: true } text)
                return TextQuad.FromRect(text.LocalBounds).Map(text.PagePoint);
            if (IsRecognition && SourceLines.Count == 1 && SourceLines[0].Atoms is { Count: > 0 } atoms)
            {
                var a = atoms[0].Quad;
                var b = atoms[^1].Quad;
                var d = b.TopRight - a.TopLeft;
                if (Math.Abs(d.X) > .01 && Math.Abs(d.Y) > .01)
                    return new(a.TopLeft,b.TopRight,a.BottomLeft,b.BottomRight);
            }
            return null;
        }
    }
    internal bool Contains(Point point) => Bounds.Contains(point) && (Orientation?.Contains(point, .5) ?? true);
    internal bool Covers(Point point) => (Orientation?.Contains(point, .5) ?? true) && Occupied.Any(r => r.Contains(point));
    public string Tooltip => TextBox?.Locked==true ? "已锁定 · 在多选中解锁" : ReadOnlyReason ?? Kind switch
    {
        PdfBlockKind.Picture => "拖动图片，或拖动控制点调整大小",
        PdfBlockKind.Recognized => "单击在原位改字，应用前可预览，按 Esc 取消",
        _ => "单击编辑，拖动边框移动"
    };
}

/// <summary>Only expose replacements when the entire underlying drawing instruction is accounted for.</summary>
internal static class PdfEditBlocks
{
    private sealed record Row(TextLine Line, TextRunInfo First, int[] Operators, string? Reason, Rect? Cell);

    internal static IReadOnlyList<PdfEditBlock> Read(byte[] source, int pageNumber, PdfStudioState state,
        IReadOnlyList<TextLine> recognized, CancellationToken token)
    {
        using var reader = PdfReaders.Open(source);
        using var document = new PdfDocument(reader);
        var page = document.GetPage(pageNumber);
        var analysis = PdfPageAnalysis.Read(page, token);
        var space = analysis.Space;
        var blocks = new List<PdfEditBlock>();
        var boxes = state.Boxes.Where(b => b.PageNumber == pageNumber).ToList();
        PdfContentProgram? program;
        try { program = PdfContentProgram.Read(page, token, analysis); }
        catch (Exception ex) when (ex is not OperationCanceledException) { program = null; }
        var removed = state.RemovedText.Where(r => r.Page == pageNumber).SelectMany(r => r.Operators)
            .Concat(boxes.SelectMany(b => b.Replaces)).ToHashSet();
        var seenBoxes = new HashSet<string>();
        var used = analysis.Lines.SelectMany((l, i) => l.Atoms.Where(a => a.Run >= 0)
            .Select(a => (Op: analysis.Runs[a.Run].Operator, Row: i))).GroupBy(x => x.Op)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Row).Distinct().Count());
        var rows = new List<Row>();
        var fonts = new PdfEditFonts();
        foreach (var line in PageTextIndex.Ordered(analysis.Lines))
        {
            token.ThrowIfCancellationRequested();
            var runs = line.Atoms.Where(a => a.Run >= 0).Select(a => a.Run).Distinct().Select(i => analysis.Runs[i]).ToArray();
            if (runs.Length == 0) continue;
            var ops = runs.Select(r => r.Operator).Distinct().ToArray();
            if (line.Atoms.Any(a => a.Origin == TextOrigin.EmbeddedOcr))
            {
                foreach (var part in PdfScanTextEditor.RemainingLayer(analysis, line, removed, boxes, token))
                {
                    var allowed = program != null && PdfScanTextEditor.CanReplaceLayer(analysis, part, program, out _);
                    blocks.Add(new($"search-{pageNumber}-{blocks.Count}", pageNumber, part.Bounds,
                        PdfBlockKind.Recognized, null, allowed ? null : "无法单独替换这一行的隐藏文字和图像，已保留原版。")
                        { TextAreas = Words(part).ToArray(), SourceLines = [part] });
                }
                continue;
            }
            if (ops.Any(removed.Contains)) continue;
            var known = ops.Select(i => program?.Owner(i)).OfType<string>().Distinct().ToArray();
            if (known.Length > 0)
            {
                foreach (var id in known) seenBoxes.Add(id);
                if (ops.All(i => program?.Owner(i) is not null)) continue;
            }
            var first = runs[0];
            string? reason = null;
            if (analysis.ProtectedAreas.Any(r => r.IntersectsWith(line.Bounds)))
                reason = "此处包含表单、链接或遮盖区域，保留原版";
            else if (runs.FirstOrDefault(r => r.Restriction != null) is { } limited)
                reason = limited.Restriction + "，已保留原版。";
            else if (runs.Any(r => !r.IsSimple || r.Color is null || r.FontSize < 1 || !double.IsFinite(r.FontSize)))
                reason = "无法确认这行文字的字体或颜色，已保留原版。";
            else if (ops.Any(i => i < 0 || used[i] > 1))
                reason = "多个区块共用同一串字形，已保留原版。";
            else if (program is null)
                reason = "当前页面的绘制指令无法完整读取，已保留原版。";
            else if (program.CheckRemoval(ops.ToHashSet()) is { } restriction)
                reason = restriction + "，已保留原版。";
            else if (runs.Any(r => Math.Abs(Math.IEEERemainder(r.Rotation - first.Rotation,360)) > .08))
                reason = "原文有多个方向，请保留原版";
            else if (runs.Any(r => Math.Abs(r.FontSize - first.FontSize) > first.FontSize * .38))
                reason = "此处有上下标或跨行排版，已保留原版";
            else if (runs.Any(r => r.Text.Contains('\0')) || line.Text.Any(char.IsControl) ||
                !string.Equals(string.Concat(analysis.Runs.Where(r => ops.Contains(r.Operator)).Select(r => r.Text)).Replace(" ", ""),
                    line.Text.Replace(" ", ""), StringComparison.Ordinal))
                reason = "无法完整还原原文编码，保留原版";
            var clip = program?.TextClip(first.Operator);
            rows.Add(new(line, first, ops, reason, clip == space.Bounds ? null : clip));
        }

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var group = new List<Row> { row };
            while (i + 1 < rows.Count && group.Count < 64 && CanJoin(group, rows[i + 1]))
                group.Add(rows[++i]);
            var bounds = group.Aggregate(Rect.Empty, (r, l) => Rect.Union(r, l.Line.Bounds));
            var face = row.First;
            var style = Style(face);
            var originalName = face.Font.Split('+').Last().Replace(" ", "");
            var note = originalName.StartsWith(style.Family.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)
                ? null : $"预览使用 {style.Family}，请核对字形和换行";
            var id = $"native-{pageNumber}-{i}";
            var content = ParagraphText(group);
            var spans = row.Reason is null ? Formatting(group, content, analysis.Runs, style) : [];
            var box = new PdfTextBox(id, pageNumber, content, bounds.X, bounds.Y, bounds.Width, bounds.Height, style)
            {
                Replaces = group.SelectMany(l => l.Operators).Distinct().ToArray(),
                SourceFingerprint = program?.Fingerprint,
                FirstBaseline = face.Ascent + row.Line.Atoms[0].Quad.Bounds.Top - bounds.Top,
                Formatting = spans,
                LineSpacing = group.Count > 1 ? (group[^1].Line.Bounds.Y - group[0].Line.Bounds.Y) / (group.Count - 1) : null
            };
            var blocked = row.Reason;
            if (face.Rotation != 0 && blocked == null)
            {
                // Only a complete, uniformly oriented, independent native line
                // reaches this point. Work in reading coordinates without
                // flattening the page or changing adjacent text operators.
                var axes = new TextAxes(face.Rotation);
                var line = row.Line.Map(axes.Align);
                var local = line.Bounds;
                var frame = axes.Project(local);
                var measured = line.Atoms.Where(a => !a.IsSpace).ToArray();
                if (measured.Length == 0 || measured.Any(a =>
                    Math.Abs(a.Quad.TopLeft.Y - measured[0].Quad.TopLeft.Y) > style.Size * .10 ||
                    Math.Abs(a.Quad.Height - measured[0].Quad.Height) > style.Size * .13) ||
                    !space.Bounds.Contains(frame) || row.Cell is { } cell && !cell.Contains(frame))
                    blocked = "旋转文字跨越基线或裁剪边界，已保留原版。";
                else
                {
                    try
                    {
                        var flat = box with { X = 0, Y = 0, Width = 10_000_000, Height = local.Height, FirstBaseline = face.Ascent };
                        var natural = PdfTextLayout.Create(flat, fonts);
                        var scale = local.Width / natural.Width;
                        if (scale is >= .70 and <= 1.45 && natural.RowCount == 1)
                        {
                            box = flat with
                            {
                                X = frame.Left, Y = frame.Top, Width = local.Width,
                                Rotation = face.Rotation, HorizontalScale = scale
                            };
                            bounds = box.Bounds;
                        }
                        else blocked = "无法匹配旋转文字的字宽，已保留原版。";
                    }
                    catch (InvalidDataException) { blocked = "无法匹配旋转文字的字体，已保留原版。"; }
                }
            }
            blocks.Add(new(id, pageNumber, bounds, PdfBlockKind.Text, box, blocked, note)
            {
                SourceClip = row.Cell,
                TextAreas = group.SelectMany(r => Words(r.Line)).ToArray(),
                SourceLines = group.Select(r => r.Line).ToArray()
            });
        }

        // Scanners often store one sheet as dozens of abutting strips or
        // tiles. They form a single background, never independent drag targets.
        var tiled = TiledBackground(analysis);
        if (!tiled.IsEmpty)
            blocks.Add(new($"sheet-{pageNumber}", pageNumber, tiled, PdfBlockKind.Scan, null, "扫描页底图"));
        foreach (var item in analysis.Images)
        {
            var q = item.Quad;
            var b = q.Bounds;
            if (b.Width < 4 || b.Height < 4 || !tiled.IsEmpty && tiled.Contains(b)) continue;
            var scan = b.Width * b.Height > space.Size.Width * space.Size.Height * .62;
            var placement = state.ImagePlacements.FirstOrDefault(x => x.Page == pageNumber && x.Operator == item.Operator) ??
                new NativeImagePlacement(pageNumber, program?.Fingerprint ?? "", item.Operator, b, b);
            string? reason = null;
            if (scan) reason = "扫描页底图";
            else if (state.ScanChanges.Any(change => change.Page == pageNumber && change.Operator == item.Operator))
                reason = "已在图片原位编辑文字，保留图片位置";
            else if (program is null || !item.CanMove || !program.CanMove(item.Operator, item.Name) ||
                (q.TopLeft - b.TopLeft).Length > .05 || (q.BottomRight - b.BottomRight).Length > .05 ||
                !space.Bounds.Contains(b) || analysis.ProtectedAreas.Any(a => a.IntersectsWith(b)) ||
                analysis.Lines.Any(l => l.Bounds.IntersectsWith(b)) ||
                analysis.Images.Any(img => !ReferenceEquals(img, item) && img.Quad.Bounds.IntersectsWith(b)))
                reason = "图片与文字、裁剪或其他对象相连，保留原位";
            blocks.Add(new($"image-{pageNumber}-{blocks.Count}", pageNumber, placement.Destination,
                scan ? PdfBlockKind.Scan : PdfBlockKind.Picture, null, reason)
            { Image = placement });
        }

        // Use the same visible OCR rows for hit testing and for editing.
        // Keep every raw row for the independent pixel/adjacency checks.
        var visible = PageTextIndex.MergeRecognized([], recognized.Where(l => l.HasOcr && !l.Excluded));
        foreach (var line in visible)
        {
            if (line.Atoms.All(a => a.IsSpace) || analysis.Lines.Any(native =>
                native.Bounds.IntersectsWith(line.Bounds) && line.Atoms.Any(a => !a.IsSpace &&
                    native.Atoms.Any(other => !other.IsSpace && PageTextIndex.OverlapsText(a, other))))) continue;
            var reason = line.Atoms.Any(a => a.Origin != TextOrigin.Recognized)
                ? "插入的图片可在阅读模式下校对或复制为新框" : null;
            blocks.Add(new($"ocr-{pageNumber}-{blocks.Count}", pageNumber, line.Bounds, PdfBlockKind.Recognized, null, reason)
                { TextAreas = Words(line).ToArray(), SourceLines = [line] });
        }
        foreach (var b in boxes)
        {
            token.ThrowIfCancellationRequested();
            var reason = !b.Modified && !seenBoxes.Contains(b.Id) ? "找不到匹配的原始文本框，保留原版" : null;
            IReadOnlyList<Rect>? areas = null;
            if (reason is null)
            {
                try { areas = PdfTextLayout.Create(b, fonts).PaintedAreas; }
                catch (InvalidDataException) { /* Unavailable font or malformed content. Protect the full frame. */ }
            }
            blocks.Add(new(b.Id, pageNumber, b.Bounds, PdfBlockKind.Text, b, reason) { TextAreas = areas });
        }
        return blocks;
    }

    private static Rect TiledBackground(PdfPageAnalysis analysis)
    {
        if (analysis.Images.Count < 2) return Rect.Empty;
        var page = analysis.Space.Bounds;
        var parts = analysis.Images.Select(i => i.Quad.Bounds).Where(r => r.Width >= 4 && r.Height >= 4).ToArray();
        if (parts.Length < 2) return Rect.Empty;
        var bounds = parts.Aggregate(Rect.Empty, Rect.Union);
        var area = bounds.Width * bounds.Height;
        if (area < page.Width * page.Height * .32) return Rect.Empty;
        var coverage = parts.Sum(r => r.Width * r.Height) / area;
        if (coverage is < .965 or > 1.04) return Rect.Empty;
        // Validate real seams, not just the sum of overlapping picture areas.
        foreach (var r in parts.Take(64))
        {
            if (!parts.Any(b => ((Math.Abs(r.Right-b.Left) < 1 || Math.Abs(r.Left-b.Right) < 1)
                        && Math.Min(b.Bottom, r.Bottom) - Math.Max(b.Top, r.Top) > 2)
                    || ((Math.Abs(r.Bottom-b.Top) < 1 || Math.Abs(r.Top-b.Bottom) < 1)
                        && Math.Min(b.Right, r.Right) - Math.Max(b.Left, r.Left) > 2))) return Rect.Empty;
        }
        return bounds;
    }

    private static PdfTextStyle Style(TextRunInfo run)
    {
        var style = PdfEditFonts.FromSource(run.Font, run.FontSize, run.Color ?? Colors.Black);
        return run.Stroked ? style with { Bold = true } : style;
    }

    private static IReadOnlyList<TextStyleSpan> Formatting(IEnumerable<Row> rows, string content,
        IReadOnlyList<TextRunInfo> runs, PdfTextStyle basis)
    {
        var spans = new List<TextStyleSpan>();
        var offset = 0;
        var styles = new Dictionary<int, PdfTextStyle>();
        foreach (var row in rows)
        {
            offset = content.IndexOf(row.Line.Text, offset, StringComparison.Ordinal);
            if (offset < 0) throw new InvalidDataException("无法定位行内文字样式");
            var atoms = row.Line.Atoms;
            int spaceEnd = 0;
            double advance = 0;
            for (int i = 0; i < atoms.Count; i++)
            {
                var atom = atoms[i];
                if (atom.Run >= 0)
                {
                    if (!styles.TryGetValue(atom.Run, out var style))
                    {
                        var run = runs[atom.Run];
                        style = styles[atom.Run] = Style(run);
                    }
                    // Word can encode code indentation with narrower advances
                    // than Courier's normal 0.6 em. Preserve the measured width
                    // of each space run in both the inline view and PDF writer.
                    // Never stretch visible letters to compensate for tabs.
                    if (atom.Value == " " && style.Family == "Courier New" &&
                        (i > 0 && atoms[i-1].Value == " " || i+1 < atoms.Count && atoms[i+1].Value == " "))
                    {
                        if (i >= spaceEnd)
                        {
                            spaceEnd = i + 1;
                            while (spaceEnd < atoms.Count && atoms[spaceEnd].Value == " ") spaceEnd++;
                            var right = spaceEnd < atoms.Count ? atoms[spaceEnd].Quad.TopLeft.X : atoms[spaceEnd-1].Quad.TopRight.X;
                            advance = (right - atom.Quad.TopLeft.X) / (spaceEnd - i);
                        }
                        var ratio = advance / (.6 * style.Size);
                        if (ratio is >= .65 and <= 1.35 && Math.Abs(1-ratio) > .03)
                            style = style with { Size = Math.Clamp(Math.Round(advance / .6, 2), 1, 512) };
                    }
                    if (style != basis)
                    {
                        if (spans.LastOrDefault() is { } last && last.Start + last.Length == offset && last.Style == style)
                            spans[^1] = last with { Length = last.Length + atom.Value.Length };
                        else spans.Add(new(offset, atom.Value.Length, style));
                    }
                }
                offset += atom.Value.Length;
            }
        }
        return spans;
    }

    private static IEnumerable<Rect> Words(TextLine line)
    {
        if (line.Atoms.Count > 0 && line.Atoms[0].Quad.Direction is { } d && Math.Abs(d.X) > .001 && Math.Abs(d.Y) > .001)
        {
            foreach (var atom in line.Atoms)
                if (!atom.IsSpace) yield return atom.Quad.Bounds;
            yield break;
        }
        var area = Rect.Empty;
        foreach (var atom in line.Atoms)
        {
            if (atom.IsSpace)
            {
                if (!area.IsEmpty) yield return area;
                area = Rect.Empty;
            }
            else area.Union(atom.Quad.Bounds);
        }
        if (!area.IsEmpty) yield return area;
    }

    // Keep explicit breaks for short rows, section endings and lists. A contiguous
    // paragraph can then flow in both directions when the user changes the line width.
    private static string ParagraphText(IReadOnlyList<Row> rows)
    {
        var width = rows.Max(r => r.Line.Bounds.Width);
        var result = new System.Text.StringBuilder(rows[0].Line.Text);
        for (var i = 1; i < rows.Count; i++)
        {
            var previous = rows[i - 1].Line;
            result.Append(PdfParagraphs.Separator(previous.Text, rows[i].Line.Text, previous.Bounds.Width < width * .77));
            result.Append(rows[i].Line.Text);
        }
        return result.ToString();
    }

    private static bool CanJoin(List<Row> group, Row next)
    {
        var first = group[0];
        var last = group[^1];
        if (first.First.Rotation != 0 || next.First.Rotation != 0 ||
            first.Reason != null || next.Reason != null || first.Cell != next.Cell || next.First.Font != first.First.Font ||
            next.First.Color != first.First.Color || Math.Abs(next.First.FontSize - first.First.FontSize) > .2) return false;
        // Code, aligned values and console output have intentional hard
        // returns. Joining them as a paragraph can also destroy indentation.
        if (Style(first.First).Family is "Consolas" or "Courier New") return false;
        var a = last.Line.Bounds;
        var b = next.Line.Bounds;
        var advance = b.Y - a.Y;
        var em = first.First.FontSize;
        if (advance < em * .96 || advance > em * 1.8 || Math.Abs(b.X - first.Line.Bounds.X) > em * .42 ||
            a.Width < em * 3 || b.Width < em * 2) return false;
        return group.Count < 2 || Math.Abs(group[1].Line.Bounds.Y - first.Line.Bounds.Y - advance) < em * .14;
    }
}
