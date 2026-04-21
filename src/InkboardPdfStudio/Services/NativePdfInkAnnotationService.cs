using System.IO;
using System.Text;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Models;
using iText.Kernel.Colors;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Annot;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Extgstate;
using MediaColor = System.Windows.Media.Color;
using PdfPoint = iText.Kernel.Geom.Point;
using PdfRectangle = iText.Kernel.Geom.Rectangle;

namespace InkboardPdfStudio.Services;

public sealed class NativePdfInkAnnotationService
{
    private const double PreviewScale = 2.0;
    private const ushort QuantizedCoordinateMax = ushort.MaxValue;
    private const byte QuantizedPressureMax = byte.MaxValue;
    private const byte PayloadVersionCompact = 3;
    private const byte PayloadVersionLegacy = 2;

    private static readonly PdfName InkboardLegacyMarkerKey = new("Inkboard");
    private static readonly PdfName InkboardPayloadKey = new("InkboardPayload");
    private static readonly PdfName InkboardOverlayContentKey = new("InkboardOverlayContent");

    public Dictionary<int, CanvasWorkspaceState> LoadPageStates(string pdfPath)
    {
        var pageStates = new Dictionary<int, CanvasWorkspaceState>();
        if (!File.Exists(pdfPath))
        {
            return pageStates;
        }

        var sourceBytes = File.ReadAllBytes(pdfPath);
        using var sourceStream = new MemoryStream(sourceBytes, writable: false);
        using var pdfReader = new PdfReader(sourceStream);
        using var pdfDocument = new PdfDocument(pdfReader);

        for (var pageNumber = 1; pageNumber <= pdfDocument.GetNumberOfPages(); pageNumber++)
        {
            var page = pdfDocument.GetPage(pageNumber);
            var payloadStream = page.GetPdfObject().GetAsStream(InkboardPayloadKey);
            var payloadState = TryLoadPayloadState(payloadStream);
            if (payloadState is not null)
            {
                if (payloadState.Ink.Count > 0)
                {
                    pageStates[pageNumber] = payloadState;
                }

                continue;
            }

            var pageSize = page.GetPageSize();
            var surfaceWidth = pageSize.GetWidth() * PreviewScale;
            var surfaceHeight = pageSize.GetHeight() * PreviewScale;
            var workspaceState = new CanvasWorkspaceState
            {
                SurfaceWidth = surfaceWidth,
                SurfaceHeight = surfaceHeight
            };

            foreach (var annotation in page.GetAnnotations())
            {
                if (!PdfName.Ink.Equals(annotation.GetSubtype()))
                {
                    continue;
                }

                if (!annotation.GetPdfObject().ContainsKey(InkboardLegacyMarkerKey))
                {
                    continue;
                }

                foreach (var stroke in TryCreateLegacyStrokes(annotation, pageSize, surfaceWidth, surfaceHeight))
                {
                    workspaceState.Ink.Add(stroke);
                }
            }

            if (workspaceState.Ink.Count > 0)
            {
                pageStates[pageNumber] = workspaceState;
            }
        }

        return pageStates;
    }

