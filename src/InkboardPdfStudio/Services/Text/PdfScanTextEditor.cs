using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Editor.Ink;
using SkiaSharp;

namespace InkboardPdfStudio.Services.Text;

/// <summary>
/// Separate printed text from smooth paper and neighbouring graphics.
/// Only the selected placement receives a new image resource.
/// Never paint over arbitrary page content, mutate a shared resource, or use OCR as redaction.
/// </summary>
internal static partial class PdfScanTextEditor
{
    internal sealed record Candidate(IReadOnlyList<ScanLineChange> Changes, PdfTextBox Box);
    // Mark the lossless fallback so the next edit still accounts for
    // subsampled edges on the remaining lines of the original JPEG.
    private static readonly PdfName SourceFilter = new("InkboardSourceFilter");
    private sealed record Raster(PdfStream Stream, int Width, int Height, int Channels, byte[] Data, bool IsJpeg)
    {
        public bool HasJpegEdges => IsJpeg ||
            PdfName.DCTDecode.Equals(Stream.GetAsName(SourceFilter));

        public (int R, int G, int B) Color(int x, int y)
        {
            var i = (y * Width + x) * Channels;
            return Channels == 1 ? (Data[i], Data[i], Data[i]) : (Data[i], Data[i + 1], Data[i + 2]);
        }
    }

    // The original stream is immutable. Preview operators may have changed
    // numbers, so project the surviving original glyphs into the same rows
    // a new reader will see. Preserve their original run indices for writing.
    internal static IEnumerable<TextLine> RemainingLayer(PdfPageAnalysis page, TextLine row,
        IReadOnlySet<int> removed, IEnumerable<PdfTextBox> boxes, CancellationToken token)
    {
        bool Deleted(TextAtom a) => a.Run >= 0 && removed.Contains(page.Runs[a.Run].Operator);
        if (removed.Count == 0 || !row.Atoms.Any(Deleted)) return [row];
        // Group regenerates synthetic gaps. A real space owns a PDF glyph.
        return PdfPageAnalysis.Group(row.Atoms.Where(a => !Deleted(a) &&
            (!a.IsSpace || a.Run >= 0 && page.Runs[a.Run].Text.Any(char.IsWhiteSpace))), token,
            gap => boxes.Any(b => b.Replaces.Count > 0 && b.Bounds.Contains(gap.Center)));
    }

    private static TextLine? FindLayer(PdfPageAnalysis page, TextLine context,
        ScanTextFragment? fragment, PdfStudioState state, int number, CancellationToken token)
    {
        var boxes = state.Boxes.Where(b => b.PageNumber == number).ToArray();
        var removed = state.RemovedText.Where(r => r.Page == number).SelectMany(r => r.Operators)
            .Concat(boxes.SelectMany(b => b.Replaces)).ToHashSet();
        TextLine? found = null;
        foreach (var original in page.Lines.Where(l => l.Atoms[0].Origin == TextOrigin.EmbeddedOcr &&
            l.Bounds.IntersectsWith(context.Bounds)))
        foreach (var row in RemainingLayer(page, original, removed, boxes, token))
        {
            if (row.Bounds != context.Bounds || row.Atoms.Count != context.Atoms.Count ||
                !row.Atoms.Zip(context.Atoms).All(pair => pair.First.Value == pair.Second.Value &&
                    pair.First.Quad == pair.Second.Quad && pair.Second.Origin == TextOrigin.EmbeddedOcr)) continue;
            if (found != null) return null;
            found = fragment == null ? row :
                new TextLine(row.Atoms.Skip(fragment.First).Take(fragment.End - fragment.First).ToArray());
        }
        return found;
    }

    // The hidden glyphs must be removable in their entirety. Text used as a
    // clipping path (mode 7), shared operators and fragments from a form are
    // never equivalent to a simple invisible search layer (mode 3).
    internal static bool CanReplaceLayer(PdfPageAnalysis page, TextLine line, PdfContentProgram program, out int[] shows)
    {
        shows = [];
        if (line.Atoms.Any(a => a.Origin != TextOrigin.EmbeddedOcr || a.Run < 0 || a.Run >= page.Runs.Count) ||
            line.Text.Any(char.IsControl) ||
            page.ProtectedAreas.Any(b => b.IntersectsWith(line.Bounds)) ||
            !page.Images.Any(i => i.Quad.Bounds.IntersectsWith(line.Bounds))) return false;
        var ops = line.Atoms.Select(a => page.Runs[a.Run].Operator).ToHashSet();
        if (ops.Count == 0 || !program.CanRemove(ops)) return false;
        // One Tj can encode an entire sentence. Never remove it for just one
        // word, even if that word occurs again in an overlapping hidden layer.
        var affected = page.Lines.SelectMany(l => l.Atoms)
            .Where(a => !a.IsSpace && a.Run >= 0 && ops.Contains(page.Runs[a.Run].Operator));
        if (!affected.SequenceEqual(line.Atoms.Where(a => !a.IsSpace))) return false;
        var runs = page.Runs.Where(r => ops.Contains(r.Operator)).ToArray();
        if (runs.Any(r => !r.CanReplaceHidden) ||
            string.Concat(runs.Select(r => r.Text)).Replace(" ", "") != line.Text.Replace(" ", "")) return false;
        shows = ops.Order().ToArray();
        return true;
    }

    internal const int MaxLines = 16;

    internal static bool CanFollow(TextLine first, TextLine next)
    {
        var a = first.Bounds;
        var b = next.Bounds;
        var height = Math.Max(a.Height, b.Height);
        return first.Atoms[0].Origin == next.Atoms[0].Origin && Math.Min(a.Height, b.Height) >= height * .70 &&
            Math.Abs(a.Left - b.Left) <= Math.Max(2, height * .38) &&
            b.Top > a.Bottom && b.Top - a.Bottom <= height * 1.1;
    }

