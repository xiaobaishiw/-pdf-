using System.IO;
using System.Security.Cryptography;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using iText.IO.Image;
using iText.Kernel.Colors;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Xobject;

namespace InkboardPdfStudio.Services.Documents;

internal sealed partial class RecallWorkbook
{
    private readonly PdfEditFonts _fonts = new();
    private static readonly DeviceRgb Blue = new(30, 84, 179);
    private static readonly DeviceRgb Green = new(18, 107, 89);
    private static readonly DeviceRgb Ink = new(35, 54, 82);
    private static readonly DeviceRgb White = new(255, 255, 255);

    private Stamp Paint(PdfPage page, Layout layout, byte[] png, PdfIndirectReference? target,
        int index, int count, bool practice)
    {
        var number = layout.Source.Number;
        var to = target == null ? 0 : index + 1 + (practice ? count : 0);
        var heading = practice ? "遮字练习" : "对照原文";
        var action = practice ? "核对答案" : "返回练习";
        var label = target == null ? string.Empty : $"{action} · 第 {to} 页";
        var meta = $"{index + 1} / {count}     原第 {number} 页   ·   {layout.Entries} 条";
        var color = practice ? Blue : Green;
        var canvas = new PdfCanvas(page);
        var image = new PdfImageXObject(ImageDataFactory.Create(png));
        canvas.AddXObjectFittedIntoRectangle(image, layout.Body);
        var imageData = image.GetPdfObject();
        // The original and the copy come from the same opaque PDFium RGB
        // raster. A second PNG round-trip through Skia may add a gAMA chunk
        // to just the masked copy. Do not let that recolor the whole page.
        if (!PdfName.FlateDecode.Equals(imageData.GetAsName(PdfName.Filter)) ||
            imageData.GetAsNumber(PdfName.BitsPerComponent)?.IntValue() != 8 ||
            !(PdfName.DeviceRGB.Equals(imageData.GetAsName(PdfName.ColorSpace)) ||
              PdfName.CalRGB.Equals(imageData.GetAsArray(PdfName.ColorSpace)?.GetAsName(0)))) throw Invalid();
        imageData.Put(PdfName.ColorSpace, PdfName.DeviceRGB);
        var imageHash = SHA256.HashData(imageData.GetBytes(false));
        var w = imageData.GetAsNumber(PdfName.Width).IntValue();
        var h = imageData.GetAsNumber(PdfName.Height).IntValue();
        image.Flush();

        var top = layout.Height;
        var button = layout.Button;
        canvas.SetFillColor(practice ? new DeviceRgb(240, 245, 255) : new DeviceRgb(238, 248, 244))
            .Rectangle(0, top - 50, layout.Width, 50).Fill()
            .SetFillColor(color).RoundRectangle(17, top - 33, 4, 16, 2).Fill();
        Text(heading, 29, top - 30, 14, color, 62, true);
        Text(meta, 103, top - 29, 11, Ink, button[0] - 116);
        if (target == null)
        {
            Text("日期", button[0] + 8, top - 29, 11, Ink, 28);
            canvas.SetStrokeColor(new DeviceRgb(115, 145, 186)).SetLineWidth(.65f)
                .MoveTo(button[0] + 40, top - 32).LineTo(button[2] - 6, top - 32).Stroke();
        }
        else
        {
            canvas.SetFillColor(color).RoundRectangle(button[0], button[1], 124, 30, 6).Fill();
            Text($"{action}  第 {to} 页", button[0] + 12, top - 29, 11, White, 88, true);
            var arrow = button[2] - 16;
            canvas.SetStrokeColor(White).SetLineWidth(1.4f).MoveTo(arrow - 2, top - 21)
                .LineTo(arrow + 2, top - 25).LineTo(arrow - 2, top - 29).Stroke();
        }
        if (layout.Ruled)
        {
            // Deliberately ordinary printed rules and boxes. Pen annotations
            // belong to the new PDF. No form fields or additional link targets.
            var baseline = (float)Math.Floor(layout.Body.GetY()) - 35;
            var title = practice ? "作答区" : "订正与笔记";
            canvas.SetFillColor(color).Circle(28, baseline + 4, 2.5f).Fill();
            Text(title, 38, baseline, 11, color, 104, true);
            if (!practice)
            {
                canvas.SetStrokeColor(Green).SetLineWidth(.9f)
                    .Rectangle(432, baseline, 10, 10).Rectangle(504, baseline, 10, 10).Stroke();
                Text("再看", 448, baseline + 1, 10, Ink, 47);
                Text("记住了", 520, baseline + 1, 10, Ink, 51);
            }
            var rows = (int)Math.Floor((baseline - 27) / 29);
            if (rows < 4) throw Invalid();
            var spacing = (baseline - 27) / rows;
            canvas.SetStrokeColor(new DeviceRgb(176, 190, 211)).SetLineWidth(.55f);
            for (var line = 1; line <= rows; line++)
            {
                var y = baseline - line * spacing;
                canvas.MoveTo(24, y).LineTo(layout.Width - 24, y);
            }
            canvas.Stroke();
        }
        var owner = page.GetPdfObject();
        if (owner.ContainsKey(PdfName.Annots)) throw Invalid();
        if (target != null)
        {
            owner.Put(PdfName.Annots, new PdfArray());
            GeneratedPageLink.Add(page.GetDocument(), owner, target, button, label);
        }
        var paint = SHA256.HashData(page.GetContentBytes());
        page.Flush();
        return new(layout, to, label, paint, imageHash, w, h);

        void Text(string value, float x, float y, float size, DeviceRgb ink, float width, bool bold = false)
        {
            var style = PdfTextStyle.Default with
                { Family = PdfEditFonts.Available.FirstOrDefault() ?? PdfTextStyle.Default.Family, Bold = bold };
            var font = _fonts.Resolve(style, value).Font;
            size *= Math.Min(1, width / font.GetWidth(value, size));
            canvas.BeginText().SetFillColor(ink).SetFontAndSize(font, size).MoveText(x, y).ShowText(value).EndText();
        }
    }

