using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using StandardFonts = iText.IO.Font.Constants.StandardFonts;
using iText.IO.Image;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.ViewModels;
using PageSize = iText.Kernel.Geom.PageSize;
using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Services.Ocr;

namespace InkboardPdfStudio.Tests.Services.Documents;

internal static class StudioAdaptiveTests
{
    internal static void Run()
    {
        VerifySpaceBoundaries();
        VerifyBackgrounds();
        TestWordPicture(underlined: true);
        TestWordPicture(underlined: false);
        TestWordPicture(underlined: true, jpeg: true);
        TestGradientSlide();
        VerifyFonts();
    }

    private static void VerifySpaceBoundaries()
    {
        // Columns in the recognized space contain the left side of the
        // next glyph. It must be visible in a cropped selection or drag.
        float[] misplaced = [0, 0, 0, 0, 1, 1, 2, 13, 21, 42, 51, 59, 63, 54, 49, 40];
        TestAssert.Equal((0d, 6d), NeuralOcrEngine.TrimWordSpace(misplaced, 100, 0, 16));
        TestAssert.Equal((10d, 16d), NeuralOcrEngine.TrimWordSpace(misplaced.Reverse().ToArray(), 100, 0, 16));
        TestAssert.Equal((4d, 8d), NeuralOcrEngine.TrimWordSpace(
            [80, 65, 42, 0, 1, 0, 0, 1, 0, 25, 42, 77], 100, 0, 12));

        // Two paper gaps, a narrow gap, a faint edge and an already
        // well-positioned subpixel space must stay unchanged.
        TestAssert.Equal((0d, 11d), NeuralOcrEngine.TrimWordSpace(
            [70, 40, 0, 0, 0, 0, 80, 0, 0, 0, 0], 100, 0, 11));
        TestAssert.Equal((0d, 6d), NeuralOcrEngine.TrimWordSpace([80, 60, 0, 0, 0, 90], 100, 0, 6));
        TestAssert.Equal((0d, 6d), NeuralOcrEngine.TrimWordSpace([12, 11, 0, 0, 0, 0], 100, 0, 6));
        TestAssert.Equal((.3, 6.4), NeuralOcrEngine.TrimWordSpace([52, 0, 0, 0, 0, 0, 33], 100, .3, 6.4));
    }

    private static TextLine Row(string value, Rect area) => new(value.Select((ch, i) =>
        new TextAtom(ch.ToString(), TextQuad.FromRect(area).Slice((double)i / value.Length, (i + 1d) / value.Length),
            TextOrigin.Recognized, .99)).ToArray());