    internal static Candidate Inspect(byte[] source, int number, IReadOnlyList<TextLine> lines,
        IReadOnlyList<TextLine> neighbors, PdfStudioState state, CancellationToken token,
        ScanTextFragment? fragment = null)
    {
        if (fragment != null && (lines.Count != 1 || !ReferenceEquals(fragment.Source, lines[0])))
            throw Restricted("选区对应的识别行已变化");
        if (lines.Count is 0 or > MaxLines || lines.Any(l => l.Atoms.Count == 0) ||
            lines.Zip(lines.Skip(1)).Any(pair => !CanFollow(pair.First, pair.Second)))
            throw Restricted("选区包含不同段落或分栏，请按段或行选择");
        using var pdf = new PdfDocument(PdfReaders.Open(source));
        var page = pdf.GetPage(number);
        var analysis = PdfPageAnalysis.Read(page, token);
        var program = PdfContentProgram.Read(page, token, analysis);
        var decoded = new Dictionary<(string Name, int? Placement), Raster>();
        var fonts = new PdfEditFonts();
        var rows = new List<Candidate>();
        foreach (var line in lines)
        {
            token.ThrowIfCancellationRequested();
            rows.Add(InspectRow(page, number, line, neighbors, state, analysis, program, decoded, fonts, token, fragment));
        }
        if (rows.Count == 1) return rows[0];
        if (rows.Any(r => r.Box.Rotation != 0)) throw Restricted("旋转文字请逐行修改");

        // Keep hard line breaks. Erase only verified strips, never the bounding
        // rectangle between them. All rows are validated before publishing any.
        var first = rows[0].Box;
        var widest = rows.MaxBy(r => r.Box.Width)!.Box;
        var style = widest.Style;
        var leading = (rows[^1].Box.Y - first.Y) / (rows.Count - 1);
        static int Difference(Color a, Color b) =>
            Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
        if (leading < style.Size * 1.05 || rows.Where((r, index) =>
            Math.Abs(r.Box.X - first.X) > Math.Max(2, style.Size * .25) ||
            Math.Abs(r.Box.Y - first.Y - index * leading) > Math.Max(2, style.Size * .22) ||
            Math.Abs(r.Box.Style.Size - style.Size) > style.Size * .18 ||
            Difference(r.Box.Style.Foreground, style.Foreground) > 24 ||
            Difference(r.Changes[0].Paper, rows[0].Changes[0].Paper) > 10).Any())
            throw Restricted("这些行的字形、底色或间距不同，请分行编辑");
        var lineWidth = rows.Max(r => r.Box.Width * style.Size / r.Box.Style.Size * widest.WidthScale / r.Box.WidthScale);
        var spans = new List<TextStyleSpan>();
        var offset = 0;
        foreach (var row in rows)
        {
            foreach (var span in row.Box.Formatting)
                spans.Add(span with { Start = offset + span.Start, Style = span.Style with { Size = style.Size } });
            offset += row.Box.Text.Length + 1;
        }
        var box = first with
        {
            Text = string.Join("\n", rows.Select(r => r.Box.Text)),
            Style = style,
            Formatting = spans,
            HorizontalScale = widest.WidthScale,
            TrackingEm = rows.All(r => Math.Abs(r.Box.Tracking-widest.Tracking) < .018) ? widest.Tracking : 0,
            Width = Math.Min(analysis.Space.Size.Width - first.X, Math.Max(lineWidth, widest.Width)),
            Height = Math.Min(analysis.Space.Size.Height - first.Y, leading * (rows.Count - 1) + style.Size * 1.16),
            LineSpacing = leading,
            Replaces = rows.SelectMany(r => r.Box.Replaces).Distinct().ToArray()
        };
        var layout = PdfTextLayout.Create(box, fonts);
        if (layout.Height > box.Height + .05 || layout.PaintedAreas.Any(area =>
                !rows.Any(row => row.Changes[0].Region.IntersectsWith(area))))
            throw Restricted("无法保留所选行的原有换行，请分行编辑");
        layout.CheckPage(analysis.Space, box);
        return new(rows.SelectMany(r => r.Changes).ToArray(), box);
    }

