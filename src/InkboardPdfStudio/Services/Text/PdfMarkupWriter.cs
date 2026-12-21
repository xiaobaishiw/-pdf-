using InkboardPdfStudio.Editor.Ink;
using iText.Kernel.Colors;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Extgstate;
using iText.Kernel.Pdf.Xobject;

namespace InkboardPdfStudio.Services.Text;

internal static class PdfMarkupWriter
{
    internal static readonly PdfName Owner = new("InkboardOwner");
    internal static readonly PdfName OwnerValue = new("InkboardPdfStudio");
    internal const string MarkPrefix = "Inkboard:Text:";
    // Earlier builds already hide and replace appearances in this namespace.
    // Retain that compatibility when a document is opened with an older build.
    internal const string ShapePrefix = MarkPrefix + "Square:";
    internal const string InkPrefix = "Inkboard:Ink:";

    public static bool Owned(PdfAnnotation annotation, string prefix) =>
        OwnerValue.Equals(annotation.GetPdfObject().GetAsName(Owner)) &&
        annotation.GetName()?.ToUnicodeString().StartsWith(prefix, StringComparison.Ordinal) == true;

    internal static bool IsShape(PdfAnnotation annotation) =>
        PdfName.Square.Equals(annotation.GetSubtype()) && Owned(annotation, ShapePrefix);

    public static void Update(PdfDocument pdf, PdfStudioState? studio, bool flatten)
    {
        for (var p = 1; p <= pdf.GetNumberOfPages(); p++)
        {
            var page = pdf.GetPage(p);
            foreach (var annotation in page.GetAnnotations().Where(a => Owned(a, MarkPrefix)).ToArray())
                page.RemoveAnnotation(annotation);
        }

        if (studio is null) return;
        foreach (var mark in studio.Marks)
        {
            if (mark.PageNumber < 1 || mark.PageNumber > pdf.GetNumberOfPages() ||
                mark.Points.Length == 0 || mark.Points.Length % 8 != 0 || mark.Points.Any(d => !double.IsFinite(d)))
                throw new System.IO.InvalidDataException("文字标记的坐标无效，未保存。");
            var points = mark.Points;
            var page = pdf.GetPage(mark.PageNumber);
            if (flatten)
            {
                Draw(new PdfCanvas(page, true), mark, 0, 0);
                continue;
            }
            var xs = points.Where((_, i) => i % 2 == 0).ToArray();
            var ys = points.Where((_, i) => i % 2 == 1).ToArray();
            var x = xs.Min() - 2;
            var y = ys.Min() - 2;
            var rect = new Rectangle((float)x, (float)y, (float)(xs.Max() + 2 - x), (float)(ys.Max() + 2 - y));
            var data = Array.ConvertAll(points, p => (float)p);
            var annotation = mark.Kind switch
            {
                PdfTextMarkKind.Underline => PdfTextMarkupAnnotation.CreateUnderline(rect, data),
                PdfTextMarkKind.StrikeOut => PdfTextMarkupAnnotation.CreateStrikeout(rect, data),
                _ => PdfTextMarkupAnnotation.CreateHighLight(rect, data),
            };
            annotation.GetPdfObject().Put(Owner, OwnerValue);
            annotation.SetName(new PdfString(MarkPrefix + mark.Id));
            annotation.SetTitle(new PdfString("Inkboard"));
            annotation.SetColor(new DeviceRgb(mark.Color.R, mark.Color.G, mark.Color.B));
            annotation.SetFlag(PdfAnnotation.PRINT);
            var form = new PdfFormXObject(new Rectangle(0, 0, rect.GetWidth(), rect.GetHeight()));
            Draw(new PdfCanvas(form, pdf), mark, x, y);
            annotation.SetNormalAppearance(form.GetPdfObject());
            page.AddAnnotation(annotation);
        }
    }

    private static void Draw(PdfCanvas canvas, PdfTextMark mark, double x, double y)
    {
        var color = new DeviceRgb(mark.Color.R, mark.Color.G, mark.Color.B);
        var p = mark.Points;
        canvas.SaveState();
        canvas.SetFillColor(color);
        canvas.SetStrokeColor(color);
        if (mark.Kind == PdfTextMarkKind.Highlight)
            canvas.SetExtGState(new PdfExtGState().SetFillOpacity(mark.Color.A / 255f).SetBlendMode(PdfExtGState.BM_MULTIPLY));
        for (var i = 0; i < p.Length; i += 8)
        {
            if (mark.Kind == PdfTextMarkKind.Highlight)
                canvas.MoveTo(p[i] - x, p[i + 1] - y).LineTo(p[i + 2] - x, p[i + 3] - y)
                    .LineTo(p[i + 6] - x, p[i + 7] - y).LineTo(p[i + 4] - x, p[i + 5] - y).ClosePath().Fill();
            else
            {
                var offset = mark.Kind == PdfTextMarkKind.Underline ? .94 : .52;
                double At(int j) => p[i + j] * (1 - offset) + p[i + j + 4] * offset;
                var lineHeight = Math.Sqrt(Math.Pow(p[i] - p[i + 4], 2) + Math.Pow(p[i + 1] - p[i + 5], 2));
                canvas.SetLineWidth((float)Math.Clamp(lineHeight * .065, .45, 3));
                canvas.MoveTo(At(0) - x, At(1) - y).LineTo(At(2) - x, At(3) - y).Stroke();
            }
        }
        canvas.RestoreState();
    }
}
