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
internal static class PdfScanTextEditor
{
    internal sealed record Candidate(IReadOnlyList<ScanLineChange> Changes, PdfTextBox Box);
    // Mark the lossless fallback so the next edit still accounts for
    // subsampled edges on the remaining lines of the original JPEG.
    private static readonly PdfName SourceFilter = new("InkboardSourceFilter");
    private sealed record Raster(PdfStream Stream, int Width, int Height, int Channels, byte[] Data)
    {
        public bool HasJpegEdges => PdfName.DCTDecode.Equals(Stream.GetAsName(PdfName.Filter)) ||
            PdfName.DCTDecode.Equals(Stream.GetAsName(SourceFilter));

        public (int R, int G, int B) Color(int x, int y)
        {
            var i = (y * Width + x) * Channels;
            return Channels == 1 ? (Data[i], Data[i], Data[i]) : (Data[i], Data[i + 1], Data[i + 2]);
        }
    }

    // The hidden glyphs must be removable in their entirety. Text used as a
    // clipping path (mode 7), shared operators and fragments from a form are
    // never equivalent to a simple invisible search layer (mode 3).
    internal static bool CanReplaceLayer(PdfPageAnalysis page, TextLine line, PdfContentProgram program, out int[] shows)
    {
        shows = [];
        if (line.Atoms.Any(a => a.Origin != TextOrigin.EmbeddedOcr || a.Run < 0) ||
            page.ProtectedAreas.Any(b => b.IntersectsWith(line.Bounds)) ||
            !page.Images.Any(i => i.Quad.Bounds.IntersectsWith(line.Bounds))) return false;
        var ops = line.Atoms.Select(a => page.Runs[a.Run].Operator).ToHashSet();
        if (ops.Count == 0 || !program.CanRemove(ops) ||
            page.Lines.Any(l => l != line && l.Atoms.Any(a => a.Run >= 0 && ops.Contains(page.Runs[a.Run].Operator)))) return false;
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
        IReadOnlyList<TextLine> neighbors, PdfStudioState state, CancellationToken token)
    {
        if (lines.Count is 0 or > MaxLines || lines.Any(l => l.Atoms.Count == 0) ||
            lines.Zip(lines.Skip(1)).Any(pair => !CanFollow(pair.First, pair.Second)))
            throw Restricted("选区包含不同段落或分栏，请按段或行选择");
        using var pdf = new PdfDocument(new PdfReader(new MemoryStream(source, false)));
        var page = pdf.GetPage(number);
        var analysis = PdfPageAnalysis.Read(page, token);
        var program = PdfContentProgram.Read(page, token, analysis);
        var decoded = new Dictionary<string, Raster>();
        var fonts = new PdfEditFonts();
        var rows = new List<Candidate>();
        foreach (var line in lines)
        {
            token.ThrowIfCancellationRequested();
            rows.Add(InspectRow(page, number, line, neighbors, state, analysis, program, decoded, fonts, token));
        }
        if (rows.Count == 1) return rows[0];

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

    private static Candidate InspectRow(PdfPage page, int number, TextLine line, IReadOnlyList<TextLine> neighbors,
        PdfStudioState state, PdfPageAnalysis analysis, PdfContentProgram program, Dictionary<string, Raster> decoded,
        PdfEditFonts fonts, CancellationToken token)
    {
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
        if (line.Atoms.Count is < 1 or > 360 || line.Atoms.Any(a => !embedded && a.Origin != TextOrigin.Recognized ||
                !symbol && !compactNumber && (a.Quad.Direction.X <= 0 || Math.Abs(a.Quad.Direction.Y) > a.Quad.Width * tolerance)))
            throw Restricted("请选取横排的一行印刷文字");
        TextLine? hidden = null;
        int[] operators = [];
        if (embedded)
        {
            hidden = analysis.Lines.FirstOrDefault(l => l.Text == line.Text && l.Bounds == line.Bounds);
            if (hidden == null || !CanReplaceLayer(analysis, hidden, program, out operators))
                throw Restricted("无法单独移除此处的隐藏文字层");
        }
        var region = Window(line, neighbors, analysis.Space.Bounds);
        (ScanLineChange[] Changes, ScanInkSeparation.Result Result) ReadWindow(Rect window)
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
                    state.ImagePlacements.Any(x => x.Page == number && x.Operator == image.Operator) ||
                    (image.Quad.TopLeft - b.TopLeft).Length > .05 || (image.Quad.BottomRight - b.BottomRight).Length > .05)
                    throw Restricted("图片有旋转、遮挡或复杂裁剪");
                token.ThrowIfCancellationRequested();
                if (!decoded.TryGetValue(image.Name, out var raster))
                {
                    raster = decoded[image.Name] = Decode(page, image.Name);
                    pixelsRead += (long)raster.Width * raster.Height;
                }
                if (tiles.Count >= 128 || pixelsRead > 32_000_000) throw Restricted("所选区域的图片数据过大");
                tiles.Add(new(image, raster, part));
            }
            if (tiles.Count == 0) throw Restricted("没有找到可单独修改的原图");
            return InspectTiles(tiles, window, line, number, program.Fingerprint, token);
        }
        ScanLineChange[] changes;
        ScanInkSeparation.Result detected;
        try { (changes, detected) = ReadWindow(region); }
        catch (InvalidDataException ex) when (ScanInkSeparation.NeedsContext(ex))
        {
            var extended = Window(line, neighbors, analysis.Space.Bounds, true);
            if (extended == region) throw;
            token.ThrowIfCancellationRequested();
            (changes, detected) = ReadWindow(extended);
            // Do not turn the extra paper into an expanded selection.
            // Check the actual stroke area against neighbouring labels.
            var permitted = line.Bounds;
            permitted.Inflate(line.Bounds.Height * .23, line.Bounds.Height * .18);
            if (!permitted.Contains(detected.Ink) || neighbors.Any(other => other.Bounds != line.Bounds &&
                detected.Ink.Contains(Center(other.Bounds)))) throw;
            region = extended;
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
                extra.Intersect(Window(line, neighbors, analysis.Space.Bounds, true));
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
        if (analysis.Lines.Any(l => l != hidden && l.Bounds.IntersectsWith(inkArea) &&
                l.Atoms.Any(a => !a.IsSpace && (a.Run >= 0 && analysis.Runs[a.Run].Ink is { IsEmpty: false } inkBounds ?
                    inkBounds.IntersectsWith(inkArea) : a.Quad.Bounds.IntersectsWith(inkArea)))) ||
            state.Boxes.Any(b => b.PageNumber == number && b.Bounds.IntersectsWith(inkArea) &&
                PdfTextLayout.Create(b, fonts).PaintedAreas.Any(area => area.IntersectsWith(inkArea))) ||
            state.ScanChanges.Any(c => c.Page == number && c.Region.Contains(Center(line.Bounds))) ||
            state.Marks.Any(m => m.PageNumber == number && m.PictureId != null &&
                m.Quads(analysis.Space).Any(q => q.Bounds.IntersectsWith(inkArea))))
            throw Restricted("文字笔画与已有文字或批注重叠");
        var paperRect = analysis.Space.ToPdfBounds(inkArea);
        // Vector ink is a separate annotation, never part of the raster.
        // Preserve its geometry and appearance. Owned text marks follow the
        // matched glyphs via PdfTextAnchors. Keep forms and links protected.
        if (page.GetAnnotations().Any(a => a.GetSubtype() != PdfName.Ink &&
            a.GetRectangle()?.ToRectangle().Overlaps(paperRect) == true &&
            !(PdfMarkupWriter.Owned(a, PdfMarkupWriter.MarkPrefix) &&
              (a.GetSubtype() == PdfName.Highlight || a.GetSubtype() == PdfName.Underline || a.GetSubtype() == PdfName.StrikeOut))))
            throw Restricted("此处已有批注或表单");

        if (state.ScanChanges.Any(c => c.Page == number && changes.Any(a => Overlap(c, a))))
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
            Formatting = detected.Colors.Select(s => new TextStyleSpan(s.Start, s.Length,
                style with { Family = s.Face.Family, Bold = s.Face.Bold, Italic = s.Face.Italic, Foreground = s.Color })).ToArray()
        };
        int offset = 0;
        double advance = 0;
        foreach (var rune in sample.Text.EnumerateRunes())
        {
            var runStyle = sample.StyleAt(offset);
            advance += fonts.Resolve(runStyle, rune.ToString()).Font.GetWidth(rune.Value, (float)reference);
            offset += rune.Utf16SequenceLength;
        }
        sample = sample with { Width = advance + 1 };
        var sampleInk = PdfTextLayout.Create(sample, fonts).PaintedAreas.Aggregate(Rect.Empty, Rect.Union);
        if (sampleInk.IsEmpty || sampleInk.Width < .01 || sampleInk.Height < .01) throw Restricted("无法定位原图上的文字");
        var sizeForWidth = reference * inkArea.Width / sampleInk.Width;
        var sizeForHeight = reference * inkArea.Height / sampleInk.Height;
        var size = Math.Round(Math.Min(line.Bounds.Height * 1.35, Math.Min(sizeForHeight, sizeForWidth / .70)), 2);
        if (size < 3 || size > 200) throw Restricted("文字大小超出可编辑范围");
        var factor = Math.Clamp(Math.Round(sizeForWidth / size, 5), .70, 1.45);
        if (Math.Abs(factor - 1) < .002) factor = 1;
        var width = Math.Min(analysis.Space.Size.Width, advance * size / reference * factor + .65);
        var box = sample with
        {
            X = line.Bounds.Left,
            Y = line.Bounds.Top,
            Width = width,
            Height = Math.Max(line.Bounds.Height, size * 1.16),
            Style = style with { Size = size },
            HorizontalScale = factor,
            Formatting = sample.Formatting.Select(s => s with { Style = s.Style with { Size = size } }).ToArray()
        };
        // Register the replacement's actual ink rather than its font's em box.
        var paint = PdfTextLayout.Create(box, fonts).PaintedAreas.Aggregate(Rect.Empty, Rect.Union);
        if (paint.IsEmpty) throw Restricted("无法定位原图上的文字");
        box = box with
        {
            X = Math.Clamp(box.X + inkArea.Left - paint.Left, 0, Math.Max(0, analysis.Space.Size.Width - box.Width)),
            Y = Math.Clamp(box.Y + inkArea.Top - paint.Top, 0, Math.Max(0, analysis.Space.Size.Height - box.Height))
        };
        if (embedded) box = box with { Replaces = operators, SourceFingerprint = program.Fingerprint };
        return new(changes, box);
    }

    private sealed record Tile(PageImageInfo Image, Raster Raster, Rect Area);
    private static (ScanLineChange[] Changes, ScanInkSeparation.Result Result) InspectTiles(
        List<Tile> tiles, Rect region, TextLine line, int number, string fingerprint, CancellationToken token)
    {
        var first = tiles[0];
        var origin = first.Image.Quad.Bounds;
        var sx = first.Raster.Width / origin.Width;
        var sy = first.Raster.Height / origin.Height;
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
            var raster = tile.Raster;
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
        var detected = ScanInkSeparation.Analyze(pixels, w, h, grid, line, jpeg, token);
        var map = detected.Map;
        var paper = map.At(w / 2, h / 2);
        // A sampling margin often extends to the next strip. Do not rewrite
        // that placement if the mask found no pixels to change there.
        bool NeedsPatch(ScanLineChange patch)
        {
            var raster = tiles.First(t => t.Image.Operator == patch.Operator).Raster;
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
        var changed = patches.Where(NeedsPatch).Select(p => p with { Paper = paper, Restore = map }).ToArray();
        if (changed.Length == 0) throw Restricted("没有找到可分离的文字笔画");
        return (changed, detected);
    }

    private static Point Center(Rect r) => new(r.X + r.Width * .5, r.Y + r.Height * .5);

    private static Rect Window(TextLine line, IReadOnlyList<TextLine> neighbors, Rect page, bool extended = false)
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
            else if (xOverlap < Math.Min(a.Width, b.Width) * .26)
            {
                if (d.X > c.X) r.Width = Math.Min(r.Right, (a.Right + b.Left) * .5 + pad) - r.Left;
                else
                {
                    var x = Math.Max(r.Left, (b.Right + a.Left) * .5 - pad);
                    r = new Rect(x, r.Top, r.Right - x, r.Height);
                }
            }
            else if (xOverlap > 0 && yOverlap > 0)
                throw Restricted("两处识别文字重叠，请缩小选择范围");
        }
        if (!r.Contains(c) || r.Width < a.Width * .63 || r.Height < a.Height * .55)
            throw Restricted("文字间距过小");
        return r;
    }

    private static bool Overlap(ScanLineChange a, ScanLineChange b)
    {
        if (a.Operator != b.Operator || a.Restore is not { } first || b.Restore is not { } second) return false;
        var l = Math.Max(a.Pixels.X, b.Pixels.X);
        var r = Math.Min(a.Pixels.X + a.Pixels.Width, b.Pixels.X + b.Pixels.Width);
        var t = Math.Max(a.Pixels.Y, b.Pixels.Y);
        var bottom = Math.Min(a.Pixels.Y + a.Pixels.Height, b.Pixels.Y + b.Pixels.Height);
        for (int y = t; y < bottom; y++)
            for (int x = l; x < r; x++)
                if (first.Mask[(a.OffsetY + y - a.Pixels.Y) * first.Width + a.OffsetX + x - a.Pixels.X] != 0 &&
                    second.Mask[(b.OffsetY + y - b.Pixels.Y) * second.Width + b.OffsetX + x - b.Pixels.X] != 0) return true;
        return false;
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
            PdfName.DeviceRGB.Equals(color) || PdfName.CalRGB.Equals(color) ? 3 : 0;
        if (channels == 0) throw Restricted("图片使用特殊色彩空间");
        var filter = stream.GetAsName(PdfName.Filter);
        byte[] bytes;
        if (PdfName.DCTDecode.Equals(filter))
        {
            using var codec = SKCodec.Create(new SKMemoryStream(stream.GetBytes(false)));
            if (codec == null || codec.Info.Width != w || codec.Info.Height != h) throw Restricted("无法核对原图尺寸");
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
        return new(stream, w, h, channels, bytes);
    }

    private static byte[]? RepairJpeg(Raster raster, IReadOnlyList<ScanLineChange> changes, CancellationToken token)
    {
        if (!PdfName.DCTDecode.Equals(raster.Stream.GetAsName(PdfName.Filter)) ||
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
        var original = raster.Stream.GetBytes(false);
        // Usually the colour samples at the outer edge of the mask can be
        // left entirely intact. For close type and rules one shared colour
        // sample may still carry the old letter. Try a weighted boundary
        // only when the two reconstructions can be checked against the source.
        var bytes = JpegPaperRepair.TryClean(original, raster.Data, selected, raster.Width, raster.Height,
            raster.Channels, token);
        if (bytes == null) return null;
        if (Matches(raster, bytes, selected, null, token)) return bytes;
        if (raster.Channels != 3) return null;
        var edge = JpegPaperRepair.TryClean(original, raster.Data, selected, raster.Width, raster.Height,
            raster.Channels, token, blendEdges: true);
        if (edge == null || Matches(raster, edge, selected, changes, token)) return edge;
        // On small tiles only, try the complete boundary if sparse corrections
        // leave an isolated tint. Apply exactly the same validation.
        if (selected.Length > 1_000_000) return null;
        for (int i = 0; i < selected.Length; i++) if (selected[i] != 0) selected[i] |= 8;
        edge = JpegPaperRepair.TryClean(original, raster.Data, selected, raster.Width, raster.Height,
            raster.Channels, token, blendEdges: true);
        return edge != null && Matches(raster, edge, selected, changes, token) ? edge : null;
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
                if (difference > (stroke ? 22 : 36)) valid = false;
                continue;
            }
            if (difference <= 4) continue;
            if (blended == null || difference > 32) return false;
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