    private static Candidate InspectRow(PdfPage page, int number, TextLine context, IReadOnlyList<TextLine> neighbors,
        PdfStudioState state, PdfPageAnalysis analysis, PdfContentProgram program, Dictionary<(string Name, int? Placement), Raster> decoded,
        PdfEditFonts fonts, CancellationToken token, ScanTextFragment? fragment)
    {
        var line = fragment?.Selected ?? context;
        var embedded = line.Atoms.All(a => a.Origin == TextOrigin.EmbeddedOcr);
        if (line.Confidence < .82) throw Restricted("识别把握较低，请校对后再编辑");
        // With a square detection the two longest sides can be swapped.
        // Only isolated local labels and numerals have no word direction.
        var symbol = !embedded && line.Atoms.Count == 1 && line.Confidence >= .92 &&
            line.Text.Length == 1 && char.IsLetterOrDigit(line.Text[0]) &&
            line.Bounds.Width >= line.Bounds.Height * .46 && line.Bounds.Width <= line.Bounds.Height * 1.35;
        // Short, upright numbers in square boxes often have a 90 degree
        // detector axis. Require a second, visual check of the upright ink.
        var compactNumber = !embedded && line.Text.Length is 1 or 2 && line.Text.All(char.IsAsciiDigit) &&
            line.Confidence >= (line.Text.Length == 1 ? .86 : .94) &&
            line.Bounds.Width >= line.Bounds.Height * .46 && line.Bounds.Width <= line.Bounds.Height * 1.9;
        var tolerance = embedded ? .04 : Math.Max(.04, Math.Min(.125, line.Bounds.Height * .19 / Math.Max(.01, line.Bounds.Width)));
        if (line.Atoms.Count is < 1 or > 360 || line.Atoms.Any(a => !embedded && a.Origin != TextOrigin.Recognized))
            throw Restricted("请选取一行印刷文字");
        double rotation = 0;
        var tiltedContext = fragment != null && context.Atoms.Any(a => a.Quad.Direction.X <= 0 ||
            Math.Abs(a.Quad.Direction.Y) > a.Quad.Width * .125);
        if (tiltedContext || !symbol && !compactNumber && line.Atoms.Any(a => a.Quad.Direction.X <= 0 ||
            Math.Abs(a.Quad.Direction.Y) > a.Quad.Width * tolerance))
        {
            rotation = ReadingAngle(context);
            if (fragment != null && (!fragment.HasWordGaps ||
                Math.Abs(Math.IEEERemainder(ReadingAngle(line) - rotation, 360)) > 1.25))
                throw Restricted("旋转文字请选取空格分开的完整词，或点“编辑文字”编辑整行");
        }
        var textBounds = rotation == 0 ? line.Bounds : line.Map(new TextAxes(rotation).Align).Bounds;
        TextLine? hidden = null;
        int[] operators = [];
        if (embedded)
        {
            hidden = FindLayer(analysis, context, fragment, state, number, token);
            if (hidden == null || !CanReplaceLayer(analysis, hidden, program, out operators))
                throw Restricted(fragment == null ? "无法单独移除此处的隐藏文字层" :
                    "所选字词与邻字共用隐藏文字指令，请选完整行或点“编辑文字”");
        }
        bool focusWord = false;
        var region = Rect.Empty;
        var alignedWindow = Rect.Empty;
        var rowLimits = new List<ScanRowLimit>();
        var columnLimits = new List<ColumnCut>();
        (ScanLineChange[] Changes, ScanInkSeparation.Result Result) ReadWindow(Rect window, bool verifyMargin = false)
        {
            // Work in the coordinate system of the original pixels. Internal seams
            // often cut straight through letters, so inspect the OUTER border once.
            var tiles = new List<Tile>();
            var pixelsRead = decoded.Values.Sum(r => (long)r.Width * r.Height);
            foreach (var image in analysis.Images)
            {
                var b = image.Quad.Bounds;
                var part = Rect.Intersect(window, b);
                if (part.IsEmpty || part.Width < .001 || part.Height < .001) continue;
                if (!image.CanMove || !program.CanPatch(image.Operator, image.Name, part) ||
                    state.ImagePlacements.Any(x => x.Page == number && x.Operator == image.Operator))
                    throw Restricted("图片有遮挡或复杂裁剪");
                var turn = Tile.QuarterTurns(image.Quad);
                if (turn != 0 && fragment != null && rotation == 0)
                    throw Restricted("旋转底图请选完整行，或点“编辑文字”在行内改字");
                token.ThrowIfCancellationRequested();
                // Consecutive edits use the same immutable PDF. Reconstruct the paper
                // under previously converted words before sampling a neighbour. One
                // XObject can appear more than once, so scope repairs to its placement.
                var prior = state.ScanChanges.Where(c => c.Page == number && c.Operator == image.Operator &&
                    c.Name == image.Name && c.Fingerprint == program.Fingerprint).ToArray();
                (string, int?) key = (image.Name, prior.Length == 0 ? null : image.Operator);
                if (!decoded.TryGetValue(key, out var raster))
                {
                    raster = decoded[key] = Decode(page, image.Name);
                    if (prior.Length > 0) RestorePixels(raster, prior, token);
                    pixelsRead += (long)raster.Width * raster.Height;
                }
                if (tiles.Count >= 128 || pixelsRead > 32_000_000) throw Restricted("所选区域的图片数据过大");
                tiles.Add(new(image, raster, part, turn));
            }
            if (tiles.Count == 0) throw Restricted("没有找到可单独修改的原图");
            return InspectTiles(tiles, window, focusWord ? line : context, number, program.Fingerprint, token, fragment, focusWord, verifyMargin, rotation, alignedWindow, rowLimits, columnLimits);
        }
        (ScanLineChange[] Changes, ScanInkSeparation.Result Result) InspectContext(TextLine row, IReadOnlyList<TextLine> near)
        {
            if (rotation % 90 != 0)
            {
                var axes = new TextAxes(rotation);
                var upright = row.Map(axes.Align);
                var adjacent = near.Where(l => l.Bounds != row.Bounds).Select(l => l.Map(axes.Align)).ToArray();
                Rect Border(bool extend)
                {
                    alignedWindow = Window(upright, adjacent, axes.Align(analysis.Space.Bounds), extend);
                    var outer = axes.Project(alignedWindow);
                    if (!analysis.Space.Bounds.Contains(outer))
                        throw Restricted("斜排文字太靠近页边，无法核对背景");
                    return outer;
                }
                region = Border(false);
                try { return ReadWindow(region); }
                catch (InvalidDataException error) when (ScanInkSeparation.NeedsContext(error))
                {
                    region = Border(true);
                    return ReadWindow(region);
                }
            }
            Rect ContextWindow(bool extended)
            {
                rowLimits.Clear();
                columnLimits.Clear();
                if (!embedded && fragment == null && rotation == 0 && row.Confidence >= .94)
                    return Window(row, near, analysis.Space.Bounds, extended, null, columnLimits);
                return focusWord && !embedded && rotation == 0 && row.Confidence >= .94
                    ? Window(row, near, analysis.Space.Bounds, extended, rowLimits)
                    : OrientedWindow(row, near, analysis.Space.Bounds, rotation, extended);
            }
            region = ContextWindow(false);
            try { return ReadWindow(region); }
            catch (InvalidDataException ex) when (ScanInkSeparation.NeedsContext(ex))
            {
                var extended = ContextWindow(true);
                // Only retry a boundary failure. A real crossing, overprint,
                // shared resource or protected annotation remains a rejection.
                bool verify = row.Confidence >= .94 && row.Text.Length is >= 2 and <= 32 &&
                    row.Text.Count(char.IsLetterOrDigit) >= 2;
                token.ThrowIfCancellationRequested();
                (ScanLineChange[] Changes, ScanInkSeparation.Result Result) candidate;
                if (extended == region && !verify) throw;
                try { candidate = ReadWindow(extended, verifyMargin: extended == region); }
                catch (InvalidDataException second) when (extended != region && verify && ScanInkSeparation.NeedsContext(second))
                {
                    try { candidate = ReadWindow(extended, verifyMargin: true); }
                    catch (InvalidDataException boundary) when (ScanInkSeparation.NeedsContext(boundary))
                    {
                        // A larger window can include a second label or both
                        // sides of the graphic. Verify the tighter window too.
                        candidate = ReadWindow(region, verifyMargin: true);
                        extended = region;
                    }
                }
                // Do not turn the extra paper into an expanded selection.
                var permitted = textBounds;
                permitted.Inflate(textBounds.Height * .23, textBounds.Height * .18);
                if (!permitted.Contains(candidate.Result.AlignedInk ?? candidate.Result.Ink) || near.Any(other => other.Bounds != row.Bounds &&
                    candidate.Result.Ink.Contains(Center(other.Bounds)))) throw;
                region = extended;
                return candidate;
            }
        }

        ScanLineChange[] changes;
        ScanInkSeparation.Result detected;
        try { (changes, detected) = InspectContext(context, neighbors); }
        catch (InvalidDataException) when (rotation == 0 && fragment is { HasWordGaps: true })
        {
            // The full row may include lettering across a diagram or different
            // panels. Retry inside the selected word only if both cut edges pass
            // a continuous-paper test. All image and PDF checks still apply.
            token.ThrowIfCancellationRequested();
            focusWord = true;
            var adjacent = neighbors.Where(n => n.Bounds != context.Bounds).Concat(fragment.Remaining()).ToArray();
            (changes, detected) = InspectContext(line, adjacent);
        }
        if (compactNumber && !symbol && line.Atoms.Any(a =>
            a.Quad.Direction.X <= 0 || Math.Abs(a.Quad.Direction.Y) > a.Quad.Width * tolerance) &&
            detected.UprightScore > .14) throw Restricted("数字的方向或字形无法确认");
        if (detected.Map.HasShadow)
        {
            // A soft shadow can reach the last JPEG colour sample. Seek a
            // little more surrounding paper, never a wider set of glyphs.
            try
            {
                var extra = region;
                var pad = Math.Min(2, line.Bounds.Height * .08);
                extra.Inflate(pad, pad);
                extra.Intersect(OrientedWindow(context, neighbors, analysis.Space.Bounds, rotation, true));
                if (extra.Contains(region) && extra != region)
                {
                    var wider = ReadWindow(extra);
                    if (wider.Result.Map.HasShadow && wider.Result.Underline == detected.Underline &&
                        (wider.Result.Ink.TopLeft - detected.Ink.TopLeft).Length < .02 &&
                        (wider.Result.Ink.BottomRight - detected.Ink.BottomRight).Length < .02)
                        (changes, detected) = wider;
                }
            }
            catch (InvalidDataException)
            {
                // The original window has already passed the shadow and ink
                // checks. Its margin may be the only safe one in a tight cell.
            }
        }
        var ink = detected.Foreground;
        var inkArea = detected.Ink;
        // The sample includes extra surrounding paper. Compare existing
        // objects against the measured ink, never against this padding.
        var selectedHidden = hidden?.Atoms.Where(a => !a.IsSpace).ToHashSet();
        if (analysis.Lines.Any(l => l.Bounds.IntersectsWith(inkArea) &&
                l.Atoms.Any(a => !a.IsSpace && selectedHidden?.Contains(a) != true &&
                    (a.Run >= 0 && analysis.Runs[a.Run].Ink is { IsEmpty: false } inkBounds ?
                    inkBounds.IntersectsWith(inkArea) : a.Quad.Bounds.IntersectsWith(inkArea)))) ||
            state.Boxes.Any(b => b.PageNumber == number && b.Bounds.IntersectsWith(inkArea) &&
                PdfTextLayout.Create(b, fonts).PaintedAreas.Any(area => area.IntersectsWith(inkArea))) ||
            state.ScanChanges.Any(c => c.Page == number && c.Includes(Center(line.Bounds))) ||
            state.Marks.Any(m => m.PageNumber == number && m.PictureId != null &&
                m.Quads(analysis.Space).Any(q => q.Bounds.IntersectsWith(inkArea))))
            throw Restricted("文字笔画与已有文字或批注重叠");
        var paperRect = analysis.Space.ToPdfBounds(inkArea);
        // Vector ink and our live rectangles are separate, never part of the raster.
        // Preserve its geometry and appearance. Owned text marks follow the
        // matched glyphs via PdfTextAnchors. Keep forms and links protected.
        var attached = new Lazy<bool>(() => Documents.PdfHandwritingPersistenceService.HasEditableAttachment(page.GetDocument()));
        if (page.GetAnnotations().Any(a => a.GetSubtype() != PdfName.Ink && !(PdfMarkupWriter.IsShape(a) && attached.Value) &&
            a.GetRectangle()?.ToRectangle().Overlaps(paperRect) == true &&
            !(PdfMarkupWriter.Owned(a, PdfMarkupWriter.MarkPrefix) && attached.Value &&
              (a.GetSubtype() == PdfName.Highlight || a.GetSubtype() == PdfName.Underline || a.GetSubtype() == PdfName.StrikeOut))))
            throw Restricted("此处已有批注或表单");

        if (state.ScanChanges.Any(c => c.Page == number && changes.Any(a => ConflictsWithPriorRepair(c, a))))
            throw Restricted("与已经修改的文字笔画重叠");
        // Match the ink, not the detector's padded rectangle. At a fixed
        // reference size measure both the em advance and the painted glyphs,
        // then fit the two axes independently within typographic limits.
        const double reference = 32;
        var style = PdfTextStyle.Default with
        {
            Family = detected.Face.Family,
            Bold = detected.Face.Bold,
            Italic = detected.Face.Italic,
            Foreground = ink,
            Size = reference,
            Underline = detected.Underline
        };
        var sample = new PdfTextBox(Guid.NewGuid().ToString("N"), number, line.Text, 0, 0, 1, 100, style)
        {
            TrackingEm = detected.Tracking,
            Formatting = detected.Colors.Select(s => new TextStyleSpan(s.Start, s.Length,
                style with { Family = s.Face.Family, Bold = s.Face.Bold, Italic = s.Face.Italic, Foreground = s.Color })).ToArray()
        };
        int offset = 0;
        double advance = 0;
        foreach (var rune in sample.Text.EnumerateRunes())
        {
            var runStyle = sample.StyleAt(offset);
            advance += fonts.Resolve(runStyle, rune.ToString()).Font.GetWidth(rune.Value, (float)reference)
                + reference * sample.Tracking;
            offset += rune.Utf16SequenceLength;
        }
        sample = sample with { Width = advance + 1 };
        var sampleInk = PdfTextLayout.Create(sample, fonts).PaintedAreas.Aggregate(Rect.Empty, Rect.Union);
        if (sampleInk.IsEmpty || sampleInk.Width < .01 || sampleInk.Height < .01) throw Restricted("无法定位原图上的文字");
        var flatInk = detected.AlignedInk ?? inkArea;
        var sizeForWidth = reference * flatInk.Width / sampleInk.Width;
        var sizeForHeight = reference * flatInk.Height / sampleInk.Height;
        var size = Math.Round(Math.Min(textBounds.Height * 1.35, Math.Min(sizeForHeight, sizeForWidth / .70)), 2);
        if (size < 3 || size > 200) throw Restricted("文字大小超出可编辑范围");
        var factor = Math.Clamp(Math.Round(sizeForWidth / size, 5), .70, 1.45);
        if (Math.Abs(factor - 1) < .002) factor = 1;
        var width = Math.Min(rotation == 0 ? analysis.Space.Size.Width : new TextAxes(rotation).Align(analysis.Space.Bounds).Width,
            advance * size / reference * factor + .65);
        var box = sample with
        {
            X = rotation == 0 ? line.Bounds.Left : 0,
            Y = rotation == 0 ? line.Bounds.Top : 0,
            Width = width,
            Height = Math.Max(textBounds.Height, size * 1.16),
            Style = style with { Size = size },
            HorizontalScale = factor,
            Formatting = sample.Formatting.Select(s => s with { Style = s.Style with { Size = size } }).ToArray()
        };
        // Register the replacement's actual ink rather than its font's em box.
        var paint = PdfTextLayout.Create(box, fonts).PaintedAreas.Aggregate(Rect.Empty, Rect.Union);
        if (paint.IsEmpty) throw Restricted("无法定位原图上的文字");
        box = rotation != 0 ? PlaceRotated(box, flatInk, paint, rotation, analysis.Space.Bounds) : box with
        {
            X = Math.Clamp(box.X + inkArea.Left - paint.Left, 0, Math.Max(0, analysis.Space.Size.Width - box.Width)),
            Y = Math.Clamp(box.Y + inkArea.Top - paint.Top, 0, Math.Max(0, analysis.Space.Size.Height - box.Height))
        };
        if (detected.GuardedInk.Count > 0)
            CheckGuardedInk(changes, PdfTextLayout.Create(box, fonts).PaintedAreas);
        if (embedded) box = box with { Replaces = operators, SourceFingerprint = program.Fingerprint };
        return new(changes, box);
    }