    public ExportResult SavePageStates(string sourcePdfPath, IReadOnlyDictionary<int, CanvasWorkspaceState> pageStates, string outputPdfPath)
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
            var outputDirectory = Path.GetDirectoryName(outputPdfPath);
            if (!string.IsNullOrWhiteSpace(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }

            var sourceBytes = File.ReadAllBytes(sourcePdfPath);
            using var sourceStream = new MemoryStream(sourceBytes, writable: false);
            using var pdfReader = new PdfReader(sourceStream);
            var writerProperties = new WriterProperties()
                .SetCompressionLevel(CompressionConstants.BEST_COMPRESSION)
                .SetFullCompressionMode(true);
            using var pdfWriter = new PdfWriter(outputPdfPath, writerProperties);
            using var pdfDocument = new PdfDocument(pdfReader, pdfWriter);

            for (var pageNumber = 1; pageNumber <= pdfDocument.GetNumberOfPages(); pageNumber++)
            {
                var page = pdfDocument.GetPage(pageNumber);
                RemoveManagedInkAnnotations(page);

                pageStates.TryGetValue(pageNumber, out var state);
                state ??= CreateEmptyState(page.GetPageSize());

                UpdatePageOverlay(page, pdfDocument, state);
                UpdatePagePayload(page, pdfDocument, state);
            }

            return new ExportResult
            {
                Success = true,
                OutputPath = outputPdfPath,
                Message = "The source PDF was updated with compact editable ink data and page overlay rendering."
            };
        }
        catch (Exception exception)
        {
            return new ExportResult
            {
                Success = false,
                Message = exception.ToString()
            };
        }
    }

    private static CanvasWorkspaceState CreateEmptyState(PdfRectangle pageSize)
    {
        return new CanvasWorkspaceState
        {
            SurfaceWidth = pageSize.GetWidth() * PreviewScale,
            SurfaceHeight = pageSize.GetHeight() * PreviewScale
        };
    }

    private static void RemoveManagedInkAnnotations(PdfPage page)
    {
        var annotations = page.GetAnnotations().ToList();
        foreach (var annotation in annotations)
        {
            if (!PdfName.Ink.Equals(annotation.GetSubtype()))
            {
                continue;
            }

            if (annotation.GetPdfObject().ContainsKey(InkboardLegacyMarkerKey))
            {
                page.RemoveAnnotation(annotation);
            }
        }
    }

    private static void UpdatePageOverlay(PdfPage page, PdfDocument pdfDocument, CanvasWorkspaceState state)
    {
        var overlayContentStream = page.GetPdfObject().GetAsStream(InkboardOverlayContentKey);
        if (state.Ink.Count == 0)
        {
            if (overlayContentStream is not null)
            {
                overlayContentStream.SetData(Array.Empty<byte>());
                overlayContentStream.SetCompressionLevel(CompressionConstants.BEST_COMPRESSION);
            }

            return;
        }

        if (overlayContentStream is null)
        {
            overlayContentStream = page.NewContentStreamAfter();
            overlayContentStream.MakeIndirect(pdfDocument);
            page.GetPdfObject().Put(InkboardOverlayContentKey, overlayContentStream);
        }

        overlayContentStream.SetData(Array.Empty<byte>());
        overlayContentStream.SetCompressionLevel(CompressionConstants.BEST_COMPRESSION);

        var canvas = new PdfCanvas(overlayContentStream, page.GetResources(), pdfDocument);
        var pageSize = page.GetPageSize();
        canvas.SaveState();
        foreach (var stroke in state.Ink)
        {
            DrawStrokeOnOverlay(canvas, stroke, pageSize, state.SurfaceWidth, state.SurfaceHeight);
        }

        canvas.RestoreState();
        canvas.Release();
    }

    private static void DrawStrokeOnOverlay(
        PdfCanvas canvas,
        Stroke stroke,
        PdfRectangle pageSize,
        double surfaceWidth,
        double surfaceHeight)
    {
        if (stroke.StylusPoints.Count == 0)
        {
            return;
        }

        var drawingAttributes = stroke.DrawingAttributes;
        var color = drawingAttributes.Color;
        var scaleX = (float)(pageSize.GetWidth() / surfaceWidth);
        var scaleY = (float)(pageSize.GetHeight() / surfaceHeight);
        var opacity = Math.Clamp(color.A / 255f, drawingAttributes.IsHighlighter ? 0.02f : 0.05f, 1f);
        var geometry = stroke.GetGeometry(drawingAttributes).GetFlattenedPathGeometry(0.2, ToleranceType.Absolute);

        canvas.SaveState();
        canvas.SetFillColor(new DeviceRgb(color.R, color.G, color.B));
        canvas.SetExtGState(new PdfExtGState().SetFillOpacity(opacity));
        WriteGeometryAsFilledPath(canvas, geometry, pageSize, scaleX, scaleY);
        canvas.Fill();

        canvas.RestoreState();
    }

    private static void UpdatePagePayload(PdfPage page, PdfDocument pdfDocument, CanvasWorkspaceState state)
    {
        var payloadStream = new PdfStream(CreatePayloadBytes(state));
        payloadStream.SetCompressionLevel(CompressionConstants.BEST_COMPRESSION);
        payloadStream.MakeIndirect(pdfDocument);
        page.GetPdfObject().Put(InkboardPayloadKey, payloadStream);
    }

    private static byte[] CreatePayloadBytes(CanvasWorkspaceState state)
    {
        using var memoryStream = new MemoryStream();
        using var writer = new BinaryWriter(memoryStream, Encoding.UTF8, leaveOpen: true);

        writer.Write(PayloadVersionCompact);
        writer.Write((float)state.SurfaceWidth);
        writer.Write((float)state.SurfaceHeight);
        writer.Write7BitEncodedInt(state.Ink.Count);

        foreach (var stroke in state.Ink)
        {
            WriteStrokePayload(writer, stroke, state.SurfaceWidth, state.SurfaceHeight);
        }

        writer.Flush();
        return memoryStream.ToArray();
    }

    private static void WriteStrokePayload(BinaryWriter writer, Stroke stroke, double surfaceWidth, double surfaceHeight)
    {
        var attributes = stroke.DrawingAttributes;
        var payloadPoints = SimplifyForPayload(stroke);
        writer.Write(attributes.Color.A << 24 |
                     attributes.Color.R << 16 |
                     attributes.Color.G << 8 |
                     attributes.Color.B);
        writer.Write((ushort)Math.Clamp(Math.Round(attributes.Width * 100d), 1, ushort.MaxValue));

        var flags = 0;
        if (attributes.IsHighlighter)
        {
            flags |= 0x1;
        }

        writer.Write((byte)flags);
        writer.Write7BitEncodedInt(payloadPoints.Count);

        if (payloadPoints.Count == 0)
        {
            return;
        }

        var firstPoint = payloadPoints[0];
        var previousX = QuantizeCoordinate(firstPoint.X, surfaceWidth);
        var previousY = QuantizeCoordinate(firstPoint.Y, surfaceHeight);
        var previousPressure = QuantizePressure(firstPoint.PressureFactor);

        writer.Write(previousX);
        writer.Write(previousY);
        writer.Write(previousPressure);

        for (var index = 1; index < payloadPoints.Count; index++)
        {
            var point = payloadPoints[index];
            var currentX = QuantizeCoordinate(point.X, surfaceWidth);
            var currentY = QuantizeCoordinate(point.Y, surfaceHeight);
            var currentPressure = QuantizePressure(point.PressureFactor);

            writer.Write7BitEncodedInt(ZigZagEncode(currentX - previousX));
            writer.Write7BitEncodedInt(ZigZagEncode(currentY - previousY));
            writer.Write7BitEncodedInt(ZigZagEncode(currentPressure - previousPressure));

            previousX = currentX;
            previousY = currentY;
            previousPressure = currentPressure;
        }
    }

    private static CanvasWorkspaceState? TryLoadPayloadState(PdfStream? payloadStream)
    {
        if (payloadStream is null)
        {
            return null;
        }

        var bytes = payloadStream.GetBytes(false);
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        try
        {
            using var memoryStream = new MemoryStream(bytes);
            using var reader = new BinaryReader(memoryStream, Encoding.UTF8, leaveOpen: false);

            var version = reader.ReadByte();
            return version switch
            {
                PayloadVersionCompact => ReadCompactPayloadState(reader),
                PayloadVersionLegacy => ReadLegacyPayloadState(reader),
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    private static CanvasWorkspaceState? ReadCompactPayloadState(BinaryReader reader)
    {
        var surfaceWidth = reader.ReadSingle();
        var surfaceHeight = reader.ReadSingle();
        var strokeCount = reader.Read7BitEncodedInt();

        var state = new CanvasWorkspaceState
        {
            SurfaceWidth = surfaceWidth,
            SurfaceHeight = surfaceHeight
        };

        for (var strokeIndex = 0; strokeIndex < strokeCount; strokeIndex++)
        {
            var argb = reader.ReadInt32();
            var widthHundredths = reader.ReadUInt16();
            var flags = reader.ReadByte();
            var pointCount = reader.Read7BitEncodedInt();
            var stylusPoints = new StylusPointCollection(pointCount);

            if (pointCount > 0)
            {
                var previousX = reader.ReadUInt16();
                var previousY = reader.ReadUInt16();
                var previousPressure = reader.ReadByte();
                stylusPoints.Add(new StylusPoint(
                    DequantizeCoordinate(previousX, surfaceWidth),
                    DequantizeCoordinate(previousY, surfaceHeight))
                {
                    PressureFactor = DequantizePressure(previousPressure)
                });

                for (var pointIndex = 1; pointIndex < pointCount; pointIndex++)
                {
                    previousX = (ushort)Math.Clamp(previousX + ZigZagDecode(reader.Read7BitEncodedInt()), 0, QuantizedCoordinateMax);
                    previousY = (ushort)Math.Clamp(previousY + ZigZagDecode(reader.Read7BitEncodedInt()), 0, QuantizedCoordinateMax);
                    previousPressure = (byte)Math.Clamp(previousPressure + ZigZagDecode(reader.Read7BitEncodedInt()), 0, QuantizedPressureMax);

                    stylusPoints.Add(new StylusPoint(
                        DequantizeCoordinate(previousX, surfaceWidth),
                        DequantizeCoordinate(previousY, surfaceHeight))
                    {
                        PressureFactor = DequantizePressure(previousPressure)
                    });
                }
            }

            state.Ink.Add(CreateStrokeFromPayload(argb, widthHundredths / 100d, flags, stylusPoints));
        }

        return state;
    }

    private static CanvasWorkspaceState? ReadLegacyPayloadState(BinaryReader reader)
    {
        var surfaceWidth = reader.ReadSingle();
        var surfaceHeight = reader.ReadSingle();
        var strokeCount = reader.ReadInt32();

        var state = new CanvasWorkspaceState
        {
            SurfaceWidth = surfaceWidth,
            SurfaceHeight = surfaceHeight
        };

        for (var strokeIndex = 0; strokeIndex < strokeCount; strokeIndex++)
        {
            var argb = reader.ReadInt32();
            var width = reader.ReadSingle();
            var flags = reader.ReadByte();
            var pointCount = reader.ReadInt32();
            var stylusPoints = new StylusPointCollection(pointCount);

            for (var pointIndex = 0; pointIndex < pointCount; pointIndex++)
            {
                var x = DequantizeCoordinate(reader.ReadUInt16(), surfaceWidth);
                var y = DequantizeCoordinate(reader.ReadUInt16(), surfaceHeight);
                var pressure = DequantizePressure(reader.ReadByte());
                stylusPoints.Add(new StylusPoint(x, y)
                {
                    PressureFactor = pressure
                });
            }

            state.Ink.Add(CreateStrokeFromPayload(argb, width, flags, stylusPoints));
        }

        return state;
    }

    private static Stroke CreateStrokeFromPayload(int argb, double width, byte flags, StylusPointCollection stylusPoints)
    {
        var drawingAttributes = new DrawingAttributes
        {
            Color = MediaColor.FromArgb(
                (byte)((argb >> 24) & 0xFF),
                (byte)((argb >> 16) & 0xFF),
                (byte)((argb >> 8) & 0xFF),
                (byte)(argb & 0xFF)),
            Width = width,
            Height = width,
            FitToCurve = true,
            IgnorePressure = false,
            IsHighlighter = (flags & 0x1) != 0
        };

        return new Stroke(stylusPoints, drawingAttributes);
    }

    private static List<Stroke> TryCreateLegacyStrokes(
        PdfAnnotation annotation,
        PdfRectangle pageSize,
        double surfaceWidth,
        double surfaceHeight)
    {
        var strokes = new List<Stroke>();
        var inkList = annotation.GetPdfObject().GetAsArray(PdfName.InkList);
        if (inkList is null || inkList.Size() == 0)
        {
            return strokes;
        }

        for (var strokeIndex = 0; strokeIndex < inkList.Size(); strokeIndex++)
        {
            var path = inkList.GetAsArray(strokeIndex);
            if (path is null || path.Size() < 2)
            {
                continue;
            }

            var stylusPoints = new StylusPointCollection();
            for (var index = 0; index + 1 < path.Size(); index += 2)
            {
                var xNumber = path.GetAsNumber(index);
                var yNumber = path.GetAsNumber(index + 1);
                if (xNumber is null || yNumber is null)
                {
                    continue;
                }

                var x = xNumber.FloatValue() / pageSize.GetWidth() * surfaceWidth;
                var y = (pageSize.GetHeight() - yNumber.FloatValue()) / pageSize.GetHeight() * surfaceHeight;
                stylusPoints.Add(new StylusPoint(x, y)
                {
                    PressureFactor = 0.5f
                });
            }

            if (stylusPoints.Count == 0)
            {
                continue;
            }

            var drawingAttributes = new DrawingAttributes
            {
                Color = ReadLegacyColor(annotation),
                Width = ReadLegacyThickness(annotation),
                Height = ReadLegacyThickness(annotation),
                FitToCurve = true,
                IgnorePressure = true
            };

            strokes.Add(new Stroke(stylusPoints, drawingAttributes));
        }

        return strokes;
    }

    private static MediaColor ReadLegacyColor(PdfAnnotation annotation)
    {
        var colorObject = annotation.GetColorObject();
        if (colorObject is null || colorObject.Size() < 3)
        {
            return Colors.Black;
        }

        var r = (byte)Math.Clamp(Math.Round(colorObject.GetAsNumber(0)?.DoubleValue() * 255 ?? 0), 0, 255);
        var g = (byte)Math.Clamp(Math.Round(colorObject.GetAsNumber(1)?.DoubleValue() * 255 ?? 0), 0, 255);
        var b = (byte)Math.Clamp(Math.Round(colorObject.GetAsNumber(2)?.DoubleValue() * 255 ?? 0), 0, 255);
        var alpha = (byte)Math.Clamp(Math.Round(annotation.GetStrokingOpacity() * 255), 1, 255);
        return MediaColor.FromArgb(alpha, r, g, b);
    }

    private static double ReadLegacyThickness(PdfAnnotation annotation)
    {
        var border = annotation.GetPdfObject().GetAsArray(PdfName.Border);
        if (border is not null && border.Size() >= 3)
        {
            var width = border.GetAsNumber(2)?.DoubleValue() ?? 1.0;
            return Math.Max(0.5, width * PreviewScale);
        }

        return 2.0;
    }

    private static void WriteGeometryAsFilledPath(
        PdfCanvas canvas,
        PathGeometry geometry,
        PdfRectangle pageSize,
        float scaleX,
        float scaleY)
    {
        foreach (var figure in geometry.Figures)
        {
            var startPoint = ToPdfPoint(figure.StartPoint, pageSize, scaleX, scaleY);
            canvas.MoveTo(startPoint.GetX(), startPoint.GetY());

            foreach (var segment in figure.Segments)
            {
                switch (segment)
                {
                    case PolyLineSegment polyLineSegment:
                        foreach (var point in polyLineSegment.Points)
                        {
                            var pdfPoint = ToPdfPoint(point, pageSize, scaleX, scaleY);
                            canvas.LineTo(pdfPoint.GetX(), pdfPoint.GetY());
                        }
                        break;
                    case LineSegment lineSegment:
                        var linePoint = ToPdfPoint(lineSegment.Point, pageSize, scaleX, scaleY);
                        canvas.LineTo(linePoint.GetX(), linePoint.GetY());
                        break;
                }
            }

            if (figure.IsClosed)
            {
                canvas.ClosePath();
            }
        }
    }

    private static List<StylusPoint> SimplifyForPayload(Stroke stroke)
    {
        var source = stroke.StylusPoints;
        if (source.Count == 0)
        {
            return [];
        }

        if (source.Count <= 3)
        {
            return source.Cast<StylusPoint>().ToList();
        }

        var points = new List<StylusPoint>(source.Count)
        {
            source[0]
        };

        var distanceThreshold = Math.Max(0.3, stroke.DrawingAttributes.Width * 0.16);
        var distanceThresholdSquared = distanceThreshold * distanceThreshold;
        var previousKept = source[0];

        for (var index = 1; index < source.Count - 1; index++)
        {
            var current = source[index];
            var dx = current.X - previousKept.X;
            var dy = current.Y - previousKept.Y;
            var pressureDelta = Math.Abs(current.PressureFactor - previousKept.PressureFactor);

            if ((dx * dx) + (dy * dy) >= distanceThresholdSquared || pressureDelta >= 0.035f)
            {
                points.Add(current);
                previousKept = current;
            }
        }

        points.Add(source[^1]);
        return points;
    }

    private static ushort QuantizeCoordinate(double value, double surfaceLength)
    {
        if (surfaceLength <= 0)
        {
            return 0;
        }

        var normalized = Math.Clamp(value / surfaceLength, 0.0, 1.0);
        return (ushort)Math.Round(normalized * QuantizedCoordinateMax, MidpointRounding.AwayFromZero);
    }

    private static double DequantizeCoordinate(ushort value, double surfaceLength)
    {
        if (surfaceLength <= 0)
        {
            return 0;
        }

        return value / (double)QuantizedCoordinateMax * surfaceLength;
    }

    private static byte QuantizePressure(float pressure)
    {
        var normalized = Math.Clamp(pressure, 0.02f, 1.0f);
        return (byte)Math.Round(normalized * QuantizedPressureMax, MidpointRounding.AwayFromZero);
    }

    private static float DequantizePressure(byte value)
    {
        return Math.Clamp(value / (float)QuantizedPressureMax, 0.02f, 1.0f);
    }

    private static int ZigZagEncode(int value)
    {
        return (value << 1) ^ (value >> 31);
    }

    private static int ZigZagDecode(int value)
    {
        return (value >> 1) ^ -(value & 1);
    }

    private static PdfPoint ToPdfPoint(
        StylusPoint point,
        PdfRectangle pageSize,
        float scaleX,
        float scaleY)
    {
        return new PdfPoint(
            (float)(point.X * scaleX),
            (float)(pageSize.GetHeight() - (point.Y * scaleY)));
    }

    private static PdfPoint ToPdfPoint(
        System.Windows.Point point,
        PdfRectangle pageSize,
        float scaleX,
        float scaleY)
    {
        return new PdfPoint(
            (float)(point.X * scaleX),
            (float)(pageSize.GetHeight() - (point.Y * scaleY)));
    }
}
