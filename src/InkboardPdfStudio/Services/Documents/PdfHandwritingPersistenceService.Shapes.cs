using System.IO;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Colors;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Extgstate;
using iText.Kernel.Pdf.Xobject;
using Color = System.Windows.Media.Color;
using PdfRectangle = iText.Kernel.Geom.Rectangle;
using Size = System.Windows.Size;

namespace InkboardPdfStudio.Services.Documents;

public sealed partial class PdfHandwritingPersistenceService
{
    private static PdfRectangle ShapeBounds(PageCoordinates space, Size layout, HandwritingShapeState shape)
    {
        var bounds = new System.Windows.Rect(shape.X, shape.Y, shape.Width, shape.Height);
        var result = space.ToPdfBounds(space.FromView(bounds, layout));
        if (!float.IsFinite(result.GetLeft()) || !float.IsFinite(result.GetBottom()) ||
            !float.IsFinite(result.GetRight()) || !float.IsFinite(result.GetTop()) ||
            result.GetWidth() <= 0 || result.GetHeight() <= 0)
            throw new InvalidDataException("矩形位置无效，未保存。");
        return result;
    }

    private static double ShapeScale(PageCoordinates space, Size layout) =>
        (space.Size.Width / layout.Width + space.Size.Height / layout.Height) / 2;

    private static void WriteShapes(PdfDocument pdf, HandwritingDocumentState state, bool flatten)
    {
        if (state.Shapes is not { Count: > 0 }) return;
        var layouts = BuildPageLayoutMetrics(state);
        foreach (var group in state.Shapes.GroupBy(s => s.PageNumber))
        {
            // As with older ink payloads, never attach orphaned shapes
            // to another page. Editable saves retain their original data.
            if (group.Key < 1 || group.Key > pdf.GetNumberOfPages()) continue;
            var page = pdf.GetPage(group.Key);
            var space = PageCoordinates.FromPage(page);
            var layout = layouts.TryGetValue(group.Key, out var saved)
                ? new Size(saved.LayoutWidth, saved.LayoutHeight) : space.Size;
            var scale = ShapeScale(space, layout);
            PdfCanvas? merged = null;
            foreach (var shape in group)
            {
                if (shape.Width <= 0 || shape.Height <= 0) continue;
                var rect = ShapeBounds(space, layout, shape);
                if (flatten)
                {
                    PaintShape(merged ??= new PdfCanvas(page, true), rect, shape, scale);
                    continue;
                }
                var box = new PdfRectangle(0, 0, rect.GetWidth(), rect.GetHeight());
                var form = new PdfFormXObject(box);
                var border = PaintShape(new PdfCanvas(form, pdf), box, shape, scale);
                var square = new PdfSquareAnnotation(rect);
                square.GetPdfObject().Put(PdfMarkupWriter.Owner, PdfMarkupWriter.OwnerValue);
                square.SetName(new PdfString(PdfMarkupWriter.ShapePrefix + Guid.NewGuid().ToString("N")));
                square.SetTitle(new PdfString("Inkboard"));
                square.SetFlag(PdfAnnotation.PRINT);
                square.SetColor(LineColor(shape));
                square.GetPdfObject().Put(PdfName.Border, new PdfArray(new float[] { 0, 0, border }));
                // The two alpha values are already applied inside the form.
                // A second /CA on the annotation would dim the entire object.
                square.SetNormalAppearance(form.GetPdfObject());
                page.AddAnnotation(square);
            }
        }
    }

    private static Color ShapeLine(HandwritingShapeState shape) => shape.StrokeColor ?? Color.FromRgb(201, 74, 74);

    private static DeviceRgb LineColor(HandwritingShapeState shape)
    {
        var color = ShapeLine(shape);
        return new(color.R, color.G, color.B);
    }

    // WPF's Border paints inward. Use that same outer boundary for /Rect,
    // the local appearance, the flattened copy and the handout.
    private static float PaintShape(PdfCanvas canvas, PdfRectangle rect, HandwritingShapeState shape, double scale)
    {
        var width = rect.GetWidth();
        var height = rect.GetHeight();
        var preferred = shape.StrokeThickness > 0 ? Math.Clamp(shape.StrokeThickness, .5, 20) : 2;
        var border = (float)Math.Min(Math.Max(.01, preferred * scale), Math.Min(width, height) / 2);
        var line = ShapeLine(shape);
        var fill = shape.FillColor ?? Color.FromArgb(0x11, 0xC9, 0x4A, 0x4A);
        canvas.SaveState();
        canvas.SetExtGState(new PdfExtGState().SetStrokeOpacity(line.A / 255f).SetFillOpacity(fill.A / 255f));
        if (fill.A > 0 && width > border * 2 && height > border * 2)
        {
            canvas.SetFillColor(new DeviceRgb(fill.R, fill.G, fill.B));
            canvas.Rectangle(rect.GetLeft() + border, rect.GetBottom() + border,
                width - border * 2, height - border * 2).Fill();
        }
        if (line.A > 0)
        {
            canvas.SetStrokeColor(LineColor(shape));
            canvas.SetLineWidth(border);
            canvas.Rectangle(rect.GetLeft() + border / 2, rect.GetBottom() + border / 2,
                width - border, height - border).Stroke();
        }
        canvas.RestoreState();
        return border;
    }
}