    internal static void CheckGuardedInk(IEnumerable<ScanLineChange> changes, IReadOnlyList<Rect> painted)
    {
        foreach (var guards in changes.Select(c => c.GuardedInk).Where(g => g.Count > 0).Distinct())
        foreach (var edge in guards)
            if (painted.Any(r => r.IntersectsWith(edge)))
                throw new InvalidDataException("文字会遮住相邻图线。请调小字号或移动文本框。");
    }

    private static (ScanLineChange[] Changes, ScanInkSeparation.Result Result) InspectTiles(
        List<Tile> tiles, Rect region, TextLine line, int number, string fingerprint, CancellationToken token,
        ScanTextFragment? fragment, bool focusWord, bool verifyMargin, double rotation, Rect alignedWindow, IReadOnlyList<ScanRowLimit> rowLimits, IReadOnlyList<ColumnCut> columnLimits)
    {
        var first = tiles[0];
        var origin = first.Image.Quad.Bounds;
        var sx = first.Width / origin.Width;
        var sy = first.Height / origin.Height;
        int X(double px) => checked((int)Math.Round((px - origin.X) * sx));
        int Y(double py) => checked((int)Math.Round((py - origin.Y) * sy));
        var left = checked((int)Math.Floor((region.Left - origin.X) * sx));
        var top = checked((int)Math.Floor((region.Top - origin.Y) * sy));
        var w = checked((int)Math.Ceiling((region.Right - origin.X) * sx) - left);
        var h = checked((int)Math.Ceiling((region.Bottom - origin.Y) * sy) - top);
        if (w < 8 || h < 10 || (long)w * h > 3_000_000) throw Restricted("原图分辨率或区域尺寸不合适");
        // A one-pixel bleed is normal when neighbouring JPEG strips are
        // printed separately. Validate the complete image bounds, never just
        // their small intersection with the selected line. Repair both copies
        // of a seam so it cannot reappear at another zoom factor.
        for (var i = 0; i < tiles.Count; i++)
            for (var j = 0; j < i; j++)
            {
                var a = tiles[i].Image.Quad.Bounds;
                var b = tiles[j].Image.Quad.Bounds;
                var seam = Rect.Intersect(a, b);
                if (seam.IsEmpty || seam.Width * sx < .1 || seam.Height * sy < .1) continue;
                if (seam.Height * sy <= 1.15 && Math.Min(a.Height, b.Height) * sy >= 8 &&
                    Math.Abs(a.Top - b.Top) > seam.Height ||
                    seam.Width * sx <= 1.15 && Math.Min(a.Width, b.Width) * sx >= 8 &&
                    Math.Abs(a.Left - b.Left) > seam.Width) continue;
                throw Restricted("所选位置有重叠图片");
            }
        var pixels = new Color[w * h];
        var patches = new List<ScanLineChange>();
        foreach (var tile in tiles)
        {
            token.ThrowIfCancellationRequested();
            var bounds = tile.Image.Quad.Bounds;
            var raster = tile;
            var dx = X(bounds.X);
            var dy = Y(bounds.Y);
            if (Math.Abs(bounds.Width * sx - raster.Width) > .55 || Math.Abs(bounds.Height * sy - raster.Height) > .55 ||
                Math.Abs(dx - (bounds.X - origin.X) * sx) > .35 || Math.Abs(dy - (bounds.Y - origin.Y) * sy) > .35)
                throw Restricted("相邻图片的像素比例不一致");
            var l = Math.Max(0, left - dx);
            var t = Math.Max(0, top - dy);
            var r = Math.Min(raster.Width, left + w - dx);
            var b = Math.Min(raster.Height, top + h - dy);
            if (r <= l || b <= t) continue;
            for (int y = t; y < b; y++)
                for (int x = l; x < r; x++)
                {
                    var index = (y + dy - top) * w + x + dx - left;
                    var rgb = raster.Color(x, y);
                    pixels[index] = Color.FromRgb((byte)rgb.R, (byte)rgb.G, (byte)rgb.B);
                }
            patches.Add(new ScanLineChange(number, fingerprint, tile.Image.Operator, tile.Image.Name, region,
                new Int32Rect(l, t, r - l, b - t), Colors.White)
            { Visible = tile.Area, OffsetX = l + dx - left, OffsetY = t + dy - top });
        }
        if (pixels.Any(p => p.A == 0)) throw Restricted("文字边缘超出图片或拼图存在空隙");
        var jpeg = tiles.All(t => t.Raster.HasJpegEdges);
        var grid = new Rect(origin.X + left / sx, origin.Y + top / sy, w / sx, h / sy);
        var detected = rotation == 0 ? ScanInkSeparation.Analyze(pixels, w, h, grid, line, jpeg, token, verifyMargin) :
            alignedWindow.IsEmpty ? QuarterTurn(pixels, w, h, grid, line, jpeg, token, verifyMargin, rotation, ref fragment) :
            Straighten(pixels, w, h, grid, line, jpeg, token, rotation, alignedWindow, ref fragment);
        if (rotation == 0 && fragment is not null)
            (detected, fragment) = focusWord ? fragment.VerifyWord(detected, pixels, jpeg, token)
                : fragment.Isolate(detected, token, jpeg ? patches : null);
        else if (fragment != null && !alignedWindow.IsEmpty && detected.AlignedInk is { } word)
            alignedWindow = Rect.Union(word, fragment.Selected.Map(new TextAxes(rotation).Align).Bounds);
        if (rowLimits.Count > 0)
        {
            if (!focusWord || fragment == null) throw Restricted("无法确认相邻文字的分界");
            (detected, fragment) = fragment.VerifyRows(detected, pixels, rowLimits, jpeg, token);
        }
        if (columnLimits.Count > 0)
            detected = CheckColumns(detected, pixels, columnLimits, jpeg);
        var map = jpeg ? detected.Map : ScanInkSeparation.RefineRotatedFill(detected.Map,pixels,token);
        var paper = map.At(w / 2, h / 2);
        // A sampling margin often extends to the next strip. Do not rewrite
        // that placement if the mask found no pixels to change there.
        bool NeedsPatch(ScanLineChange patch)
        {
            var raster = tiles.First(t => t.Image.Operator == patch.Operator);
            for (int j = 0; j < patch.Pixels.Height; j++)
                for (int i = 0; i < patch.Pixels.Width; i++)
                {
                    int x = patch.OffsetX + i, y = patch.OffsetY + j;
                    if (map.Mask[y * w + x] == 0) continue;
                    var c = map.At(x, y);
                    var rgb = raster.Color(patch.Pixels.X + i, patch.Pixels.Y + j);
                    if (c.R != rgb.R || c.G != rgb.G || c.B != rgb.B) return true;
                }
            return false;
        }
        var changed = patches.Where(NeedsPatch).Select(p => p with
        {
            Paper = paper, Restore = map, Fragment = fragment, GuardedInk = detected.GuardedInk,
            ReadingStrip = alignedWindow.IsEmpty ? null : TextQuad.FromRect(alignedWindow).Map(new TextAxes(rotation).Project),
            Region = fragment is null ? p.Region : Rect.Union(fragment.Selected.Bounds, detected.Ink)
        }).Select(p => tiles.First(t => t.Image.Operator == p.Operator).ToSource(p, token)).ToArray();
        if (changed.Length == 0) throw Restricted("没有找到可分离的文字笔画");
        return (changed, detected);
    }

