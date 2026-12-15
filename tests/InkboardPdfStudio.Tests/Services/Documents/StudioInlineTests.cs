using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using iText.IO.Font.Constants;
using iText.IO.Image;
using iText.Kernel.Font;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.ViewModels;
using PageSize = iText.Kernel.Geom.PageSize;
using PdfRectangle = iText.Kernel.Geom.Rectangle;

namespace InkboardPdfStudio.Tests.Services.Documents;

public static partial class StudioTextTests
{
    internal static void CreateReverseLesson(string path)
    {
        var visual = new DrawingVisual();
        using (var ctx = visual.RenderOpen())
        {
            ctx.DrawRectangle(new SolidColorBrush(Color.FromRgb(23,49,82)), null, new Rect(0,0,1200,480));
            var title = new FormattedText("Offline text editing", CultureInfo.GetCultureInfo("en-US"),
                FlowDirection.LeftToRight, new Typeface("Arial"), 82, Brushes.White, 1);
            ctx.DrawText(title, new Point(85, 122));
            var secondary = new FormattedText("Chapter 01", CultureInfo.GetCultureInfo("en-US"),
                FlowDirection.LeftToRight, new Typeface("Arial"), 56, Brushes.White, 1);
            ctx.DrawText(secondary, new Point(85, 292));
        }
        var bitmap = new RenderTargetBitmap(1200,480,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        using var pdf = new PdfDocument(new PdfWriter(path));
        var page = pdf.AddNewPage(new PageSize(600,240));
        new PdfCanvas(page).AddImageFittedIntoRectangle(ImageDataFactory.Create(Encode(bitmap)), page.GetPageSize(), false);
    }

    // All seams go through letters. There is also unrelated ink to the right.
    internal static void CreateTiledLesson(string path)
    {
        var visual = new DrawingVisual();
        using (var ctx = visual.RenderOpen())
        {
            ctx.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1512, 756));
            ctx.DrawRectangle(new SolidColorBrush(Color.FromRgb(141, 159, 149)), null, new Rect(0, 20, 1512, 51));
            void Type(string value, double x, double y, double size, Brush ink)
            {
                var text = new FormattedText(value, CultureInfo.GetCultureInfo("en-US"), FlowDirection.LeftToRight,
                    new Typeface("Arial"), size, ink, 1.0);
                ctx.DrawText(text, new Point(x, y));
            }
            Type("Outline", 90, 126, 80, new SolidColorBrush(Color.FromRgb(208, 80, 46)));
            Type("A Review on MIPS instruction set", 126, 298, 48, Brushes.Black);
            Type("CPU Functional Unit", 126, 380, 48, Brushes.Black);
            Type("Single Cycle Processor", 126, 462, 48, Brushes.Black);
            Type("Practice makes progress", 126, 580, 48, Brushes.Black);
            for (var j = 0; j < 3; j++)
                ctx.DrawEllipse(Brushes.DarkSeaGreen, null, new Point(104, 326 + j * 82), 6, 6);
            var ink = new Pen(Brushes.MidnightBlue, 4);
            ctx.DrawLine(ink, new Point(974, 336), new Point(1036, 361));
            ctx.DrawLine(ink, new Point(1036, 361), new Point(1122, 307));
        }
        var bitmap = new RenderTargetBitmap(1512, 756, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        using var pdf = new PdfDocument(new PdfWriter(path));
        var page = pdf.AddNewPage(new PageSize(756, 378));
        var canvas = new PdfCanvas(page);
        for (var row = 0; row < 7; row++)
        for (var col = 0; col < 3; col++)
        {
            var tile = new CroppedBitmap(bitmap, new Int32Rect(col * 504, row * 108, 504, 108));
            var area = new PdfRectangle(col * 252, 378 - (row + 1) * 54, 252, 54);
            canvas.SaveState().Rectangle(area).Clip().EndPath();
            canvas.AddImageFittedIntoRectangle(ImageDataFactory.Create(Encode(tile)), area, false);
            canvas.RestoreState();
        }
        var second = pdf.AddNewPage(new PageSize(756, 378));
        var body = new PdfCanvas(second);
        var regular = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
        var bold = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);
        body.SaveState().Rectangle(0, 0, 756, 378).Clip().EndPath();
        body.BeginMarkedContent(new PdfName("P"));
        body.BeginText().SetFontAndSize(regular, 24).MoveText(55, 275).ShowText("Inline ")
            .SetFontAndSize(bold, 24).ShowText("PDF").SetFontAndSize(regular, 24).ShowText(" editing").EndText();
        body.EndMarkedContent();
        body.BeginText().SetFontAndSize(regular, 22).MoveText(55, 220).ShowText("CPU and CPU").EndText();
        body.RestoreState();
        body.SaveState().SetFillColorRgb(.07f,.16f,.25f).Rectangle(55, 18, 646, 66).Fill();
        body.SetFillColorRgb(.09f,.33f,.39f).Rectangle(182, 18, 519, 66).Fill();
        body.SetFillColorRgb(1,1,1).BeginText().SetFontAndSize(regular,21).MoveText(72,44)
            .ShowText("Light text on two colours").EndText().RestoreState();
    }
}

