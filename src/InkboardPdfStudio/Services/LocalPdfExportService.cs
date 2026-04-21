using System.IO;
using System.Windows.Ink;
using System.Windows.Media;
using InkboardPdfStudio.Models;
using iText.Kernel.Colors;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Extgstate;
using PdfPoint = iText.Kernel.Geom.Point;
using PdfRectangle = iText.Kernel.Geom.Rectangle;

namespace InkboardPdfStudio.Services;

public sealed class LocalPdfExportService
{
    public ExportResult ExportPdfWithInk(
        string sourcePdfPath,
        IReadOnlyDictionary<int, CanvasWorkspaceState> pageStates,
        string outputPdfPath)
    {
        if (!File.Exists(sourcePdfPath))
        {
            return new ExportResult
            {
                Success = false,
                Message = "The source PDF file does not exist."
            };
        }

        try
        {
            var sourceBytes = File.ReadAllBytes(sourcePdfPath);
            return ExportPdfWithInk(sourceBytes, pageStates, outputPdfPath);
        }
        catch (Exception exception)
        {
            return new ExportResult
            {
                Success = false,
                Message = exception.Message
            };
        }
    }

    public ExportResult ExportPdfWithInk(
        byte[] sourcePdfBytes,
        IReadOnlyDictionary<int, CanvasWorkspaceState> pageStates,
        string outputPdfPath)
    {
        try
        {
            var outputDirectory = Path.GetDirectoryName(outputPdfPath);
            if (!string.IsNullOrWhiteSpace(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }

            using var sourceStream = new MemoryStream(sourcePdfBytes, writable: false);
            using var pdfReader = new PdfReader(sourceStream);
            using var pdfWriter = new PdfWriter(outputPdfPath);
            using var pdfDocument = new PdfDocument(pdfReader, pdfWriter);

            foreach (var pair in pageStates)
            {
                if (pair.Key <= 0 || pair.Key > pdfDocument.GetNumberOfPages())
                {
                    continue;
                }

                var state = pair.Value;
                if (state.Ink.Count == 0 || state.SurfaceWidth <= 0 || state.SurfaceHeight <= 0)
                {
                    continue;
                }

                var page = pdfDocument.GetPage(pair.Key);
                var pageSize = page.GetPageSize();
                var canvas = new PdfCanvas(page.NewContentStreamAfter(), page.GetResources(), pdfDocument);

                DrawStrokeCollection(canvas, pageSize, state);
            }

            return new ExportResult
            {
                Success = true,
                OutputPath = outputPdfPath,
                Message = "The annotated PDF was written back to a real PDF document."
            };
        }
        catch (Exception exception)
        {
            return new ExportResult
            {
                Success = false,
                Message = exception.Message
            };
        }
    }

    private static void DrawStrokeCollection(PdfCanvas canvas, PdfRectangle pageSize, CanvasWorkspaceState state)
    {
        foreach (var stroke in state.Ink)
        {
            DrawStroke(canvas, pageSize, state.SurfaceWidth, state.SurfaceHeight, stroke);
        }
    }

    private static void DrawStroke(
        PdfCanvas canvas,
        PdfRectangle pageSize,
        double surfaceWidth,
        double surfaceHeight,
        Stroke stroke)
    {
        var points = stroke.StylusPoints;
        if (points.Count == 0)
        {
            return;
        }

        var drawingAttributes = stroke.DrawingAttributes;
        var color = drawingAttributes.Color;
        var opacity = Math.Clamp(color.A / 255f, 0.05f, 1f);
        var scaleX = (float)(pageSize.GetWidth() / surfaceWidth);
        var scaleY = (float)(pageSize.GetHeight() / surfaceHeight);
        var averageScale = (scaleX + scaleY) / 2f;

        canvas.SaveState();
        canvas.SetLineCapStyle(PdfCanvasConstants.LineCapStyle.ROUND);
        canvas.SetLineJoinStyle(PdfCanvasConstants.LineJoinStyle.ROUND);
        canvas.SetStrokeColor(new DeviceRgb(color.R, color.G, color.B));
        canvas.SetExtGState(new PdfExtGState().SetStrokeOpacity(opacity));

        if (points.Count == 1)
        {
            var point = ToPdfPoint(points[0], pageSize, scaleX, scaleY);
            var radius = (float)Math.Max(0.5, drawingAttributes.Width * averageScale * points[0].PressureFactor);
            canvas.Circle(point.GetX(), point.GetY(), radius);
            canvas.FillStroke();
            canvas.RestoreState();
            return;
        }

        for (var index = 1; index < points.Count; index++)
        {
            var previous = points[index - 1];
            var current = points[index];
            var previousPoint = ToPdfPoint(previous, pageSize, scaleX, scaleY);
            var currentPoint = ToPdfPoint(current, pageSize, scaleX, scaleY);
            var pressure = Math.Max(0.15, (previous.PressureFactor + current.PressureFactor) / 2.0);
            var width = (float)Math.Max(0.5, drawingAttributes.Width * averageScale * pressure);

            canvas.SetLineWidth(width);
            canvas.MoveTo(previousPoint.GetX(), previousPoint.GetY());
            canvas.LineTo(currentPoint.GetX(), currentPoint.GetY());
            canvas.Stroke();
        }

        canvas.RestoreState();
    }

    private static PdfPoint ToPdfPoint(System.Windows.Input.StylusPoint point, PdfRectangle pageSize, float scaleX, float scaleY)
    {
        return new PdfPoint((float)(point.X * scaleX), (float)(pageSize.GetHeight() - (point.Y * scaleY)));
    }
}