    private static Point Center(Rect r) => new(r.X + r.Width * .5, r.Y + r.Height * .5);

    private static Rect Window(TextLine line, IReadOnlyList<TextLine> neighbors, Rect page, bool extended = false,
        List<ScanRowLimit>? rowLimits = null, List<ColumnCut>? columnLimits = null)
    {
        var a = line.Bounds;
        var r = a;
        r.Inflate(Math.Max(1, a.Height * (extended ? .32 : .13)), Math.Max(1, a.Height * (extended ? .30 : .14)));
        r.Intersect(page);
        var c = Center(a);
        foreach (var neighbor in neighbors)
        {
            var b = neighbor.Bounds;
            if (b == a || !b.IntersectsWith(r)) continue;
            if (columnLimits != null && b.Contains(a) && HasDuplicateEdge(line, neighbor, neighbors, out var boundary))
            {
                columnLimits.Add(boundary);
                continue;
            }
            // OCR boxes include margins. Split these margins between nearby
            // baselines/columns, without excluding the entire adjacent line.
            var d = Center(b);
            var pad = extended ? Math.Min(a.Height, b.Height) * .10 : 0;
            var xOverlap = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
            var yOverlap = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
            var adjacentRows = xOverlap > 0 && Math.Abs(c.Y - d.Y) > Math.Min(a.Height, b.Height) * .52;
            if (adjacentRows && yOverlap < Math.Min(a.Height, b.Height) * .42)
            {
                if (d.Y > c.Y) r.Height = Math.Min(r.Bottom, (a.Bottom + b.Top) * .5 + pad) - r.Top;
                else
                {
                    var y = Math.Max(r.Top, (b.Bottom + a.Top) * .5 - pad);
                    r = new Rect(r.Left, y, r.Width, r.Bottom - y);
                }
            }
            else if (columnLimits != null && xOverlap <= 0 &&
                xOverlap >= -Math.Min(a.Height,b.Height)*.11 && line.Text == neighbor.Text &&
                CanTestColumn(line,neighbor,0))
            {
                // A rendered-page gutter may already have narrowed repeated
                // labels for hit testing. Recheck that seam on the raw image.
                var right = d.X > c.X;
                var cut = right ? (a.Right+b.Left)*.5 : (b.Right+a.Left)*.5;
                columnLimits.Add(new(right,b));
                if (right) r.Width = Math.Min(r.Right,cut)-r.Left;
                else r = new(Math.Max(r.Left,cut),r.Top,r.Right-Math.Max(r.Left,cut),r.Height);
            }
            else if (xOverlap < Math.Min(a.Width, b.Width) * .26)
            {
                if (d.X > c.X) r.Width = Math.Min(r.Right, (a.Right + b.Left) * .5 + pad) - r.Left;
                else
                {
                    var x = Math.Max(r.Left, (b.Right + a.Left) * .5 - pad);
                    r = new Rect(x, r.Top, r.Right - x, r.Height);
                }
            }
            else if (columnLimits != null && xOverlap > a.Width*.78 && yOverlap > 0 && yOverlap < a.Height*.74 &&
                d.Y > c.Y + a.Height*.6 && b.Width > a.Width*1.4 && b.Height>a.Height*1.35 &&
                line.Text.Length is >= 3 and <= 10 && line.Text.All(char.IsAsciiLetter) && neighbor.Confidence>=.90)
            {
                // A lower caption may include the padding of an entire word
                // above it. Verify continuous unprinted paper below the glyphs.
                var cut = a.Bottom - a.Height*.03;
                columnLimits.Add(new(false, b, true));
                r.Height = Math.Min(r.Bottom,cut)-r.Top;
            }
            else if (columnLimits != null && xOverlap > 0 && yOverlap > 0 && CanTestColumn(line,neighbor,xOverlap))
            {
                bool right = d.X > c.X;
                var cut = right ? (a.Right+b.Left)*.5 : (b.Right+a.Left)*.5;
                if (right ? cut <= c.X : cut >= c.X) throw Restricted("无法确认两列标签的边界");
                columnLimits.Add(new(right, b));
                if (right) r.Width = Math.Min(r.Right, cut)-r.Left;
                else r = new(Math.Max(r.Left,cut), r.Top, r.Right-Math.Max(r.Left,cut), r.Height);
            }
            else if (xOverlap > 0 && yOverlap > 0)
            {
                // Overlapping detector padding is common around a dense figure.
                // Only propose a sampling boundary for an isolated word. Every
                // proposed cut must pass the original-pixel test in VerifyRows.
                if (rowLimits == null || !adjacentRows || neighbor.Confidence < .90 ||
                    xOverlap < Math.Min(a.Width,b.Width)*.62 || yOverlap >= Math.Min(a.Height,b.Height)*.5 ||
                    Math.Abs(c.Y-d.Y) < Math.Max(a.Height,b.Height)*.54)
                    throw Restricted("两处识别文字重叠，请缩小选择范围");
                var cut = (c.Y+d.Y)*.5;
                var above = d.Y < c.Y;
                rowLimits.Add(new(above, cut, b));
                // Keep the margins in the sample. Cropping a figure at the
                // midpoint can make one of its rules look like a new stem.
                // The restoration mask is constrained only after analysis.
            }
        }
        if (!r.Contains(c) || r.Width < a.Width * .63 || r.Height < a.Height * .55)
            throw Restricted("文字间距过小");
        return r;
    }