    private static InvalidDataException Invalid() => new("练习页、原文或页内跳转未通过检查，未覆盖目标。");

    private static void Verify(string path, Stamp[] stamps, CancellationToken token)
    {
        using var reader = new PdfReader(path);
        using var pdf = new PdfDocument(reader);
        var catalog = pdf.GetCatalog().GetPdfObject();
        if (reader.HasRebuiltXref() || reader.IsEncrypted() || pdf.GetNumberOfPages() != stamps.Length ||
            catalog.ContainsKey(PdfName.AF) || catalog.ContainsKey(PdfName.AcroForm) || catalog.ContainsKey(PdfName.Names) ||
            catalog.ContainsKey(PdfName.OpenAction) || catalog.ContainsKey(PdfName.AA)) throw Invalid();
        for (var i = 0; i < stamps.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var expected = stamps[i];
            var sheet = expected.Layout;
            var page = pdf.GetPage(i + 1);
            var owner = page.GetPdfObject();
            var size = page.GetPageSize();
            if (page.GetRotation() != 0 || size.GetWidth() != sheet.Width || size.GetHeight() != sheet.Height ||
                size.GetX() != 0 || size.GetY() != 0 || owner.ContainsKey(PdfName.CropBox) ||
                owner.ContainsKey(PdfName.AA) || owner.ContainsKey(PdfName.AF) || owner.ContainsKey(PdfName.UserUnit) ||
                (expected.To == 0 ? owner.ContainsKey(PdfName.Annots) :
                    owner.GetAsArray(PdfName.Annots) is not { } links || links.Size() != 1 ||
                    !GeneratedPageLink.Valid(links.GetAsDictionary(0), owner,
                        pdf.GetPage(expected.To).GetPdfObject().GetIndirectReference(), sheet.Button, expected.Label)) ||
                !SHA256.HashData(page.GetContentBytes()).AsSpan().SequenceEqual(expected.Paint) ||
                page.GetResources().GetResource(PdfName.XObject) is not { } objects || objects.Size() != 1 ||
                objects.GetAsStream(objects.KeySet().Single()) is not { } image ||
                !PdfName.Image.Equals(image.GetAsName(PdfName.Subtype)) || image.ContainsKey(PdfName.SMask) ||
                !PdfName.DeviceRGB.Equals(image.GetAsName(PdfName.ColorSpace)) ||
                image.GetAsNumber(PdfName.BitsPerComponent)?.IntValue() != 8 ||
                image.ContainsKey(PdfName.Mask) || !PdfName.FlateDecode.Equals(image.GetAsName(PdfName.Filter)) ||
                image.GetAsNumber(PdfName.Width)?.IntValue() != expected.W || image.GetAsNumber(PdfName.Height)?.IntValue() != expected.H ||
                !SHA256.HashData(image.GetBytes(false)).AsSpan().SequenceEqual(expected.Image)) throw Invalid();
        }
    }
}