public static class StudioInlineTests
{
    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("inkboard-inline-");
        try
        {
            CheckSearchGlyphs();
            ReverseScan(temp.FullName);
            var path = Path.Combine(temp.FullName, "lesson.pdf");
            StudioTextTests.CreateTiledLesson(path);
            CopySample(path, "tiled-before");
            var hash = SHA256.HashData(File.ReadAllBytes(path));
            var vm = new EditorViewModel();
            vm.OpenDocument(path);
            vm.SelectTool(EditorToolKind.Select);
            vm.StartRecognition([1]);
            vm.ActiveRecognition.GetAwaiter().GetResult();
            var index = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            Console.WriteLine("INLINE read " + string.Join(" | ", index.Lines.Select(l => $"{l.Text} ({l.Confidence:F2}, {l.Bounds})")));
            var searchable = Path.Combine(temp.FullName, "searchable.pdf");
            TestAssert.True(vm.ExportSearchableAsync(searchable).GetAwaiter().GetResult(), vm.RecognitionMessage);
            var searchEditor = new EditorViewModel();
            searchEditor.OpenDocument(searchable);
            searchEditor.SelectTool(EditorToolKind.Select);
            var searchableIndex = searchEditor.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            var hidden = searchableIndex.Lines.First(l => l.Text.Contains("MIPS"));
            var pos = hidden.Text.IndexOf("MIPS", StringComparison.Ordinal);
            TestAssert.True(hidden.Atoms.All(a => a.Origin == TextOrigin.EmbeddedOcr));
            searchEditor.SelectTextAsync(1, hidden.Atoms[pos].Quad.Center, hidden.Atoms[pos+3].Quad.Center,
                searchableIndex.Space.Size).GetAwaiter().GetResult();
            TestAssert.Equal("MIPS", searchEditor.SelectedText);
            searchEditor.EditSelectedText();
            searchEditor.ActiveEditLoad.GetAwaiter().GetResult();
            TestAssert.True(searchEditor.IsScanDraft && !searchEditor.HasDraftChanges, searchEditor.RecognitionMessage);
            TestAssert.Equal(4, searchEditor.InitialLength);
            searchEditor.UpdateDraft(hidden.Text.Replace("MIPS", "RISC"), searchEditor.BoxDraft!.Style);
            TestAssert.True(searchEditor.ApplyEditAsync().GetAwaiter().GetResult(), searchEditor.RecognitionMessage);
            searchEditor.ContentPreview.GetAwaiter().GetResult();
            searchEditor.ActiveEditLoad.GetAwaiter().GetResult();
            searchEditor.FinishEditing();
            searchEditor.SaveDocument();
            searchEditor.OpenDocument(searchable);
            using (var pdf = new PdfDocument(new PdfReader(searchable)))
            {
                var raw = PdfPageAnalysis.Read(pdf.GetPage(1), default);
                var all = string.Concat(raw.Runs.Select(r => r.Text));
                Console.WriteLine("INLINE hidden after " + all);
                TestAssert.True(!all.Contains("MIPS") && all.Split("RISC").Length == 2 && all.Contains("CPU"),
                    "Stale or duplicated invisible text");
            }
            CopySample(searchable, "tiled-searchable");
            var row = index.Lines.First(l => l.Text.Contains("MIPS"));
            var offset = row.Text.IndexOf("MIPS", StringComparison.Ordinal);
            vm.SelectTextAsync(1, row.Atoms[offset].Quad.Center, row.Atoms[offset + 3].Quad.Center, index.Space.Size)
                .GetAwaiter().GetResult();
            TestAssert.Equal("MIPS", vm.SelectedText);
            vm.EditSelectedText();
            vm.ActiveEditLoad.GetAwaiter().GetResult();
            Console.WriteLine($"INLINE tiled blocks={vm.EditBlocks.Count} canEdit={vm.EditBlocks.Count(b => b.Editable)} place={vm.IsPlacingText} target={vm.HasEditTarget} {vm.RecognitionMessage}");
            TestAssert.True(vm.HasTextDraft && vm.IsScanDraft && !vm.IsPlacingText && !vm.HasDraftChanges);
            TestAssert.Equal(offset, vm.InitialCharacter);
            TestAssert.Equal(4, vm.InitialLength);
            TestAssert.True(vm.EditBlocks.Count(b => b.Kind == PdfBlockKind.Scan) == 1 &&
                !vm.EditBlocks.Any(b => b.Kind == PdfBlockKind.Picture), "Tiles exposed as separate pictures");
            TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult() && !vm.HasUnsavedChanges,
                "Opening an OCR line without typing should not change pixels");
            var heading = vm.EditBlocks.Single(b => b.IsRecognition && b.Bounds.Top < row.Bounds.Top);
            TestAssert.True(vm.SelectEditBlock(heading));
            vm.ActiveEditLoad.GetAwaiter().GetResult();
            TestAssert.True(vm.IsScanDraft && vm.BoxDraft!.Style.Foreground is { R: > 175, G: < 110, B: < 80 },
                "Heading color not retained: " + vm.RecognitionMessage);
            vm.CancelEditStep();
            TestAssert.True(!vm.HasUnsavedChanges);
            var current = vm.EditBlocks.Single(b => b.IsRecognition && b.Bounds == row.Bounds);
            TestAssert.True(vm.SelectEditBlock(current));
            vm.ActiveEditLoad.GetAwaiter().GetResult();
            TestAssert.True(vm.IsScanDraft, vm.RecognitionMessage);
            var replacement = row.Text.Replace("MIPS", "RISC");
            vm.UpdateDraft(replacement, vm.BoxDraft!.Style);
            TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
            void Wait()
            {
                vm.ContentPreview.GetAwaiter().GetResult();
                vm.ActiveEditLoad.GetAwaiter().GetResult();
            }
            Wait();
            TestAssert.True(vm.Studio.Boxes.Single().Text == replacement);
            TestAssert.True(hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))), "Preview modified disk");
            TestAssert.True(vm.Undo());
            Wait();
            TestAssert.True(vm.Studio.Boxes.Count == 0);
            var restoredIndex = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            TestAssert.True(restoredIndex.Lines.Count(l => l.Text.Contains("MIPS")) == 1 &&
                !restoredIndex.Lines.Any(l => l.Text.Contains("RISC")) && !vm.CanReadEditPage,
                "Undo should restore selectable OCR without rescanning");
            TestAssert.True(vm.Redo());
            Wait();
            TestAssert.True(vm.Studio.Boxes.Single().Text == replacement);
            var redoneIndex = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            TestAssert.True(redoneIndex.Lines.Count(l => l.Text.Contains("RISC")) == 1 &&
                !redoneIndex.Lines.Any(l => l.Text.Contains("MIPS")) && !vm.CanReadEditPage,
                "Redo should have one copy of the new line only");
            vm.FinishEditing();
            vm.SelectPage(2);
            var native = vm.ReadTextPageAsync(2).GetAwaiter().GetResult()!;
            var words = native.Lines.First(l => l.Text.Contains("CPU"));
            vm.SelectTextAsync(2, words.Atoms[^3].Quad.Center, words.Atoms[^1].Quad.Center, native.Space.Size).GetAwaiter().GetResult();
            TestAssert.Equal("CPU", vm.SelectedText);
            vm.EditSelectedText();
            Wait();
            TestAssert.True(vm.EditBlocks.All(b => b.Editable), "Common slide text was read-only");
            TestAssert.True(vm.HasTextDraft && vm.BoxDraft!.Text == "CPU and CPU");
            TestAssert.Equal(8, vm.InitialCharacter);
            TestAssert.Equal(3, vm.InitialLength);
            var title = vm.EditBlocks.Single(b => b.TextBox!.Text.Contains("Inline")).TextBox!;
            TestAssert.True(!title.StyleAt(0).Bold && title.StyleAt(7).Bold && !title.StyleAt(13).Bold, "Mixed styles");
            vm.UpdateDraft("CPU and GPU", vm.BoxDraft!.Style);
            TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
            Wait();
            vm.FinishEditing();
            TestAssert.True(hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))));
            static byte[][] Tiles(string file)
            {
                using var pdf = new PdfDocument(new PdfReader(file));
                var page = pdf.GetPage(1);
                return PdfPageAnalysis.Read(page, default).Images.Select(img =>
                    ((PdfStream)page.GetResources().GetResourceObject(PdfName.XObject, new PdfName(img.Name))).GetBytes()).ToArray();
            }
            var before = Tiles(path);
            vm.SaveDocument();
            var after = Tiles(path);
            TestAssert.Equal(21, before.Length);
            TestAssert.Equal(before.Length, after.Length);
            var changed = new List<int>();
            var region = row.Bounds;
            region.Inflate(4,4);
            for (var i = 0; i < before.Length; i++)
            {
                if (before[i].SequenceEqual(after[i])) continue;
                changed.Add(i);
                TestAssert.Equal(504 * 108 * 3, after[i].Length);
                for (var pixel = 0; pixel < 504*108; pixel++)
                {
                    if (before[i].AsSpan(pixel*3, 3).SequenceEqual(after[i].AsSpan(pixel*3, 3))) continue;
                    var pt = new Point((i%3)*252 + (pixel%504)*.5, (i/3)*54 + (pixel/504)*.5);
                    if (!region.Contains(pt)) throw new Exception($"Another part of the page changed {pt}");
                }
            }
            Console.WriteLine($"INLINE changed tiles {string.Join(",", changed)} of 21");
            TestAssert.True(changed.Count == 4, "Line straddles four tiles");
            CopySample(path, "tiled-after");
            vm.OpenDocument(path);
            var updated = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            var updatedNative = vm.ReadTextPageAsync(2).GetAwaiter().GetResult()!;
            Console.WriteLine("INLINE reopen " + string.Join(" | ", updated.Lines.Concat(updatedNative.Lines).Select(l => l.Text)));
            TestAssert.True(updated.Lines.Count(l => l.Text.Contains("RISC")) == 1 && !updated.Lines.Any(l => l.Text.Contains("MIPS")));
            TestAssert.True(updatedNative.Lines.Count(l => l.Text.Contains("CPU and GPU")) == 1 &&
                !updatedNative.Lines.Any(l => l.Text.Contains("CPU and CPU")));
            vm.EnterPdfEditing();
            Wait();
            var saved = vm.EditBlocks.Single(b => b.TextBox?.Text.Contains("RISC") == true);
            TestAssert.True(vm.SelectEditBlock(saved) && vm.HasTextDraft && !vm.HasDraftChanges);
            vm.UpdateDraft(replacement.Replace("RISC", "CODE"), vm.BoxDraft!.Style);
            TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(), vm.RecognitionMessage);
            Wait();
            vm.FinishEditing();
            vm.SaveDocument();
            vm.OpenDocument(path);
            var again = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
            TestAssert.True(again.Lines.Count(l => l.Text.Contains("CODE")) == 1 &&
                !again.Lines.Any(l => l.Text.Contains("RISC")), "A saved replacement must remain editable");
        }
        finally { temp.Delete(true); }
    }

    private static void CheckSearchGlyphs()
    {
        using var resource = typeof(EditorViewModel).Assembly.GetManifestResourceStream("InkboardSearch.ttf")!;
        using var fontData = new MemoryStream();
        resource.CopyTo(fontData);
        var font = PdfFontFactory.CreateFont(fontData.ToArray(), iText.IO.Font.PdfEncodings.IDENTITY_H);
        foreach (var c in "CPU周一體")
        {
            var bounds = font.GetGlyph(c).GetBbox();
            TestAssert.True(bounds is [0, -200, 1000, 800], "Invisible glyph has no selection bounds: " + c);
        }
    }

    private static void ReverseScan(string folder)
    {
        var path = Path.Combine(folder,"navy.pdf");
        StudioTextTests.CreateReverseLesson(path);
        var vm = new EditorViewModel();
        vm.OpenDocument(path);
        vm.SelectTool(EditorToolKind.Select);
        vm.EnterPdfEditing();
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        var page = vm.ReadTextPageAsync(1).GetAwaiter().GetResult()!;
        var title = page.Lines.FirstOrDefault(l => l.Text.Contains("Offline"));
        TestAssert.True(title != null, string.Join(" | ",page.Lines.Select(l=>l.Text)));
        var block = vm.EditBlocks.Single(b => b.IsRecognition && b.Bounds == title!.Bounds);
        TestAssert.True(vm.SelectEditBlock(block));
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        TestAssert.True(vm.HasTextDraft && vm.IsScanDraft && vm.BoxDraft!.Style.Foreground is { R: > 240, G: > 240, B: > 240 }, vm.RecognitionMessage);
        vm.UpdateDraft("Inline text editing", vm.BoxDraft!.Style);
        TestAssert.True(vm.ApplyEditAsync().GetAwaiter().GetResult(),vm.RecognitionMessage);
        vm.ContentPreview.GetAwaiter().GetResult();
        vm.ActiveEditLoad.GetAwaiter().GetResult();
        vm.FinishEditing();
        vm.SaveDocument();
        CopySample(path,"navy-after");
        using var pdf = new PdfDocument(new PdfReader(path));
        var first = pdf.GetPage(1);
        var all = PdfPageAnalysis.Read(first, default);
        TestAssert.True(all.Lines.Any(l=>l.Text == "Inline text editing"));
        var data = ((PdfStream)first.GetResources().GetResourceObject(PdfName.XObject,
            new PdfName(all.Images.Single().Name))).GetBytes();
        for (int i = 0; i < 1200 * 263; i++)
            if (data[i*3] != 23 || data[i*3+1] != 49 || data[i*3+2] != 82) throw new Exception("Inconsistent dark background");
        TestAssert.True(data.AsSpan(1200 * 263 * 3).Contains((byte)255), "Adjacent white text damaged");
        Console.WriteLine("INLINE reverse scan: white on navy background verified");
    }

    internal static void CopySample(string path, string name)
    {
        if (Environment.GetEnvironmentVariable("INKBOARD_TEST_SAMPLES") is not { Length: > 0 } samples) return;
        Directory.CreateDirectory(samples);
        File.Copy(path, Path.Combine(samples, name + ".pdf"), true);
    }
}