    private static bool ConflictsWithPriorRepair(ScanLineChange a, ScanLineChange b)
    {
        if (a.Operator != b.Operator || a.Restore is not { } first || b.Restore is not { } second) return false;
        var l = Math.Max(a.Pixels.X, b.Pixels.X);
        var r = Math.Min(a.Pixels.X + a.Pixels.Width, b.Pixels.X + b.Pixels.Width);
        var t = Math.Max(a.Pixels.Y, b.Pixels.Y);
        var bottom = Math.Min(a.Pixels.Y + a.Pixels.Height, b.Pixels.Y + b.Pixels.Height);
        for (int y = t; y < bottom; y++)
            for (int x = l; x < r; x++)
            {
                var old = first.Mask[(a.OffsetY + y - a.Pixels.Y) * first.Width + a.OffsetX + x - a.Pixels.X];
                if (old == 0) continue;
                var current = (b.OffsetY + y - b.Pixels.Y) * second.Width + b.OffsetX + x - b.Pixels.X;
                if (second.Mask[current] == 0) continue;
                // The antialiasing margin can extend onto already restored paper.
                // Keep that paper exactly. Never trim a stroke, a rule or an old mask.
                if (second.Mask[current] != 2 || old == 4 || a.Fingerprint != b.Fingerprint || a.Name != b.Name)
                    return true;
                second.Mask[current] = 0;
            }
        return false;
    }

    // A PDF producer may wrap the compressed stream in text encoding, e.g.
    // [/ASCII85Decode /FlateDecode]. Only unwrap a single, known envelope.
    // Never identify the image codec just by the last filter in an arbitrary chain.
    private static PdfName? ImageFilter(PdfStream stream)
    {
        var filter = stream.Get(PdfName.Filter);
        if (filter is null or PdfName) return (PdfName?)filter;
        if (filter is PdfArray list && list.Size() is 1 or 2 &&
            (list.Size() == 1 || list.GetAsName(0)?.GetValue() is "ASCII85Decode" or "ASCIIHexDecode") &&
            list.GetAsName(list.Size() - 1) is { } codec &&
            (PdfName.FlateDecode.Equals(codec) || PdfName.DCTDecode.Equals(codec) && !stream.ContainsKey(PdfName.DecodeParms)))
            return codec;
        throw Restricted("此图片编码不支持局部还原");
    }

