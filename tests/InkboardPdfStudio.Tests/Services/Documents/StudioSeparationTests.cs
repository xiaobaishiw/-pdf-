using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;
using iText.IO.Font.Constants;
using iText.IO.Image;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;
using iText.Kernel.Pdf.Xobject;
using SkiaSharp;
using PageSize = iText.Kernel.Geom.PageSize;
using Rectangle = iText.Kernel.Geom.Rectangle;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static class StudioSeparationTests
{
    public static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("inkboard-separation-");
        try
        {
            NativeStrings(folder.FullName);
            SharedForms();
            SmoothPaper();
            SeparateSmallLabels();
            DetachedDiagramLabel();
            SubpixelEdges();
            DenseRuledPaper();
            ColouredShadow();
            JpegBlocks();
            TiledScan(folder.FullName);
            TiledScan(folder.FullName, PdfName.DCTDecode);
            TiledScan(folder.FullName, PdfName.FlateDecode);
        }
        finally { folder.Delete(true); }
    }

    private static PdfDocument Open(byte[] bytes) => new(new PdfReader(new MemoryStream(bytes, false)));

    private static void NativeStrings(string directory)
    {
        var file = Path.Combine(directory, "table.pdf");
        using (var doc = new PdfDocument(new PdfWriter(file)))
        {
            var page = doc.AddNewPage(new PageSize(540, 408));
            var face = page.GetResources().AddFont(doc, PdfFontFactory.CreateFont(StandardFonts.HELVETICA));
            // Include both rectangular clip encodings, a truly cut word and
            // an oblique clipping edge. The second show depends on the first.
            var code = FormattableString.Invariant($"""
                q /Artifact <</Type /Pagination /Subtype /Header>> BDC
                1 0 0 1 8 5 cm
                14 265 m 512 265 l 512 384 l 14 384 l h W* n
                BT {face} 14 Tf 90 Tz 1.2 Tc 2 Tw 30 TL 32 355 Td
                [(Grid A) -7500 (Grid B) -7200] TJ (Tail) Tj
                (Alpha) ' [-9800] TJ (Beta) Tj
                2.1 0.8 (Gamma) " [-10200] TJ (Delta) Tj
                ET EMC Q
                q 30 200 460 32 re W n BT {face} 14 Tf 43 210 Td 0.22 w 2 Tr (Whole) Tj ET Q
                q 30 140 30 32 re W n BT {face} 14 Tf 43 150 Td (Cutoff) Tj ET Q
                q 30 60 m 400 60 l 350 117 l 30 117 l h W n BT {face} 14 Tf 43 78 Td (Trapezoid) Tj ET Q
                q BT {face} 14 Tf 0 1 -1 0 420 45 Tm (Rotated) Tj ET Q
                q 456 42 25 21 re W n BT {face} 14 Tf 0 1 -1 0 470 45 Tm (ClippedSide) Tj ET Q
                """);
            page.NewContentStreamAfter().SetData(Encoding.ASCII.GetBytes(code));
        }
        StudioInlineTests.CopySample(file, "table-before");
        var source = File.ReadAllBytes(file);
        var blocks = PdfEditBlocks.Read(source, 1, PdfStudioState.Empty, [], default);
        PdfEditBlock Find(string name) => blocks.Single(b => b.TextBox?.Text == name);
        foreach (var value in new[] { "Grid A", "Grid B", "Tail", "Alpha", "Beta", "Gamma", "Delta", "Whole" })
            TestAssert.True(Find(value).Editable, $"{value} {Find(value).ReadOnlyReason}");
        TestAssert.True(Find("Whole").TextBox!.Style.Bold);
        TestAssert.True(Find("Cutoff").ReadOnlyReason?.Contains("截断") == true);
        TestAssert.True(Find("Trapezoid").ReadOnlyReason?.Contains("裁剪") == true);
        TestAssert.True(Find("Rotated").Editable && Math.Abs(Find("Rotated").TextBox!.Rotation + 90) < .01);
        TestAssert.True(!Find("ClippedSide").Editable && Find("ClippedSide").ReadOnlyReason?.Contains("裁剪") == true);

        static Dictionary<string, Rect> Positions(byte[] bytes)
        {
            using var d = Open(bytes);
            return PdfPageAnalysis.Read(d.GetPage(1), default).Lines.ToDictionary(l => l.Text, l => l.Bounds);
        }
        var original = Positions(source);
        foreach (var name in new[] { "Grid A", "Grid B", "Alpha", "Gamma", "Rotated" })
        {
            var target = Find(name).TextBox!;
            var replacement = target.Reframe(new Rect(0,0,56,Math.Max(target.Height,22))) with { Modified = true, Text = "Edit" };
            var revised = PdfContentEditor.Apply(source, PdfStudioState.Empty with { Boxes = [replacement] });
            var after = Positions(revised);
            TestAssert.True(after.ContainsKey("Edit") && !after.ContainsKey(name));
            if (name == "Rotated") TestAssert.True(after["Edit"].Height > after["Edit"].Width);
            foreach (var (key, position) in original.Where(p => p.Key != name))
                TestAssert.True((position.TopLeft - after[key].TopLeft).Length < .02,
                    $"Replacing {name} moved {key} from {position} to {after[key]}");
        }

        // Exercise the same history, write-back and reload actions as the UI.
        var vm = new EditorViewModel();
        vm.OpenDocument(file);
        vm.EnterPdfEditing();
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        TestAssert.True(vm.SelectEditBlock(vm.EditBlocks.Single(b => b.TextBox?.Text == "Grid A")));
        vm.UpdateDraft("Cell 1", vm.BoxDraft!.Style);
        var dest = vm.DraftBounds;
        dest.X += 6;
        vm.SetDraftPosition(dest);
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
        vm.ContentPreview.GetAwaiter().GetResult();
        vm.FinishEditing();
        vm.SaveDocument();
        TestAssert.True(Positions(File.ReadAllBytes(file)).ContainsKey("Cell 1"));
        StudioInlineTests.CopySample(file, "table-after");
        TestAssert.True(vm.Undo());
        vm.ContentPreview.GetAwaiter().GetResult();
        vm.SaveDocument();
        TestAssert.True(Positions(File.ReadAllBytes(file)).ContainsKey("Grid A"));
        TestAssert.True(vm.Redo());
        vm.ContentPreview.GetAwaiter().GetResult();
        vm.SaveDocument();
        var reopened = new EditorViewModel();
        reopened.OpenDocument(file);
        TestAssert.True(reopened.ReadTextPageAsync(1).GetAwaiter().GetResult()!.Lines.Any(l => l.Text == "Cell 1"));
        Console.WriteLine("SEPARATION native clips, TJ advances, quote operators, save and undo OK");
    }

    private static void SharedForms()
    {
        using var output = new MemoryStream();
        using (var pdf = new PdfDocument(new PdfWriter(output)))
        {
            var first = pdf.AddNewPage(new PageSize(500, 400));
            var second = pdf.AddNewPage(new PageSize(500, 400));
            var font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
            var stamp = new PdfFormXObject(new Rectangle(190, 60));
            var canvas = new iText.Kernel.Pdf.Canvas.PdfCanvas(stamp, pdf);
            canvas.Rectangle(1, 1, 188, 58).Stroke().BeginText().SetFontAndSize(font, 16)
                .MoveText(8, 24).ShowText("Shared label").EndText();
            stamp.GetPdfObject().Put(PdfName.Matrix, new PdfArray(new float[] { 1, 0, 0, 1, 3, 1 }));
            var group = new PdfFormXObject(new Rectangle(190, 60));
            var attributes = new PdfDictionary();
            attributes.Put(PdfName.S, PdfName.Transparency);
            group.GetPdfObject().Put(PdfName.Group, attributes);
            new iText.Kernel.Pdf.Canvas.PdfCanvas(group, pdf).BeginText().SetFontAndSize(font, 16)
                .MoveText(8, 24).ShowText("Protected group").EndText();
            var content = new iText.Kernel.Pdf.Canvas.PdfCanvas(first);
            content.AddXObjectAt(stamp, 20, 300);
            content.AddXObjectWithTransformationMatrix(stamp, .85f, 0, 0, .85f, 260, 225);
            content.AddXObjectAt(group, 20, 160);
            content.BeginText().SetFontAndSize(font, 16).MoveText(30, 70).ShowText("After form").EndText();
            new iText.Kernel.Pdf.Canvas.PdfCanvas(second).AddXObjectAt(stamp, 20, 300);
        }
        var source = output.ToArray();
        var rows = PdfEditBlocks.Read(source, 1, PdfStudioState.Empty, [], default);
        TestAssert.True(rows.Single(b => b.TextBox?.Text == "After form").Editable);
        TestAssert.True(!rows.Single(b => b.TextBox?.Text == "Protected group").Editable);
        var stamps = rows.Where(b => b.TextBox?.Text == "Shared label").OrderBy(b => b.Bounds.X).ToArray();
        TestAssert.Equal(2, stamps.Length);
        TestAssert.True(stamps.All(s => s.Editable), string.Join(" ", stamps.Select(s => s.ReadOnlyReason)));
        TestAssert.True(Math.Abs(stamps[1].TextBox!.Style.Size - 13.6) < .05);
        foreach (var selected in stamps)
        {
            var box = selected.TextBox! with { Text = "Edited", Modified = true };
            var backdrop = PdfContentEditor.Backdrop(source, PdfStudioState.Empty, selected, default);
            using (var preview = Open(backdrop))
                TestAssert.Equal(1, PdfPageAnalysis.Read(preview.GetPage(1), default).Lines.Count(l => l.Text == "Shared label"));
            var replacement = PdfContentEditor.Apply(source, PdfStudioState.Empty with { Boxes = [box] });
            using var check = Open(replacement);
            var page = PdfPageAnalysis.Read(check.GetPage(1), default);
            var preserved = page.Lines.Single(l => l.Text == "Shared label");
            var sibling = stamps.Single(s => s.Id != selected.Id);
            TestAssert.True((sibling.Bounds.TopLeft - preserved.Bounds.TopLeft).Length < .01);
            TestAssert.True(page.Lines.Any(l => l.Text == "Edited"));
            TestAssert.Equal("Shared label", PdfPageAnalysis.Read(check.GetPage(2), default).Lines.Single().Text);
        }
        using (var check = Open(source))
        {
            var page = check.GetPage(1);
            var analysis = PdfPageAnalysis.Read(page, default);
            var forms = page.GetResources().GetResource(PdfName.XObject);
            var form = forms.KeySet().Select(n => forms.GetAsStream(n)).First(item => item.ContainsKey(PdfName.Matrix));
            form.Put(PdfName.Filter, new PdfName("UnknownFilter"));
            var guarded = PdfContentProgram.Read(page, default, analysis);
            TestAssert.True(!guarded.CanRemove(stamps[0].TextBox!.Replaces.ToHashSet()));
            TestAssert.True(guarded.CanRemove(rows.Single(b => b.TextBox?.Text == "After form").TextBox!.Replaces.ToHashSet()));
        }
        Console.WriteLine("SEPARATION only the targeted form placement changed, protected group and shared uses OK");
    }

    private static TextLine Line(string value, Rect bounds)
    {
        var width = bounds.Width / value.Length;
        return new(value.Select((ch, i) =>
        {
            var r = new Rect(bounds.X + i * width, bounds.Y, width, bounds.Height);
            return new TextAtom(ch.ToString(), new(r.TopLeft, r.TopRight, r.BottomLeft, r.BottomRight), TextOrigin.Recognized, .99);
        }).ToArray());
    }

    private static void SmoothPaper()
    {
        const int w = 300, h = 72;
        var pixels = new Color[w * h];
        Color Paper(int x, int y) => Color.FromRgb((byte)(192 + x * 36 / w), (byte)(216 - y * 18 / h), 221);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) pixels[y * w + x] = Paper(x, y);
        var colors = new[] { Colors.DarkRed, Colors.DarkRed, Colors.Black, Colors.Black };
        // Four separated printed glyphs surrounded by a rule and an isolated
        // dot. Non-text pixels must never be part of the restoration mask.
        for (int k = 0; k < 4; k++)
            for (int y = 15; y < 54; y++)
                for (int x = 0; x < 38; x++)
                    if (x < 6 || y < 21 || y > 46 || y is >= 30 and <= 35)
                        pixels[y * w + 30 + k * 66 + x] = colors[k];
        for (int x = 0; x < w; x++) pixels[57 * w + x] = Colors.Navy;
        for (int i = 1; i < 7; i++) for (int y = 30; y < 36; y++) pixels[y * w + i] = Colors.Black;
        // A red arrow touches the rule next to a red character. Removing
        // the rule from component analysis must not detach the arrow tip.
        for (int y = 45; y < 57; y++)
            for (int x = 23; x <= 26; x++) pixels[y * w + x] = Colors.DarkRed;
        var line = Line("EEEE", new(25, 11, 248, 48));
        var match = ScanInkSeparation.Analyze(pixels, w, h, new Rect(0, 0, w, h), line, false, default);
        TestAssert.True(!match.Map.IsSolid && match.Colors.Count > 0);
        for (int i = 0; i < pixels.Length; i++)
        {
            var x = i % w; var y = i / w;
            var painted = match.Map.Mask[i] != 0;
            if (y == 57 || x < 27) TestAssert.True(!painted, "An adjacent arrow tip or rule was erased.");
            if (pixels[i] != Paper(x, y) && x >= 27 && y != 57) TestAssert.True(painted);
            if (!painted) continue;
            var actual = match.Map.At(x, y);
            TestAssert.True(Math.Abs(actual.R - Paper(x, y).R) <= 2 && Math.Abs(actual.G - Paper(x, y).G) <= 2);
        }
        // Recover the grey rule under two pixels of a red descender.
        var touching = (Color[])pixels.Clone();
        for (int x = 0; x < w; x++) touching[54 * w + x] = Colors.Gray;
        for (int x = 48; x <= 51; x++) touching[54 * w + x] = Colors.DarkRed;
        var joined = ScanInkSeparation.Analyze(touching, w, h, new Rect(0, 0, w, h), line, false, default);
        TestAssert.True(joined.Map.Mask[54 * w + 49] != 0);
        TestAssert.Equal(Colors.Gray, joined.Map.At(49, 54));
        TestAssert.Equal((byte)0, joined.Map.Mask[54 * w + 145]);
        touching[54 * w + 73] = Color.FromRgb(150, 147, 144);
        var compressed = ScanInkSeparation.Analyze(touching, w, h, new Rect(0, 0, w, h), line, true, default);
        TestAssert.Equal((byte)4, compressed.Map.Mask[54 * w + 49]);
        TestAssert.Equal(Colors.Gray, compressed.Map.At(49, 54));
        TestAssert.Equal((byte)0, compressed.Map.Mask[54 * w + 73]);
        var obstructed = (Color[])pixels.Clone();
        for (int y = 0; y < h; y++) obstructed[y * w + 56] = Colors.Red;
        try
        {
            ScanInkSeparation.Analyze(obstructed, w, h, new Rect(0, 0, w, h), line, false, default);
            throw new InvalidOperationException("A line through the first letter must stay protected.");
        }
        catch (InvalidDataException ex) { TestAssert.True(ex.Message.Contains("边框")); }
        for (int i = 0; i < 35; i++) pixels[(i + 15) * w + 30 + i] = Colors.DeepSkyBlue;
        try
        {
            ScanInkSeparation.Analyze(pixels, w, h, new Rect(0, 0, w, h), line, false, default);
            throw new InvalidOperationException("Two intersecting pigments must stay protected.");
        }
        catch (InvalidDataException ex) { TestAssert.True(ex.Message.Contains("保留原图")); }
        Console.WriteLine("SEPARATION gradient, two colours, neighbouring rule and intersecting ink OK");
    }

    private static void ColouredShadow()
    {
        const int w = 388, h = 90;
        var rect = new Rect(0, 0, w, h);
        var pixels = Enumerable.Repeat(Colors.White, w * h).ToArray();
        var orange = Color.FromRgb(255, 154, 0);
        var shadow = Color.FromRgb(158, 158, 158);
        for (int d = 4; d >= 0; d -= 4)
            for (int y = 17; y < 70; y++)
                for (int letter = 0; letter < 6; letter++)
                    for (int x = 0; x < 44; x++)
                        if (x < 8 || y < 26 || y > 61 || y is >= 39 and < 48)
                            pixels[(y + d) * w + 16 + letter * 62 + x + d] = d == 0 ? orange : shadow;
        var line = Line("EEEEEE", new(11, 13, 365, 62));
        var result = ScanInkSeparation.Analyze(pixels, w, h, rect, line, true, default);
        TestAssert.True(result.Map.HasShadow);
        for (int i = 0; i < pixels.Length; i++)
            if (pixels[i] != Colors.White) TestAssert.True(result.Map.Mask[i] != 0);
        TestAssert.Equal(orange, result.Foreground);
        // An unrelated grey mark in the same sample rules out reconstruction.
        for (int y = 29; y < 37; y++)
            for (int x = 66; x < 74; x++) pixels[y * w + x] = shadow;
        try
        {
            ScanInkSeparation.Analyze(pixels, w, h, rect, line, true, default);
            throw new InvalidOperationException("A disconnected grey mark was erased with a shadow.");
        }
        catch (InvalidDataException ex) { TestAssert.True(ex.Message.Contains("笔迹")); }
    }

    private static void DenseRuledPaper()
    {
        const int w = 260, h = 66;
        var pixels = Enumerable.Repeat(Colors.White, w * h).ToArray();
        var ink = Color.FromRgb(57, 71, 98);
        var rule = Color.FromRgb(111, 128, 151);
        var edge = Color.FromRgb(182, 194, 212);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (y < 14 || y >= 52) pixels[y * w + x] = (y == 52 ? edge : rule);
                if (y >= 17 && y < 52 && x >= 12 && (x - 12) % 48 < 40 &&
                    ((x - 12) % 48 < 7 || y < 24 || y is >= 32 and < 38 || y >= 45))
                    pixels[y * w + x] = ink;
            }
        for (int x = 20; x < 30; x++) pixels[52 * w + x] = ink;
        var rect = new Rect(0, 0, w, h);
        var line = Line("EEEEE", new(10, 11, 239, 46));
        var result = ScanInkSeparation.Analyze(pixels, w, h, rect, line, true, default);
        TestAssert.Equal(Colors.White, result.Map.At(14, 20));
        TestAssert.Equal((byte)1, result.Map.Mask[20 * w + 14]);
        TestAssert.Equal(edge, result.Map.At(26, 52));
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int k = y * w + x;
                if (pixels[k] == rule || pixels[k] == edge)
                    TestAssert.Equal((byte)0, result.Map.Mask[k]);
            }
        // Similar proportions of light and dark paper without continuous
        // rules are insufficient evidence for a table.
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) pixels[y * w + x] = ((x + y) % 3) switch
            {
                0 => Colors.White,
                1 => Colors.Teal,
                _ => Colors.Goldenrod
            };
        try
        {
            ScanInkSeparation.Analyze(pixels, w, h, rect, line, true, default);
            throw new InvalidOperationException("A patterned background must remain protected.");
        }
        catch (InvalidDataException ex) { TestAssert.True(ex.Message.Contains("保留原图")); }
    }

    private static void SubpixelEdges()
    {
        const int w = 96, h = 64;
        var pixels = Enumerable.Repeat(Colors.White, w * h).ToArray();
        var line = Line("III", new(12, 9, 70, 46));
        var rect = new Rect(0, 0, w, h);
        // Alternating warm/cool edges along narrow black stems. Using only
        // per-pixel distance to black would mistake them for coloured pen.
        foreach (var left in new[] { 15, 41, 67 })
            for (int y = 15; y < 50; y++)
                for (int t = 0; t < 12; t++)
                    pixels[y * w + left + t] = t switch
                    {
                        < 3 => Color.FromRgb(225, 120, 20),
                        > 8 => Color.FromRgb(20, 120, 225),
                        _ => Colors.Black
                    };
        var result = ScanInkSeparation.Analyze(pixels, w, h, rect, line, true, default);
        TestAssert.Equal(Colors.Black, result.Foreground);
        TestAssert.True(result.Map.Mask[18 * w + 15] == 1 && result.Map.Mask[38 * w + 78] == 1);
        // A real stroke through the same antialiased letter still blocks
        // separation even if the rest of its contours have paired fringes.
        for (int y = 29; y <= 32; y++)
            for (int x = 15; x <= 26; x++) pixels[y * w + x] = Colors.Red;
        try
        {
            ScanInkSeparation.Analyze(pixels, w, h, rect, line, true, default);
            throw new InvalidOperationException("A saturated overprint on subpixel text was removed.");
        }
        catch (InvalidDataException ex) { TestAssert.True(ex.Message.Contains("笔迹")); }
        // A dark grey core occupying less than 10% of a faint neutral
        // stroke is still the same ink. No extra colour is present.
        for (int i = 0; i < pixels.Length; i++)
            if (pixels[i] != Colors.White) pixels[i] = (i / w) % 12 == 0 ? Colors.Black : Colors.Gray;
        var grey = ScanInkSeparation.Analyze(pixels, w, h, rect, line, true, default);
        TestAssert.True(grey.Map.Mask[24 * w + 21] == 1 && grey.Map.Mask[25 * w + 21] == 1);
    }

    private static void SeparateSmallLabels()
    {
        const int w = 124, h = 100;
        var pixels = Enumerable.Repeat(Colors.White, w * h).ToArray();
        var rect = new Rect(0, 0, w, h);
        var two = Line("EE", new(20, 19, 82, 64));
        void Paint(int x0, int y0, int width, int height, Color color)
        {
            for (int y = y0; y < y0 + height; y++)
                for (int x = x0; x < x0 + width; x++) pixels[y * w + x] = color;
        }
        void Letter(int x)
        {
            Paint(x, 30, 5, 40, Colors.Firebrick);
            foreach (var y in new[] { 30, 47, 65 }) Paint(x, y, 23, 5, Colors.Firebrick);
        }
        Letter(38);
        Letter(74);
        // The right half of a round junction is inside a padded OCR box.
        // It must stay attached to the connector after both letters move.
        Paint(5, 0, 10, h, Colors.Black);
        for (int y = 10; y < 40; y++)
            for (int x = 0; x < 26; x++)
                if ((x - 10) * (x - 10) + (y - 25) * (y - 25) < 225) pixels[y * w + x] = Colors.Black;
        var result = ScanInkSeparation.Analyze(pixels, w, h, rect, two, true, default);
        for (int i = 0; i < pixels.Length; i++)
        {
            if (pixels[i] == Colors.Firebrick) TestAssert.Equal((byte)1, result.Map.Mask[i]);
            if (pixels[i] == Colors.Black) TestAssert.Equal((byte)0, result.Map.Mask[i]);
        }
        // Reject an ambiguous single-character detection spanning two
        // matching letters. Neither letter should disappear on conversion.
        Array.Fill(pixels, Colors.White);
        Letter(38);
        Letter(74);
        var single = Line("E", new(34, 23, 67, 54));
        try
        {
            ScanInkSeparation.Analyze(pixels, w, h, rect, single, false, default);
            throw new InvalidOperationException("A single character must not swallow a second one.");
        }
        catch (InvalidDataException e) { TestAssert.True(e.Message.Contains("校对")); }
        // A black slanted tick connected to a rule extends through the
        // lower edge of the first letter. It is not part of its descender.
        Paint(0, 80, w, 6, Colors.Black);
        Paint(38, 23, 5, 42, Colors.Firebrick);
        for (int y = 60; y < 80; y++) Paint(38 + (y - 60), y, 7, 1, Colors.Black);
        try
        {
            ScanInkSeparation.Analyze(pixels, w, h, rect, Line("EE", new(34, 23, 67, 53)), false, default);
            throw new InvalidOperationException("A crossing tick must not be erased.");
        }
        catch (InvalidDataException e) { TestAssert.True(e.Message.Contains("线条")); }
        // A very faint vertical echo along the left stem is JPEG ringing.
        // A detached grey stroke several pixels away must stay intact.
        Array.Fill(pixels, Colors.White);
        Letter(38);
        Letter(74);
        var grey = Color.FromRgb(210, 210, 210);
        Paint(36, 32, 1, 35, grey);
        Paint(29, 32, 1, 35, grey);
        var fringe = ScanInkSeparation.Analyze(pixels, w, h, rect, Line("EE", new(28, 22, 71, 54)), true, default);
        TestAssert.Equal((byte)2, fringe.Map.Mask[44 * w + 36]);
        TestAssert.Equal((byte)0, fringe.Map.Mask[44 * w + 29]);

        // A very small coloured marker and a narrow glyph may both have
        // fewer than nine source pixels, even when their colours are clear.
        Array.Fill(pixels, Colors.White);
        Paint(41, 41, 2, 2, Colors.OrangeRed);
        Paint(49, 39, 1, 7, Colors.Black);
        var tiny = ScanInkSeparation.Analyze(pixels, w, h, rect, Line("•I", new(40, 37, 11, 10)), false, default);
        TestAssert.Equal(Colors.Black, tiny.Foreground);
        TestAssert.Equal(Colors.OrangeRed, tiny.Colors.Single().Color);

        // A short, warm JPEG fringe on the shoulder of a neutral glyph.
        // The same mark next to a white gap or opposite tint is independent.
        Array.Fill(pixels, Colors.White);
        foreach (var left in new[] { 38, 74 })
        {
            Paint(left, 30, 5, 40, Colors.Black);
            foreach (var y in new[] { 30, 47, 65 }) Paint(left, y, 23, 5, Colors.Black);
            Paint(left, 37, 1, 4, Color.FromRgb(94, 64, 40));
            Paint(left - 3, 37, 2, 4, Color.FromRgb(248, 242, 201));
        }
        Paint(70, 37, 1, 4, Color.FromRgb(248, 242, 201));
        Paint(73, 37, 1, 4, Color.FromRgb(255, 240, 223));
        var edgeLine = Line("EE", new(32, 22, 67, 54));
        var edge = ScanInkSeparation.Analyze(pixels, w, h, rect, edgeLine, true, default);
        TestAssert.Equal((byte)2, edge.Map.Mask[38 * w + 71]);
        TestAssert.Equal((byte)0, edge.Map.Mask[38 * w + 35]);
        Paint(73, 37, 1, 4, Color.FromRgb(223, 240, 255));
        var mark = ScanInkSeparation.Analyze(pixels, w, h, rect, edgeLine, true, default);
        TestAssert.Equal((byte)0, mark.Map.Mask[38 * w + 71]);
    }

    private static void DetachedDiagramLabel()
    {
        const int w = 170, h = 82;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new(0,0,w,h));
            dc.DrawText(new FormattedText("result", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Arial"), 52, Brushes.Black, 1), new(9, 9));
        }
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var rgba = new byte[w*h*4];
        bitmap.CopyPixels(rgba, w*4, 0);
        var row = Line("result", new(7, 7, 153, 65));
        var pixels = Enumerable.Range(0,w*h).Select(i => Color.FromRgb(rgba[i*4+2], rgba[i*4+1], rgba[i*4])).ToArray();
        // A bent connector enters on the upper margin, passes down the
        // right edge of the recognized box and leaves below the word.
        for (var y = 0; y < h; y++)
        {
            var x0 = 151 - Math.Max(0, Math.Max(13-y, y-69))*3;
            for (var x = x0; x < x0 + 5; x++) pixels[y*w+x] = Colors.Navy;
        }
        var area = new Rect(0,0,w,h);
        void Reject(TextLine input, bool verify)
        {
            try
            {
                ScanInkSeparation.Analyze(pixels, w, h, area, input, false, default, verify);
                throw new InvalidOperationException("Detached-ink checks accepted an unsafe diagram");
            }
            catch (InvalidDataException) { }
        }
        Reject(row, false);
        var match = ScanInkSeparation.Analyze(pixels, w, h, area, row, false, default, verifyMargin: true);
        TestAssert.True(match.GuardedInk.Count > 0);
        int ink = 0, outline = 0;
        for (var i = 0; i < pixels.Length; i++)
        {
            if (pixels[i] == Colors.Navy)
            {
                outline++;
                TestAssert.Equal((byte)0, match.Map.Mask[i]);
            }
            else if (pixels[i].G < 120)
            {
                ink++;
                TestAssert.Equal((byte)1, match.Map.Mask[i]);
            }
        }
        var guard = new ScanLineChange(1,"test",3,"image",area,new(0,0,w,h),Colors.White)
            { GuardedInk = match.GuardedInk };
        PdfScanTextEditor.CheckGuardedInk([guard], [match.Ink]);
        try
        {
            PdfScanTextEditor.CheckGuardedInk([guard], [new Rect(140,30,14,30)]);
            throw new InvalidOperationException("Reflow overwrote the protected connector");
        }
        catch (InvalidDataException) { }
        Reject(Line("WWWWWW", row.Bounds), true);
        Reject(new(row.Atoms.Select(a => a with { Confidence = .90 }).ToArray()), true);
        for (int y = 36; y < 41; y++)
            for (int x = 70; x < 153; x++) pixels[y*w+x] = Colors.Navy;
        Reject(row, true);
        Console.WriteLine($"SEPARATION diagram {ink} ink and {outline} connector pixels, crossing and confidence checks OK");
    }

    private static byte[] Encode(BitmapSource bitmap)
    {
        using var output = new MemoryStream();
        var encoder = new JpegBitmapEncoder { QualityLevel = 78 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(output);
        return output.ToArray();
    }

    private static void JpegBlocks()
    {
        // The selected and protected samples intentionally share several
        // compression units. An odd image size exercises partial last MCUs.
        const int width = 239, height = 113;
        var pixels = new byte[width * height * 3];
        var marked = new byte[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var i = (y * width + x) * 3;
                pixels[i] = (byte)(x % 120 + 50);
                pixels[i + 1] = (byte)(y + 90);
                pixels[i + 2] = (byte)(x / 2 + 80);
                if (y > 70 && y < 79 || x > 85 && x < 107 && y > 20 && y < 56)
                    pixels[i] = pixels[i + 1] = pixels[i + 2] = 20;
            }
        var source = Encode(BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb24, null, pixels, width * 3));
        using var initial = SKBitmap.Decode(source);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (x is >= 74 and < 120 && y is >= 14 and < 64 || x > 220 && y > 98)
                {
                    int k = width * y + x;
                    marked[k] = 1;
                    pixels[k * 3] = pixels[k * 3 + 1] = pixels[k * 3 + 2] = 255;
                }
            }
        var result = JpegPaperRepair.TryClean(source, pixels, marked, width, height, 3, default);
        TestAssert.True(result != null, "Baseline JPEG was not handled");
        using var repaired = SKBitmap.Decode(result!);
        TestAssert.Equal(initial.Width, repaired.Width);
        TestAssert.Equal(initial.Height, repaired.Height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var actual = repaired.GetPixel(x, y);
                if (x < 62 || x > 130 && x < 205 || y is >= 70 and < 79)
                    TestAssert.Equal(initial.GetPixel(x, y), actual, $"Unrelated JPEG content changed at {x},{y}");
                if (x is >= 80 and <= 114 && y is >= 18 and <= 58 || x > 224 && y > 102)
                    TestAssert.True(Math.Min(actual.Red, Math.Min(actual.Green, actual.Blue)) >= 252);
            }
        foreach (var n in new[] { 0, 4, 20, source.Length / 2, source.Length - 2 })
            TestAssert.True(JpegPaperRepair.TryClean(source[..n], pixels, marked, width, height, 3, default) == null);
        TestAssert.True(JpegPaperRepair.TryClean(source, pixels, marked, width + 1, height, 3, default) == null);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        try
        {
            JpegPaperRepair.TryClean(source, pixels, marked, width, height, 3, cancel.Token);
            throw new InvalidOperationException("JPEG cancellation was ignored.");
        }
        catch (OperationCanceledException) { }
        Console.WriteLine("SEPARATION JPEG unselected blocks unchanged, odd dimensions, truncated input and cancellation OK");
    }

    // Use both normal and text-wrapped PDF filter arrays in the same image.
    // A successful edit must also preserve the second use of each tile.
    private static void WrapTile(PdfStream stream, CroppedBitmap tile, byte[] jpeg, PdfName format)
    {
        var payload = jpeg;
        if (PdfName.FlateDecode.Equals(format))
        {
            var pixels = new byte[tile.PixelWidth * tile.PixelHeight * 3];
            new FormatConvertedBitmap(tile, PixelFormats.Rgb24, null, 0).CopyPixels(pixels, 3 * tile.PixelWidth, 0);
            using var compressed = new MemoryStream();
            using (var zip = new ZLibStream(compressed, CompressionLevel.Optimal, true)) zip.Write(pixels);
            payload = compressed.ToArray();
        }
        var chain = new PdfArray();
        if (tile.SourceRect.X == 0)
        {
            chain.Add(new PdfName("ASCIIHexDecode"));
            payload = Encoding.ASCII.GetBytes(Convert.ToHexString(payload) + ">");
        }
        chain.Add(format);
        stream.SetData(payload);
        stream.SetCompressionLevel(CompressionConstants.NO_COMPRESSION);
        stream.Put(PdfName.Filter, chain);
    }

    private static void TiledScan(string directory, PdfName? filter = null)
    {
        const int w = 780, h = 318;
        var visual = new DrawingVisual();
        var type = new Typeface("Arial");
        var red = new SolidColorBrush(Color.FromRgb(186, 34, 23));
        FormattedText Word(string text, Brush brush) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            type, 62, brush, 1);
        var first = Word("READY ", red);
        var last = Word("GO", Brushes.Black);
        var start = 50 + first.WidthIncludingTrailingWhitespace;
        var end = start + last.Width;
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
            dc.DrawText(first, new Point(50, 48));
            dc.DrawText(last, new Point(start, 48));
            dc.DrawRectangle(Brushes.SteelBlue, null, new Rect(20, 120, w - 40, 3));
            dc.DrawText(Word("KEEP", Brushes.DarkGreen), new Point(520, 48));
        }
        var sourceBitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        sourceBitmap.Render(visual);
        sourceBitmap.Freeze();
        var file = Path.Combine(directory, "mixed.pdf");
        using (var doc = new PdfDocument(new PdfWriter(file)))
        {
            var page = doc.AddNewPage(new PageSize(w, h));
            var other = doc.AddNewPage(new PageSize(w, h));
            var tiles = new[] {new Int32Rect(0,0,213,88),new Int32Rect(212,0,w-212,88),
                new Int32Rect(0,87,213,h-87),new Int32Rect(212,87,w-212,h-87)};
            foreach (var crop in tiles)
            {
                var tile = new CroppedBitmap(sourceBitmap, crop);
                var compressed = Encode(tile);
                var resource = new PdfImageXObject(ImageDataFactory.Create(compressed));
                if (filter != null) WrapTile(resource.GetPdfObject(), tile, compressed, filter);
                foreach (var target in new[] { page, other })
                {
                    var name = target.GetResources().AddImage(resource);
                    int x = crop.X, y = h - crop.Y - crop.Height, r = x + crop.Width, t = y + crop.Height;
                    var ops = FormattableString.Invariant($"q {x} {y} m {r} {y} l {r} {t} l {x} {t} l h W* n {crop.Width} 0 0 {crop.Height} {x} {y} cm {name} Do Q\n");
                    target.NewContentStreamAfter().SetData(Encoding.ASCII.GetBytes(ops));
                }
            }
            var ink = new PdfArray();
            ink.Add(new PdfArray(new float[] { 90, 226, 142, 252, 169, 219 }));
            page.AddAnnotation(new PdfInkAnnotation(new Rectangle(84, 210, 95, 50), ink));
        }
        var original = File.ReadAllBytes(file);
        var row = Line("READY GO", new Rect(47, 46, end - 44, 70));
        if (filter == PdfName.DCTDecode)
        {
            // A trailing JPEG codec is insufficient to accept an arbitrary
            // filter chain. Do not decode or edit an unrecognized envelope.
            using var invalid = new MemoryStream();
            using (var pdf = new PdfDocument(new PdfReader(new MemoryStream(original)), new PdfWriter(invalid)))
            {
                var images = pdf.GetPage(1).GetResources().GetResourceNames(PdfName.XObject);
                foreach (var name in images)
                {
                    var image = (PdfStream)pdf.GetPage(1).GetResources().GetResourceObject(PdfName.XObject, name);
                    var filters = new PdfArray();
                    filters.Add(new PdfName("UnknownEnvelope"));
                    filters.Add(PdfName.DCTDecode);
                    image.Put(PdfName.Filter, filters);
                }
            }
            try
            {
                PdfScanTextEditor.Inspect(invalid.ToArray(), 1, [row], [row], PdfStudioState.Empty, default);
                throw new InvalidOperationException("Unexpected image filter chain was accepted.");
            }
            catch (InvalidDataException ex) when (ex.Message.Contains("图片编码")) { }
        }
        var candidate = PdfScanTextEditor.Inspect(original, 1, [row], [row], PdfStudioState.Empty, default);
        TestAssert.Equal(4, candidate.Changes.Count);
        TestAssert.True(candidate.Box.StyleAt(1).Foreground.R > 140 && candidate.Box.StyleAt(7).Foreground.R < 80);
        TestAssert.True(candidate.Box.HorizontalScale is > .74 and < 1.3);
        var output = PdfContentEditor.Apply(original, PdfStudioState.Empty with
        {
            ScanChanges = candidate.Changes,
            Boxes = [candidate.Box with { Modified = true, X = 105, Y = 195 }]
        });
        var suffix = filter == null ? "" : "-" + filter.GetValue();
        StudioInlineTests.CopySample(file, "separation-before" + suffix);
        File.WriteAllBytes(file, output);
        StudioInlineTests.CopySample(file, "separation-after" + suffix);
        using var src = Open(original);
        using var dst = Open(output);
        var annotation = dst.GetPage(1).GetAnnotations().Single();
        TestAssert.Equal(PdfName.Ink, annotation.GetSubtype());
        TestAssert.Equal(src.GetPage(1).GetAnnotations().Single().GetPdfObject().GetAsArray(PdfName.InkList).ToString(),
            annotation.GetPdfObject().GetAsArray(PdfName.InkList).ToString());
        TestAssert.True(PdfPageAnalysis.Read(dst.GetPage(1), default).Lines.Single().Text.Contains("READY GO"));
        var baseline = Raster(original, 1).GetAwaiter().GetResult();
        var edited = Raster(output, 1).GetAwaiter().GetResult();
        var otherPage = Raster(output, 2).GetAwaiter().GetResult();
        TestAssert.True(baseline.AsSpan().SequenceEqual(otherPage), "Editing one placement changed a shared image.");
        int originalDark = 0, remaining = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (w * y + x) * 4;
                if (y >= 120 && y < 125 || x >= 485)
                    TestAssert.True(baseline.AsSpan(i, 3).SequenceEqual(edited.AsSpan(i, 3)), $"Rule or neighbour changed at {x},{y}");
                // In the two antialiasing rows above the rule, the last edited
                // compression block can round by one or two channel levels.
                if (y is 118 or 119)
                    for (int c = 0; c < 3; c++) TestAssert.True(Math.Abs(baseline[i + c] - edited[i + c]) <= 3);
                if (y is >= 44 and <= 112 && x >= 45 && x <= end + 3)
                {
                    if (baseline.AsSpan(i, 3).ContainsAnyInRange((byte)0, (byte)175))
                    {
                        originalDark++;
                        if (edited.AsSpan(i, 3).ContainsAnyInRange((byte)0, (byte)249)) remaining++;
                    }
                    TestAssert.True(!edited.AsSpan(i, 3).ContainsAnyInRange((byte)0, (byte)218));
                }
            }
        TestAssert.True(originalDark > 1000 && remaining == 0, $"Before {originalDark}, old strokes left {remaining}");
        Console.WriteLine($"SEPARATION four shared tiles {filter?.GetValue() ?? "JPEG"}, bleed, annotation and mixed text OK");
    }

    internal static async Task<byte[]> Raster(byte[] data, int page, int width = 780, int height = 318)
    {
        var settings = new PDFtoImage.RenderOptions { Width = width, Height = height, WithAnnotations = false, BackgroundColor = SKColors.White };
        await foreach (var bitmap in PDFtoImage.Conversion.ToImagesAsync(data, [page - 1], null, settings, default).ConfigureAwait(false))
        {
            using (bitmap)
            {
                TestAssert.True(bitmap.Width == width && bitmap.Height == height && bitmap.BytesPerPixel == 4);
                return bitmap.Bytes;
            }
        }
        throw new InvalidOperationException();
    }
}