    private static void VerifyBackgrounds()
    {
        const int width = 360, height = 80;
        var strip = new Rect(0, 0, width, height);
        var row = Row("EEEEEE", new Rect(28, 14, 298, 51));
        var random = new Random(12);
        for (int variant = 0; variant <= 5; variant++)
        {
            var background = new Color[width * height];
            var data = new Color[background.Length];
            bool IsGlyph(int x, int y)
            {
                if (x < 34 || x >= 34 + 6 * 50 || y is < 20 or > 58) return false;
                int col = (x - 34) % 50;
                return col < 6 || col < 32 && (y < 26 || y > 52 || y is >= 36 and <= 41);
            }
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                double u = x / (width - 1d), v = y / (height - 1d);
                byte shade = (byte)random.Next(80, 251);
                var c = variant switch
                {
                    0 => Color.FromRgb((byte)(62 + 169 * u), (byte)(140 + 86 * u + v * 19), 245),
                    1 => Color.FromRgb((byte)(240 - Math.Abs(.45 - u) * 300), 235, (byte)(176 + 56 * u * v)),
                    2 => x < 183 ? Colors.LightSkyBlue : Colors.LemonChiffon,
                    3 => Color.FromRgb((byte)(95 + v * 135), (byte)(220 - v * 29), (byte)(230 + u * 22)),
                    4 => (x / 4 + y / 6) % 2 == 0 ? Colors.LightSteelBlue : Colors.Orange,
                    _ => Color.FromRgb(shade, (byte)(255 - shade), (byte)random.Next(130, 251))
                };
                background[i] = c;
                data[i] = IsGlyph(x, y) ? Color.FromRgb(12, 18, 26) : c;
            }
            if (variant > 3)
            {
                try
                {
                    ScanInkSeparation.Analyze(data, width, height, strip, row, false, default);
                    throw new InvalidOperationException("Reconstructed a patterned or noisy background.");
                }
                catch (InvalidDataException ex) { TestAssert.True(ex.Message.Contains("保留原图")); }
                continue;
            }
            var result = ScanInkSeparation.Analyze(data, width, height, strip, row, false, default);
            int maxError = 0, tested = 0;
            for (int i = 0; i < data.Length; i++)
            {
                int x = i % width, y = i / width;
                if (IsGlyph(x, y)) TestAssert.True(result.Map.Mask[i] == 1, $"Missing stroke in banner {variant}.");
                if (result.Map.Mask[i] == 0) continue;
                var actual = result.Map.At(x, y);
                var expected = background[i];
                maxError = Math.Max(maxError, Math.Max(Math.Abs(actual.R - expected.R),
                    Math.Max(Math.Abs(actual.G - expected.G), Math.Abs(actual.B - expected.B))));
                tested++;
            }
            Console.WriteLine($"BANNER {variant} {tested} repaired pixels, maximum channel difference {maxError}");
            TestAssert.True(maxError <= 2);
        }
    }

    // Three equal-width words, a nearby page rule and either a continuous
    // underline or a diagram crossing the left word. Only the middle word moves.
    private static void TestWordPicture(bool underlined, bool jpeg = false)
    {
        const int w = 780, h = 318, x = 52, y = 50;
        const string value = "LEFT WORD NEXT";
        var type = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Consolas"), 54, jpeg ? Brushes.DodgerBlue : Brushes.MidnightBlue, 1);
        var step = type.Width / value.Length;
        int bottom = (int)Math.Round(y + type.Baseline);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
            dc.DrawText(type, new Point(x, y));
            if (underlined)
                dc.DrawRectangle(jpeg ? Brushes.DodgerBlue : Brushes.MidnightBlue, null, new Rect(x + 3, bottom + 2, (int)type.Width - 6, 3));
            else
                dc.DrawRectangle(Brushes.IndianRed, null, new Rect(x + 47, y - 32, 4, 113));
            dc.DrawRectangle(Brushes.RoyalBlue, null, new Rect(9, bottom + 13, 741, 2));
        }
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        using var encoded = new MemoryStream();
        BitmapEncoder encoder = jpeg ? new JpegBitmapEncoder { QualityLevel = 93 } : new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(encoded);
        var image = ImageDataFactory.Create(encoded.ToArray());
        byte[] Create(bool hiddenLine)
        {
            using var stream = new MemoryStream();
            using (var pdf = new PdfDocument(new PdfWriter(stream)))
            {
                var page = pdf.AddNewPage(new PageSize(w, h));
                var canvas = new PdfCanvas(page);
                canvas.AddImageFittedIntoRectangle(image, page.GetPageSize(), false);
                if (hiddenLine)
                    canvas.BeginText().SetTextRenderingMode(3)
                        .SetFontAndSize(PdfFontFactory.CreateFont(StandardFonts.COURIER), (float)(step / .6))
                        .MoveText(x, h - bottom).ShowText(value).EndText();
                canvas.Release();
            }
            return stream.ToArray();
        }
        var original = Create(false);
        var line = Row(value, new Rect(x, bottom - 39, type.Width, 46));
        var part = ScanTextFragment.Create(line, line.Atoms.Skip(5).Take(4).ToArray())!;
        var candidate = PdfScanTextEditor.Inspect(original, 1, [line], [line], PdfStudioState.Empty, default, part);
        TestAssert.Equal("WORD", candidate.Box.Text);
        TestAssert.Equal(underlined, candidate.Box.Style.Underline);
        if (jpeg)
        {
            // The fringe above the underline in both spaces belongs to
            // the retained line even where the JPEG has a wide colour halo.
            var repair = candidate.Changes.Single().Restore!;
            var band = repair.UnderlineSegment!.Value;
            for (int dy = 3; dy <= 5; dy++)
            {
                int row = (band.Y - dy) * repair.Width;
                TestAssert.True(repair.Mask[row + band.X - 8] == 0);
                TestAssert.True(repair.Mask[row + band.X + band.Width + 8] == 0);
            }
        }
        var revised = PdfContentEditor.Apply(original, PdfStudioState.Empty with
        {
            ScanChanges = candidate.Changes,
            Boxes = [candidate.Box with { Modified = true, X = 202, Y = 192 }]
        });
        var a = StudioSeparationTests.Raster(original, 1).GetAwaiter().GetResult();
        var b = StudioSeparationTests.Raster(revised, 1).GetAwaiter().GetResult();
        int removed = 0, newInk = 0;
        for (int j = 0; j < h; j++)
        for (int i = 0; i < w; i++)
        {
            int k = (j * w + i) * 4;
            if (j > 168 && j < 301 && i is > 170 and < 420)
            {
                if (b[k + 1] < (jpeg ? 190 : 110)) newInk++;
                continue;
            }
            if (i >= Math.Floor(x + step * 5) && i < Math.Ceiling(x + step * 9) && j >= y && j < bottom + 9)
            {
                if (a[k + 1] < (jpeg ? 190 : 110)) removed++;
                if (jpeg && (i < x + step * 5 + 3 || i > x + step * 9 - 3)) continue;
                TestAssert.True(b[k + 1] >= (jpeg ? 228 : 245), $"Old ink at {i}/{j} after moving WORD (underline={underlined})");
                continue;
            }
            if (jpeg && i > x + step * 4.65 && i < x + step * 9.35 && j >= y - 8 && j < bottom + 12) continue;
            if (jpeg)
            {
                for (int c = 0; c < 3; c++)
                    TestAssert.True(Math.Abs(a[k + c] - b[k + c]) <= 4, $"Changed compressed neighbour at {i}/{j}");
            }
            else TestAssert.True(a.AsSpan(k, 3).SequenceEqual(b.AsSpan(k, 3)), $"Changed neighbour or rule at {i}/{j}");
        }
        TestAssert.True(removed > 600 && newInk > 600);
        if (!underlined)
        {
            var blocked = ScanTextFragment.Create(line, line.Atoms.Take(4).ToArray())!;
            try
            {
                PdfScanTextEditor.Inspect(original, 1, [line], [line], PdfStudioState.Empty, default, blocked);
                throw new InvalidOperationException("Converted the word intersecting a coloured diagram.");
            }
            catch (InvalidDataException) { }
            CheckInlineFallback(original, line);
        }
        if (underlined && !jpeg)
        {
            // A single hidden Tj shared by the whole row must remain intact.
            var shared = Create(true);
            using var pdf = new PdfDocument(new PdfReader(new MemoryStream(shared)));
            var page = pdf.GetPage(1);
            var analysis = PdfPageAnalysis.Read(page, default);
            var hidden = analysis.Lines.Single();
            var program = PdfContentProgram.Read(page, default, analysis);
            TestAssert.True(PdfScanTextEditor.CanReplaceLayer(analysis, hidden, program, out var all) && all.Length == 1);
            var selection = ScanTextFragment.Create(hidden, hidden.Atoms.Skip(5).Take(4).ToArray())!;
            TestAssert.True(!PdfScanTextEditor.CanReplaceLayer(analysis, selection.Selected, program, out _));
            try
            {
                PdfScanTextEditor.Inspect(shared, 1, [hidden], [hidden], PdfStudioState.Empty, default, selection);
                throw new InvalidOperationException("Removed adjacent invisible text.");
            }
            catch (InvalidDataException e) { TestAssert.True(e.Message.Contains("完整行")); }
        }
        Console.WriteLine($"WORD {underlined} {removed} restored source and {newInk} new pixels, neighbours and rule unchanged");
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
        {
            var label = jpeg ? "jpg-underline" : underlined ? "underline" : "diagram";
            File.WriteAllBytes(Path.Combine(folder, label + "-before.pdf"), original);
            File.WriteAllBytes(Path.Combine(folder, label + "-after.pdf"), revised);
        }
    }

    private static void CheckInlineFallback(byte[] original, TextLine row)
    {
        var directory = Directory.CreateTempSubdirectory("inkboard-diagram-");
        try
        {
            var path = Path.Combine(directory.FullName, "label.pdf");
            using (var file = new PdfDocument(new PdfReader(new MemoryStream(original)), new PdfWriter(path)))
                PdfSearchLayer.Append(file, new Dictionary<int, TextLine[]> { [1] = [row] }, default);
            var bytes = File.ReadAllBytes(path);
            var vm = new EditorViewModel();
            using var tab = new DocumentTabViewModel(Guid.NewGuid(), vm);
            vm.OpenDocument(path);
            vm.SelectTool(EditorToolKind.Select);
            var page = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            var embedded = page.Lines.Single();
            // The left label is overprinted. An edit of the whole row must fail.
            vm.SelectTextAsync(1, embedded.Atoms[0].Quad.Center, embedded.Atoms[^1].Quad.Center, page.Space.Size)
                .GetAwaiter().GetResult();
            TestAssert.True(!vm.EditScanLineAsync().GetAwaiter().GetResult() && !vm.HasUnsavedChanges);
            void Edit()
            {
                vm.SelectTextAsync(1, embedded.Atoms[5].Quad.Center, embedded.Atoms[8].Quad.Center, page.Space.Size)
                    .GetAwaiter().GetResult();
                vm.EditSelectedText();
                vm.ActiveEditLoad.GetAwaiter().GetResult();
                TestAssert.True(vm.BoxDraft?.Text == "WORD" && vm.InitialLength == 4, vm.RecognitionMessage);
                TestAssert.True(!vm.HasDraftChanges && !vm.HasUnsavedChanges);
            }
            Edit();
            vm.FinishEditing();
            TestAssert.True(!vm.HasUnsavedChanges && !vm.CanUndo && bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path)));
            Edit();
            vm.UpdateDraft("TASK", vm.BoxDraft!.Style);
            TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
            vm.ContentPreview.GetAwaiter().GetResult();
            vm.ActiveEditLoad.GetAwaiter().GetResult();
            vm.FinishEditing();
            var updated = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            TestAssert.Equal(1, updated.Lines.Count(l => l.Text == "TASK"));
            TestAssert.True(!updated.Lines.Any(l => l.Text.Contains("WORD")));
            TestAssert.True(updated.Lines.Any(l => l.Text.Contains("LEFT")) && updated.Lines.Any(l => l.Text.Contains("NEXT")));
            TestAssert.True(vm.Undo());
            vm.ContentPreview.GetAwaiter().GetResult();
            TestAssert.Equal(row.Text, vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!.Lines.Single().Text);
            Console.WriteLine("DIAGRAM inline edit opened only the isolated middle word, no-op exit and undo OK");
        }
        finally { directory.Delete(true); }
    }

    private static void TestGradientSlide()
    {
        const int w = 780, h = 318, x = 58, y = 52;
        const string value = "EDIT THIS TEXT";
        var font = new Typeface("Consolas");
        var heading = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            font, 54, Brushes.Black, 1);
        byte[] Create(bool draw)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var fill = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
                    GradientStops = [new(Colors.SkyBlue, 0), new(Colors.Honeydew, .40), new(Colors.Orange, .83)]
                };
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
                dc.DrawRectangle(fill, null, new Rect(0, 22, w, 119));
                dc.DrawText(new FormattedText(draw ? value : "EDIT      TEXT", CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, font, 54, Brushes.Black, 1), new Point(x, y));
                dc.DrawRectangle(Brushes.Teal, null, new Rect(0, 141, w, 3));
            }
            var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            using var picture = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(picture);
            using var data = new MemoryStream();
            using (var doc = new PdfDocument(new PdfWriter(data)))
            {
                var page = doc.AddNewPage(new PageSize(w, h));
                new PdfCanvas(page).AddImageFittedIntoRectangle(ImageDataFactory.Create(picture.ToArray()), page.GetPageSize(), false);
            }
            return data.ToArray();
        }
        var original = Create(true);
        var line = Row(value, new Rect(x, y + heading.Baseline - 41, heading.Width, 48));
        var selected = ScanTextFragment.Create(line, line.Atoms.Skip(5).Take(4).ToArray())!;
        var candidate = PdfScanTextEditor.Inspect(original, 1, [line], [line], PdfStudioState.Empty, default, selected);
        TestAssert.True(candidate.Changes[0].Restore!.Background != null);
        TestAssert.Equal("THIS", candidate.Box.Text);
        var revised = PdfContentEditor.Apply(original, PdfStudioState.Empty with
        {
            ScanChanges = candidate.Changes, Boxes = [candidate.Box with { Modified = true, X = 209, Y = 178 }]
        });
        var expected = StudioSeparationTests.Raster(Create(false), 1).GetAwaiter().GetResult();
        var actual = StudioSeparationTests.Raster(revised, 1).GetAwaiter().GetResult();
        int error = 0;
        for (int i = 0; i < 162 * w * 4; i++) error = Math.Max(error, Math.Abs(expected[i] - actual[i]));
        TestAssert.True(error <= 2, $"Moving a word from the gradient created a visible patch, max delta {error}");
        Console.WriteLine($"GRADIENT reference left blank at source, actual max channel difference {error}");
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is { Length: > 0 } folder)
        {
            File.WriteAllBytes(Path.Combine(folder, "gradient-before.pdf"), original);
            File.WriteAllBytes(Path.Combine(folder, "gradient-after.pdf"), revised);
        }
    }

    private static void VerifyFonts()
    {
        foreach (var (source, family, text, strong, slanted) in new[]
        {
            ("ABCDEF+Calibri-BoldItalic", "Calibri", "Simple headings", true, true),
            ("XYZZZY+Cambria", "Cambria", "Local document", false, false),
            ("ArialNarrow", "Arial Narrow", "PDF table", false, false),
            ("Georgia-Bold", "Georgia", "Camera angles", true, false),
            ("Tahoma", "Tahoma", "Address book", false, false),
            ("KaiTi", "KaiTi", "移动选中文字", false, false),
            ("FangSong", "FangSong", "调整字体字号", false, false),
            ("MicrosoftJhengHei", "Microsoft JhengHei", "標題文字測試", false, false)
        })
        {
            if (!PdfEditFonts.Available.Contains(family)) continue;
            var style = PdfEditFonts.FromSource(source, 32, Colors.Black);
            TestAssert.Equal(family, style.Family);
            var font = new PdfEditFonts().Resolve(style, text).Font;
            TestAssert.True(font.ContainsGlyph(text[0]));
            var face = family == "Arial Narrow" ? new Typeface(family) : new Typeface(new FontFamily(family),
                slanted ? FontStyles.Italic : FontStyles.Normal, strong ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                face, 40, Brushes.Black, 1);
            int w = (int)Math.Ceiling(formatted.Width) + 44, h = (int)Math.Ceiling(formatted.Height) + 36;
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen()) drawing.DrawText(formatted, new Point(16, 16));
            var picture = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            picture.Render(visual);
            var data = new byte[w * h * 4];
            var mask = new byte[w * h];
            var contrast = new byte[w * h];
            picture.CopyPixels(data, w * 4, 0);
            int left = w, top = h, right = 0, bottom = 0;
            for (int i = 0; i < mask.Length; i++)
            {
                contrast[i] = data[i * 4 + 3];
                if (contrast[i] < 32) continue;
                mask[i] = 2;
                left = Math.Min(left, i % w); right = Math.Max(right, i % w);
                top = Math.Min(top, i / w); bottom = Math.Max(bottom, i / w);
            }
            var actual = ScanFontMatch.Match(text, mask, contrast, w, left, top, right + 1 - left, bottom + 1 - top, default);
            TestAssert.Equal(new ScanFontMatch.Choice(family, strong, slanted), actual);
        }
    }
}