    private static byte[] JpegBytes(PdfStream stream)
    {
        var raw = stream.GetBytes(false);
        if (stream.GetAsArray(PdfName.Filter) is not { } list || list.Size() != 2) return raw;
        // Leave the JPEG bitstream intact for both Skia and block-level repair.
        var envelope = new PdfDictionary();
        envelope.Put(PdfName.Filter, list.GetAsName(0));
        return PdfReader.DecodeBytes(raw, envelope);
    }

    private static Raster Decode(PdfPage page, string name)
    {
        if (page.GetResources().GetResourceObject(PdfName.XObject, new PdfName(name)) is not PdfStream stream ||
            !PdfName.Image.Equals(stream.GetAsName(PdfName.Subtype)) || stream.GetAsNumber(PdfName.BitsPerComponent)?.IntValue() != 8 ||
            stream.ContainsKey(PdfName.Mask) || stream.ContainsKey(PdfName.Decode) || stream.ContainsKey(PdfName.ImageMask))
            throw Restricted("图片有特殊蒙版或编码");
        var w = stream.GetAsNumber(PdfName.Width)?.IntValue() ?? 0;
        var h = stream.GetAsNumber(PdfName.Height)?.IntValue() ?? 0;
        if (w < 1 || h < 1 || (long)w * h > 18_000_000) throw Restricted("图片尺寸超出安全编辑范围");
        if (stream.GetAsStream(PdfName.SMask) is { } mask)
        {
            var alpha = mask.GetBytes();
            // WPF's premultiplied antialiasing can produce 254 on an otherwise solid page.
            // Preserve the original mask exactly, including this one-level rounding difference.
            if (alpha.Length != w * h || alpha.Any(a => a < 254) || mask.ContainsKey(PdfName.Decode) || mask.ContainsKey(new PdfName("Matte")))
                throw Restricted("图片有透明区域");
        }
        var color = stream.GetAsName(PdfName.ColorSpace) ?? stream.GetAsArray(PdfName.ColorSpace)?.GetAsName(0);
        var channels = PdfName.DeviceGray.Equals(color) ? 1 :
            PdfName.DeviceRGB.Equals(color) || PdfName.CalRGB.Equals(color) ||
            PdfName.ICCBased.Equals(color) && HasStandardRgbProfile(stream.GetAsArray(PdfName.ColorSpace)) ? 3 : 0;
        if (channels == 0) throw Restricted("图片使用特殊色彩空间");
        var filter = ImageFilter(stream);
        var jpeg = PdfName.DCTDecode.Equals(filter);
        byte[] bytes;
        if (jpeg)
        {
            using var codec = SKCodec.Create(new SKMemoryStream(JpegBytes(stream)));
            if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Jpeg ||
                codec.Info.Width != w || codec.Info.Height != h) throw Restricted("无法核对原图尺寸");
            using var bitmap = SKBitmap.Decode(codec, new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque));
            if (bitmap == null) throw Restricted("无法解码图片");
            var rgba = bitmap.Bytes;
            bytes = new byte[w * h * channels];
            for (var i = 0; i < w * h; i++)
            {
                bytes[i * channels] = rgba[4 * i];
                if (channels == 3) { bytes[i * 3 + 1] = rgba[i * 4 + 1]; bytes[i * 3 + 2] = rgba[i * 4 + 2]; }
            }
        }
        else if (!stream.ContainsKey(PdfName.Filter) || PdfName.FlateDecode.Equals(filter))
            bytes = stream.GetBytes();
        else throw Restricted("此图片编码不支持局部还原");
        if (bytes.Length != w * h * channels) throw Restricted("无法校验图片像素");
        return new(stream, w, h, channels, bytes, jpeg);
    }

    private static byte[]? RepairJpeg(Raster raster, IReadOnlyList<ScanLineChange> changes, CancellationToken token)
    {
        if (!raster.IsJpeg ||
            raster.Stream.ContainsKey(PdfName.DecodeParms) ||
            raster.Width * (long)raster.Height > 10_000_000) return null;
        var selected = new byte[raster.Width * raster.Height];
        foreach (var change in changes)
        {
            var part = change.Pixels;
            var map = change.Restore!;
            for (int row = 0; row < part.Height; row++)
            {
                var input = (row + change.OffsetY) * map.Width + change.OffsetX;
                var output = (row + part.Y) * raster.Width + part.X;
                for (int col = 0; col < part.Width; col++) selected[output + col] |= map.Mask[input + col];
            }
        }
        var original = JpegBytes(raster.Stream);
        // Usually the colour samples at the outer edge of the mask can be
        // left entirely intact. For close type and rules one shared colour
        // sample may still carry the old letter. Try a weighted boundary
        // only when the two reconstructions can be checked against the source.
        var tight = changes.Any(c => c.Fragment?.SharesRowBoundary == true || c.GuardedInk.Count != 0);
        var bytes = JpegPaperRepair.TryClean(original, raster.Data, selected, raster.Width, raster.Height,
            raster.Channels, token, protectPrint: tight);
        if (bytes == null) return null;
        if (Matches(raster, bytes, selected, null, token)) return bytes;
        if (raster.Channels != 3) return null;
        var edge = JpegPaperRepair.TryClean(original, raster.Data, selected, raster.Width, raster.Height,
            raster.Channels, token, blendEdges: true, protectPrint: tight);
        if (edge == null || Matches(raster, edge, selected, changes, token)) return edge;
        // On small tiles only, try the complete boundary if sparse corrections
        // leave an isolated tint. Apply exactly the same validation.
        if (selected.Length > 1_000_000) return null;
        for (int i = 0; i < selected.Length; i++) if (selected[i] != 0) selected[i] |= 8;
        edge = JpegPaperRepair.TryClean(original, raster.Data, selected, raster.Width, raster.Height,
            raster.Channels, token, blendEdges: true, protectPrint: tight);
        return edge != null && Matches(raster, edge, selected, changes, token) ? edge : null;
    }

    // A new vertical endpoint in a coloured underline must be antialiased by
    // JPEG's chroma upsampler. Validate only the two pixels straddling the cut.
    // Never relax the check for a neighbouring glyph, table rule or image.
    private static bool UnderlineEdge(Raster raster, byte[] rgba, int i, int difference, byte[] selected,
        IReadOnlyList<ScanLineChange> changes)
    {
        if (difference > 60 || raster.Channels != 3) return false;
        int x = i % raster.Width, y = i / raster.Width;
        foreach (var patch in changes)
        {
            if (patch.Restore?.UnderlineSegment is not { } band || patch.Fragment is null) continue;
            int u = x - patch.Pixels.X + patch.OffsetX, v = y - patch.Pixels.Y + patch.OffsetY;
            // The 2x2 upsampling kernel also reaches the top/bottom fringe.
            var row = Math.Clamp(v, band.Y, band.Y + band.Height - 1);
            if (Math.Abs(v - row) > 2 || (uint)(y + row - v) >= raster.Height) continue;
            var left = band.X;
            var right = band.X + band.Width;
            int step = u == left || u == right ? -1 : u + 1 == left || u + 1 == right ? 1 : 0;
            int edge = i + (row - v) * raster.Width;
            if (step == 0 || x + step < 0 || x + step >= raster.Width ||
                (selected[i] == 0) == (selected[i + step] == 0) ||
                (selected[edge] == 0) != (selected[i] == 0) ||
                (selected[edge + step] == 0) != (selected[i + step] == 0) ||
                ((selected[edge] | selected[edge + step]) & 1) == 0) continue;
            var stroke = raster.Color(selected[i] == 0 ? x : x + step, y + row - v);
            int saturation = Math.Max(stroke.R, Math.Max(stroke.G, stroke.B)) -
                Math.Min(stroke.R, Math.Min(stroke.G, stroke.B));
            if (difference > .30 * saturation + 4) return false;
            var before = raster.Color(x, y);
            int dr = rgba[4 * i] - before.R, dg = rgba[4 * i + 1] - before.G, db = rgba[4 * i + 2] - before.B;
            // Check luma separately. A clipped white pixel cannot become
            // brighter than 255 when the other colour channels are blended.
            var luma = Math.Abs(.299 * dr + .587 * dg + .114 * db);
            return luma <= 5 || selected[i] != 0 && Math.Min(before.R, Math.Min(before.G, before.B)) >= 248 && luma <= 15;
        }
        return false;
    }

    private static bool Matches(Raster raster, byte[] bytes, byte[] selected,
        IReadOnlyList<ScanLineChange>? blended, CancellationToken token)
    {
        // Reject any result that changes protected ink or leaves a visible
        // trace in place of a selected stroke. Always keep the pixel fallback.
        using var codec = SKCodec.Create(new SKMemoryStream(bytes));
        if (codec == null || codec.Info.Width != raster.Width || codec.Info.Height != raster.Height) return false;
        using var bitmap = SKBitmap.Decode(codec, new SKImageInfo(raster.Width, raster.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        if (bitmap == null) return false;
        var rgba = bitmap.Bytes;
        bool valid = true;
        for (int i = 0; i < selected.Length; i++)
        {
            if ((i & 65535) == 0) token.ThrowIfCancellationRequested();
            int difference = 0;
            for (int c = 0; c < raster.Channels; c++)
                difference = Math.Max(difference, Math.Abs(raster.Data[i * raster.Channels + c] - rgba[4 * i + c]));
            if (selected[i] != 0)
            {
                // Mark only the colour samples still carrying the old
                // letter. A retry must not disturb any well-restored edge.
                bool stroke = (selected[i] & 1) != 0;
                if (blended == null && difference >= (stroke ? 12 : 22)) selected[i] |= 8;
                if (difference > (stroke ? 22 : 36) &&
                    (blended == null || !UnderlineEdge(raster, rgba, i, difference, selected, blended))) valid = false;
                continue;
            }
            if (difference <= 4) continue;
            if (blended == null) return false;
            if (UnderlineEdge(raster, rgba, i, difference, selected, blended)) continue;
            if (difference > 32) return false;
            // Limit these exceptions to the small inspected paper region.
            // Never apply them to unrelated parts of the original image.
            int x = i % raster.Width, y = i / raster.Width;
            if (!blended.Any(p => x >= p.Pixels.X && x < p.Pixels.X + p.Pixels.Width &&
                y >= p.Pixels.Y && y < p.Pixels.Y + p.Pixels.Height)) return false;
            var before = raster.Color(x, y);
            int r = rgba[4 * i], g = rgba[4 * i + 1], b = rgba[4 * i + 2];
            static int Saturation(int r, int g, int b) => Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
            var saturation = Saturation(before.R, before.G, before.B);
            int result = Saturation(r, g, b);
            var lightness = Math.Abs((r - before.R) * .299 + (g - before.G) * .587 + (b - before.B) * .114);
            var low = Math.Min(before.R, Math.Min(before.G, before.B));
            // Highlight clipping makes RGB luma appear to change even when
            // the JPEG luminance sample is identical. On clipped whites
            // only allow desaturation toward paper, with no new dark edge.
            if (low >= 204 && result < saturation && Math.Min(r, Math.Min(g, b)) >= low &&
                (difference <= 24 || Math.Max(before.R, Math.Max(before.G, before.B)) == 255 &&
                    Math.Max(r, Math.Max(g, b)) == 255)) continue;
            // One subsampled colour pair can straddle a neutral line edge.
            // Bound the rounding error there instead of changing the colour
            // conversion of the entire image with the lossless fallback.
            if (low >= 230 && saturation <= 6 && result <= 12 && difference <= 8 && lightness <= 2) continue;
            if (difference > 24 || saturation > 94 || result > saturation + 6 || lightness > 5) return false;
        }
        return valid;
    }

    internal static PdfName Rebuild(PdfPage page, IReadOnlyList<ScanLineChange> changes, CancellationToken token)
    {
        var raster = Decode(page, changes[0].Name);
        RestorePixels(raster, changes, token);
        PdfStream replacement;
        if (RepairJpeg(raster, changes, token) is { } jpeg)
        {
            replacement = new PdfStream(jpeg);
            replacement.SetCompressionLevel(CompressionConstants.NO_COMPRESSION);
            replacement.Put(PdfName.Filter, PdfName.DCTDecode);
        }
        else
        {
            replacement = new PdfStream(raster.Data);
            if (raster.HasJpegEdges) replacement.Put(SourceFilter, PdfName.DCTDecode);
        }
        foreach (var key in new[]{PdfName.Type,PdfName.Subtype,PdfName.Width,PdfName.Height,PdfName.ColorSpace,
            PdfName.BitsPerComponent,PdfName.Intent,PdfName.Interpolate,PdfName.SMask})
            if (raster.Stream.Get(key) is { } value) replacement.Put(key, value);
        replacement.MakeIndirect(page.GetDocument());
        return page.GetResources().AddImage(replacement);
    }

    private static void RestorePixels(Raster raster, IReadOnlyList<ScanLineChange> changes, CancellationToken token)
    {
        foreach (var patch in changes)
        {
            token.ThrowIfCancellationRequested();
            var bounds = patch.Pixels;
            for (var row = bounds.Y; row < bounds.Y + bounds.Height; row++)
            {
                var pos = (row * raster.Width + bounds.X) * raster.Channels;
                var map = patch.Restore ?? throw Restricted("无法还原文字笔画");
                var y = patch.OffsetY + row - bounds.Y;
                for (int x = patch.OffsetX; x < patch.OffsetX + bounds.Width; x++, pos += raster.Channels)
                {
                    if (map.Mask[y * map.Width + x] == 0) continue;
                    var paper = map.At(x, y);
                    raster.Data[pos] = paper.R;
                    if (raster.Channels == 3)
                    {
                        raster.Data[pos + 1] = paper.G;
                        raster.Data[pos + 2] = paper.B;
                    }
                }
            }
        }
    }

    private static InvalidDataException Restricted(string reason) =>
        new(reason + "。已保留原图。");
}
