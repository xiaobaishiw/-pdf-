using System.IO;
using System.Text.Json;
using InkboardPdfStudio.Services.Text;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Annot;
using iText.Kernel.Pdf.Extgstate;
using iText.Kernel.Pdf.Filespec;
using iText.Kernel.Pdf.Xobject;
using iText.Kernel.Colors;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Editor.Ink;
using PdfRectangle = iText.Kernel.Geom.Rectangle;

namespace InkboardPdfStudio.Services.Documents;

public sealed class PdfHandwritingPersistenceService : IHandwritingPersistenceService
{
    private const string HandwritingAttachmentName = "InkboardHandwriting.json";
    private static readonly PdfName HandwritingMimeType = new("application/json");

    public HandwritingDocumentState LoadEditableState(string pdfPath)
    {
        var fullPath = Path.GetFullPath(pdfPath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The selected PDF file does not exist.", fullPath);
        }

        using var reader = new PdfReader(fullPath);
        using var pdfDocument = new PdfDocument(reader);

        var payload = TryReadAssociatedPayload(pdfDocument);
        if (string.IsNullOrWhiteSpace(payload))
        {
            return new HandwritingDocumentState(fullPath, Array.Empty<HandwritingPageState>());
        }

        var restored = HandwritingDocumentStateSerializer.Deserialize(payload);
        return restored with { SourcePath = fullPath, PictureAssets=PdfPictureStore.Read(pdfDocument,restored) };
    }

    public void SaveEditableState(string pdfPath, HandwritingDocumentState state)
    {
        var fullPath = Path.GetFullPath(pdfPath);
        var snapshot = state with { SourcePath = fullPath };
        PdfFileTransaction.Write(fullPath,fullPath,
            path => WriteEditableState(fullPath,path,snapshot),
            pdf =>
            {
                var payload = TryReadAssociatedPayload(pdf) ?? throw new InvalidDataException("批注数据校验失败。");
                var stored = HandwritingDocumentStateSerializer.Deserialize(payload);
                if (stored.Pages.Count != snapshot.Pages.Count ||
                    (stored.TextStudio?.Marks.Count ?? 0) != (snapshot.TextStudio?.Marks.Count ?? 0) ||
                    (stored.TextStudio?.Boxes.Count ?? 0) != (snapshot.TextStudio?.Boxes.Count ?? 0))
                    throw new InvalidDataException("文字或批注数据不完整，已保留原文档。");
            }, revision:state.FileRevision);
    }

    public void MergeIntoPdf(string pdfPath, HandwritingDocumentState state)
    {
        var fullPath = Path.GetFullPath(pdfPath);
        PdfFileTransaction.Write(fullPath,fullPath,
            path => WriteMergedState(fullPath,path,state with { SourcePath = fullPath }),revision:state.FileRevision);
    }

    internal static int ExportSearchable(string sourcePath, string destinationPath, HandwritingDocumentState state,
        IReadOnlyDictionary<int,InkboardPdfStudio.Services.Text.TextLine[]> recognized, CancellationToken token)
    {
        if (string.Equals(Path.GetFullPath(sourcePath),Path.GetFullPath(destinationPath),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请为可搜索副本选择不同于原文件的名称。");
        var count = 0;
        PdfFileTransaction.Write(sourcePath,destinationPath,
            path => WriteEditableState(sourcePath,path,state with { SourcePath = Path.GetFullPath(destinationPath) },
                pdf => count = PdfSearchLayer.Append(pdf,recognized,token)),revision:state.FileRevision,token:token);
        return count;
    }

    private static PdfReader OpenSource(string path, HandwritingDocumentState state) =>
        state.EditedContent is { } pending
            ? new PdfReader(new MemoryStream(pending.GetAwaiter().GetResult(), writable:false))
            : new PdfReader(path);

    private static void WriteEditableState(string sourcePath, string destinationPath, HandwritingDocumentState state, Action<PdfDocument>? append = null)
    {
        using var reader = OpenSource(sourcePath,state);
        using var writer = new PdfWriter(destinationPath);
        using var pdfDocument = new PdfDocument(reader, writer);

        RemoveInkAnnotations(pdfDocument);
        var searchable=append is not null;
        PdfPictureStore.Update(pdfDocument,state,flatten:searchable);
        var retained = searchable ? state with
        {
            Images=[],
            TextStudio=state.TextStudio is { } studio ? studio with
            {
                Marks=studio.Marks.Select(m=>m with {PictureId=null,LocalPoints=null}).ToArray()
            } : null
        } : state;
        if (!searchable || retained.Pages.Any(p => p.Strokes.Count > 0 || !string.IsNullOrEmpty(p.SerializedInk)) ||
            retained.TextStudio?.HasContent == true || retained.Comments?.Count > 0 ||
            retained.Shapes?.Count > 0 || retained.Layers?.Count > 0)
            ReplaceAssociatedPayload(pdfDocument,retained);
        else
            RemoveAssociatedPayload(pdfDocument);
        AddInkAnnotations(pdfDocument, state);
        PdfMarkupWriter.Update(pdfDocument,state.TextStudio,flatten:false);
        append?.Invoke(pdfDocument);
    }

    private static void WriteMergedState(string sourcePath, string destinationPath, HandwritingDocumentState state)
    {
        using var reader = OpenSource(sourcePath,state);
        using var writer = new PdfWriter(destinationPath);
        using var pdfDocument = new PdfDocument(reader, writer);

        PdfPictureStore.Update(pdfDocument,state,flatten:true);
        PdfMarkupWriter.Update(pdfDocument,state.TextStudio,flatten:true);
        DrawHandwriting(pdfDocument, state);
        RemoveInkAnnotations(pdfDocument);
        RemoveAssociatedPayload(pdfDocument);
    }

    private static void AddInkAnnotations(PdfDocument pdfDocument, HandwritingDocumentState state)
    {
        foreach (var pageState in state.Pages)
        {
            if (pageState.PageNumber < 1 || pageState.PageNumber > pdfDocument.GetNumberOfPages())
            {
                continue;
            }

            var page = pdfDocument.GetPage(pageState.PageNumber);
            foreach (var stroke in pageState.Strokes)
            {
                var annotation = CreateInkAnnotation(pdfDocument, page, pageState, stroke);
                if (annotation is not null)
                {
                    page.AddAnnotation(annotation);
                }
            }
        }
    }

    private static PdfInkAnnotation? CreateInkAnnotation(PdfDocument pdfDocument, PdfPage page, HandwritingPageState pageState, HandwritingStroke stroke)
    {
        var projection = ProjectStroke(page, pageState, stroke, localCoordinates: true);
        if (projection is null)
        {
            return null;
        }

        var appearance = new PdfFormXObject(new PdfRectangle(
            0f,
            0f,
            projection.Bounds.GetWidth(),
            projection.Bounds.GetHeight()));
        var appearanceCanvas = new PdfCanvas(appearance, pdfDocument);
        DrawPressureStroke(appearanceCanvas, projection.LocalPoints, stroke, projection.BaseThickness);

        var inkCoordinates = new List<double>(projection.PagePoints.Count * 2);
        foreach (var point in projection.PagePoints)
        {
            inkCoordinates.Add(point.X);
            inkCoordinates.Add(point.Y);
        }

        var inkList = new PdfArray
        {
            new PdfArray(inkCoordinates.ToArray())
        };

        var annotation = new PdfInkAnnotation(projection.Bounds, inkList);
        annotation.GetPdfObject().Put(PdfMarkupWriter.Owner,PdfMarkupWriter.OwnerValue);
        annotation.SetName(new PdfString(PdfMarkupWriter.InkPrefix + Guid.NewGuid().ToString("N")));
        annotation.SetColor(new DeviceRgb(stroke.Color.R, stroke.Color.G, stroke.Color.B));
        // Let the appearance stream define the visible stroke width.
        annotation.SetBorder(new PdfArray(new[] { 0d, 0d, 0d }));
        annotation.SetFlag(PdfAnnotation.PRINT);
        annotation.SetNormalAppearance(appearance.GetPdfObject());

        return annotation;
    }

    private static void RemoveInkAnnotations(PdfDocument pdfDocument)
    {
        var payload = TryReadAssociatedPayload(pdfDocument);
        var old = payload is null ? null : HandwritingDocumentStateSerializer.Deserialize(payload);
        for (var number = 1; number <= pdfDocument.GetNumberOfPages(); number++)
        {
            var page = pdfDocument.GetPage(number);
            var oldPage = old?.Pages.FirstOrDefault(p => p.PageNumber == number);
            List<StrokeProjection>? legacy = null;
            foreach (var annotation in page.GetAnnotations().ToArray())
            {
                if (!PdfName.Ink.Equals(annotation.GetSubtype())) continue;
                if (PdfMarkupWriter.Owned(annotation,PdfMarkupWriter.InkPrefix))
                {
                    page.RemoveAnnotation(annotation);
                    continue;
                }
                // v0.2.2 did not mark its ink. Only migrate an unnamed, single
                // path with our appearance and an exact match to the saved stroke.
                var data = annotation.GetPdfObject();
                if (oldPage is null || annotation.GetName() is not null || !data.ContainsKey(PdfName.AP) ||
                    data.ContainsKey(PdfName.T) || data.ContainsKey(PdfName.Contents) ||
                    data.GetAsArray(PdfName.InkList) is not { } list || list.Size() != 1 ||
                    list.GetAsArray(0) is not { } coords) continue;
                legacy ??= oldPage.Strokes.Select(stroke => ProjectStroke(page,oldPage,stroke,true))
                    .OfType<StrokeProjection>().ToList();
                var index = legacy.FindIndex(item => coords.Size() == 2 * item.PagePoints.Count &&
                    item.PagePoints.Select((point,i) =>
                        Math.Abs(point.X - coords.GetAsNumber(i*2).DoubleValue()) < .0051 &&
                        Math.Abs(point.Y - coords.GetAsNumber(i*2+1).DoubleValue()) < .0051).All(match => match));
                if (index < 0) continue;
                legacy.RemoveAt(index);
                page.RemoveAnnotation(annotation);
            }
        }
    }

    private static void DrawHandwriting(PdfDocument pdfDocument, HandwritingDocumentState state)
    {
        var pageLayoutMetrics = BuildPageLayoutMetrics(state);

        foreach (var pageState in state.Pages)
        {
            if (pageState.PageNumber < 1 || pageState.PageNumber > pdfDocument.GetNumberOfPages())
            {
                continue;
            }

            var page = pdfDocument.GetPage(pageState.PageNumber);
            foreach (var stroke in pageState.Strokes)
            {
                DrawStroke(page, pageState, stroke);
            }
        }

        foreach (var shapeState in state.Shapes ?? Array.Empty<HandwritingShapeState>())
        {
            if (shapeState.PageNumber < 1 || shapeState.PageNumber > pdfDocument.GetNumberOfPages())
            {
                continue;
            }

            var page = pdfDocument.GetPage(shapeState.PageNumber);
            var pageLayout = pageLayoutMetrics.TryGetValue(shapeState.PageNumber, out var metrics)
                ? metrics
                : (LayoutWidth: page.GetPageSize().GetWidth(), LayoutHeight: page.GetPageSize().GetHeight());
            DrawShape(page, shapeState, pageLayout.LayoutWidth, pageLayout.LayoutHeight);
        }
    }

    private static void DrawStroke(PdfPage page, HandwritingPageState pageState, HandwritingStroke stroke)
    {
        var projection = ProjectStroke(page, pageState, stroke, localCoordinates: false);
        if (projection is null)
        {
            return;
        }

        var canvas = new PdfCanvas(page);
        DrawPressureStroke(canvas, projection.PagePoints, stroke, projection.BaseThickness);
    }

    private static void DrawShape(PdfPage page, HandwritingShapeState shape, double layoutWidth, double layoutHeight)
    {
        var canvas = new PdfCanvas(page);
        var scale = GetDisplayToPdfScale(page, layoutWidth, layoutHeight);
        canvas.SaveState();
        canvas.SetStrokeColor(new DeviceRgb(185, 67, 67));
        canvas.SetLineWidth(Math.Max(0.5f, (float)(2.0 * scale)));

        var mappedRectangle = MapDisplayRectangleToPdfRectangle(
            page,
            layoutWidth,
            layoutHeight,
            shape.X,
            shape.Y,
            Math.Max(2, shape.Width),
            Math.Max(2, shape.Height));

        canvas.Rectangle(
            (float)mappedRectangle.GetLeft(),
            (float)mappedRectangle.GetBottom(),
            (float)mappedRectangle.GetWidth(),
            (float)mappedRectangle.GetHeight());
        canvas.Stroke();
        canvas.RestoreState();
    }

    private static StrokeProjection? ProjectStroke(PdfPage page, HandwritingPageState pageState, HandwritingStroke stroke, bool localCoordinates)
    {
        if (stroke.Points.Count == 0)
        {
            return null;
        }

        var scale = GetDisplayToPdfScale(page, pageState.LayoutWidth, pageState.LayoutHeight);
        var projectedPoints = new List<ProjectedStrokePoint>(stroke.Points.Count);
        var hasBounds = false;
        double minX = 0;
        double minY = 0;
        double maxX = 0;
        double maxY = 0;

        foreach (var point in stroke.Points)
        {
            var mappedPoint = MapDisplayPointToPdfPoint(page, pageState.LayoutWidth, pageState.LayoutHeight, point.X, point.Y);
            var projectedPoint = new ProjectedStrokePoint(
                mappedPoint.X,
                mappedPoint.Y,
                Math.Clamp(point.Pressure, 0.0, 1.0));
            projectedPoints.Add(projectedPoint);

            if (!hasBounds)
            {
                minX = maxX = mappedPoint.X;
                minY = maxY = mappedPoint.Y;
                hasBounds = true;
                continue;
            }

            minX = Math.Min(minX, mappedPoint.X);
            minY = Math.Min(minY, mappedPoint.Y);
            maxX = Math.Max(maxX, mappedPoint.X);
            maxY = Math.Max(maxY, mappedPoint.Y);
        }

        if (!hasBounds)
        {
            return null;
        }

        var baseThickness = Math.Max(0.5, stroke.Thickness * scale);
        var padding = Math.Max(1.0, baseThickness * 1.25);
        var originX = minX - padding;
        var originY = minY - padding;
        var width = Math.Max(1.0, (maxX - minX) + padding * 2.0);
        var height = Math.Max(1.0, (maxY - minY) + padding * 2.0);
        var bounds = new PdfRectangle((float)originX, (float)originY, (float)width, (float)height);

        if (!localCoordinates)
        {
            return new StrokeProjection(projectedPoints, projectedPoints, bounds, baseThickness);
        }

        var localPoints = projectedPoints
            .Select(point => new ProjectedStrokePoint(point.X - originX, point.Y - originY, point.Pressure))
            .ToArray();

        return new StrokeProjection(projectedPoints, localPoints, bounds, baseThickness);
    }

    private static void DrawPressureStroke(PdfCanvas canvas, IReadOnlyList<ProjectedStrokePoint> points, HandwritingStroke stroke, double baseThickness)
    {
        if (points.Count == 0)
        {
            return;
        }

        var extGState = new PdfExtGState()
            .SetFillOpacity(Math.Clamp((float)stroke.Opacity, 0.05f, 1f))
            .SetStrokeOpacity(Math.Clamp((float)stroke.Opacity, 0.05f, 1f));

        var vectorSamples = BuildVectorStrokeSamples(points, stroke.SmoothLines, baseThickness, stroke.Tool == EditorToolKind.Highlighter);
        if (vectorSamples.Count == 0)
        {
            return;
        }

        canvas.SaveState();
        canvas.SetExtGState(extGState);
        canvas.SetFillColor(new DeviceRgb(stroke.Color.R, stroke.Color.G, stroke.Color.B));

        if (stroke.Tool == EditorToolKind.Highlighter)
        {
            var averageRadius = vectorSamples.Average(sample => sample.Radius);
            vectorSamples = vectorSamples
                .Select(sample => new VectorStrokeSample(sample.X, sample.Y, averageRadius))
                .ToList();
        }

        foreach (var sample in vectorSamples)
        {
            canvas.Circle((float)sample.X, (float)sample.Y, (float)sample.Radius);
        }

        canvas.Fill();

        canvas.RestoreState();
    }

    private static List<VectorStrokeSample> BuildVectorStrokeSamples(IReadOnlyList<ProjectedStrokePoint> points, bool smoothLines, double baseThickness, bool forceUniformWidth = false)
    {
        if (points.Count == 0)
        {
            return new List<VectorStrokeSample>();
        }

        if (points.Count == 1)
        {
            return new List<VectorStrokeSample>
            {
                CreateVectorStrokeSample(points[0].X, points[0].Y, points[0].Pressure, baseThickness, forceUniformWidth),
            };
        }

        if (!smoothLines)
        {
            return BuildLinearVectorStrokeSamples(points, baseThickness, forceUniformWidth);
        }

        var samples = new List<VectorStrokeSample>();
        var spacing = Math.Max(0.08, baseThickness * (smoothLines ? 0.10 : 0.16));

        for (var index = 0; index < points.Count - 1; index++)
        {
            var p0 = GetSplinePoint(points, index - 1);
            var p1 = points[index];
            var p2 = points[index + 1];
            var p3 = GetSplinePoint(points, index + 2);
            var segmentDistance = Distance(p1, p2);
            var segmentSamples = Math.Max(1, (int)Math.Ceiling(segmentDistance / spacing));

            for (var step = index == 0 ? 0 : 1; step <= segmentSamples; step++)
            {
                var t = step / (double)segmentSamples;
                var x = CatmullRom(p0.X, p1.X, p2.X, p3.X, t);
                var y = CatmullRom(p0.Y, p1.Y, p2.Y, p3.Y, t);
                var pressure = CatmullRom(p0.Pressure, p1.Pressure, p2.Pressure, p3.Pressure, t);
                AddDistinctSample(samples, CreateVectorStrokeSample(x, y, pressure, baseThickness, forceUniformWidth));
            }
        }

        AddDistinctSample(samples, CreateVectorStrokeSample(points[^1].X, points[^1].Y, points[^1].Pressure, baseThickness, forceUniformWidth));
        return samples;
    }

    private static List<VectorStrokeSample> BuildLinearVectorStrokeSamples(
        IReadOnlyList<ProjectedStrokePoint> points,
        double baseThickness,
        bool forceUniformWidth)
    {
        var samples = new List<VectorStrokeSample>();
        var spacing = Math.Max(0.08, baseThickness * 0.16);

        for (var index = 0; index < points.Count - 1; index++)
        {
            var start = points[index];
            var end = points[index + 1];
            var segmentDistance = Distance(start, end);
            var segmentSamples = Math.Max(1, (int)Math.Ceiling(segmentDistance / spacing));

            for (var step = index == 0 ? 0 : 1; step <= segmentSamples; step++)
            {
                var t = step / (double)segmentSamples;
                var x = start.X + ((end.X - start.X) * t);
                var y = start.Y + ((end.Y - start.Y) * t);
                var pressure = start.Pressure + ((end.Pressure - start.Pressure) * t);
                AddDistinctSample(samples, CreateVectorStrokeSample(x, y, pressure, baseThickness, forceUniformWidth));
            }
        }

        AddDistinctSample(samples, CreateVectorStrokeSample(points[^1].X, points[^1].Y, points[^1].Pressure, baseThickness, forceUniformWidth));
        return samples;
    }

    private static VectorStrokeSample CreateVectorStrokeSample(double x, double y, double pressure, double baseThickness, bool forceUniformWidth = false)
    {
        var widthFactor = forceUniformWidth ? 0.92 : PressureWidthFactor(pressure);
        var radius = Math.Max(0.06, (baseThickness * widthFactor) / 2.0);
        return new VectorStrokeSample(x, y, radius);
    }

    private static void AddDistinctSample(List<VectorStrokeSample> samples, VectorStrokeSample sample)
    {
        if (samples.Count == 0)
        {
            samples.Add(sample);
            return;
        }

        var last = samples[^1];
        if (Math.Abs(last.X - sample.X) < 0.001 && Math.Abs(last.Y - sample.Y) < 0.001 && Math.Abs(last.Radius - sample.Radius) < 0.001)
        {
            return;
        }

        samples.Add(sample);
    }



    private static ProjectedStrokePoint GetSplinePoint(IReadOnlyList<ProjectedStrokePoint> points, int index)
    {
        if (index < 0)
        {
            return points[0];
        }

        if (index >= points.Count)
        {
            return points[^1];
        }

        return points[index];
    }

    private static double Distance(ProjectedStrokePoint left, ProjectedStrokePoint right)
    {
        var deltaX = right.X - left.X;
        var deltaY = right.Y - left.Y;
        return Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY));
    }

    private static double CatmullRom(double p0, double p1, double p2, double p3, double t)
    {
        var t2 = t * t;
        var t3 = t2 * t;
        return 0.5 * (
            (2 * p1)
            + (-p0 + p2) * t
            + (2 * p0 - (5 * p1) + (4 * p2) - p3) * t2
            + (-p0 + (3 * p1) - (3 * p2) + p3) * t3);
    }

    private sealed record VectorStrokeSample(double X, double Y, double Radius);

    private static (double X, double Y) MapDisplayPointToPdfPoint(PdfPage page, double layoutWidth, double layoutHeight, double x, double y)
    {
        var pageSize = page.GetPageSize();
        var rotation = NormalizeRotation(page.GetRotation());
        var left = pageSize.GetLeft();
        var bottom = pageSize.GetBottom();
        var width = pageSize.GetWidth();
        var height = pageSize.GetHeight();
        if (layoutWidth <= 0 || layoutHeight <= 0)
        {
            return rotation switch
            {
                90 => (left + y, bottom + x),
                180 => (left + width - x, bottom + height - y),
                270 => (left + width - y, bottom + height - x),
                _ => (left + x, bottom + height - y),
            };
        }

        var safeLayoutWidth = Math.Max(0.0001, layoutWidth);
        var safeLayoutHeight = Math.Max(0.0001, layoutHeight);
        var normalizedX = x / safeLayoutWidth;
        var normalizedY = y / safeLayoutHeight;

        return rotation switch
        {
            90 => (left + (normalizedY * width), bottom + (normalizedX * height)),
            180 => (left + ((1.0 - normalizedX) * width), bottom + ((1.0 - normalizedY) * height)),
            270 => (left + ((1.0 - normalizedY) * width), bottom + ((1.0 - normalizedX) * height)),
            _ => (left + (normalizedX * width), bottom + ((1.0 - normalizedY) * height)),
        };
    }

    private static PdfRectangle MapDisplayRectangleToPdfRectangle(PdfPage page, double layoutWidth, double layoutHeight, double x, double y, double width, double height)
    {
        var corners = new[]
        {
            MapDisplayPointToPdfPoint(page, layoutWidth, layoutHeight, x, y),
            MapDisplayPointToPdfPoint(page, layoutWidth, layoutHeight, x + width, y),
            MapDisplayPointToPdfPoint(page, layoutWidth, layoutHeight, x, y + height),
            MapDisplayPointToPdfPoint(page, layoutWidth, layoutHeight, x + width, y + height),
        };

        var minX = corners.Min(point => point.X);
        var minY = corners.Min(point => point.Y);
        var maxX = corners.Max(point => point.X);
        var maxY = corners.Max(point => point.Y);

        return new PdfRectangle(
            (float)minX,
            (float)minY,
            (float)Math.Max(1.0, maxX - minX),
            (float)Math.Max(1.0, maxY - minY));
    }

    private static double GetDisplayToPdfScale(PdfPage page, double layoutWidth, double layoutHeight)
    {
        var pageSize = page.GetPageSize();
        var rotation = NormalizeRotation(page.GetRotation());
        if (layoutWidth <= 0 || layoutHeight <= 0)
        {
            return 1.0;
        }

        var safeLayoutWidth = Math.Max(0.0001, layoutWidth);
        var safeLayoutHeight = Math.Max(0.0001, layoutHeight);

        var widthScale = rotation is 90 or 270
            ? pageSize.GetHeight() / safeLayoutWidth
            : pageSize.GetWidth() / safeLayoutWidth;

        var heightScale = rotation is 90 or 270
            ? pageSize.GetWidth() / safeLayoutHeight
            : pageSize.GetHeight() / safeLayoutHeight;

        return Math.Max(0.0001, (widthScale + heightScale) / 2.0);
    }

    private static double PressureWidthFactor(double pressure)
    {
        var clamped = Math.Clamp(pressure, 0.0, 1.0);
        return 0.45 + (0.55 * clamped);
    }

    private static double Lerp(double start, double end, double t)
    {
        return start + ((end - start) * t);
    }

    private static double DistanceToSegment(double pointX, double pointY, double startX, double startY, double endX, double endY)
    {
        var segmentX = endX - startX;
        var segmentY = endY - startY;
        var segmentLengthSquared = (segmentX * segmentX) + (segmentY * segmentY);
        if (segmentLengthSquared <= double.Epsilon)
        {
            var deltaX = pointX - startX;
            var deltaY = pointY - startY;
            return Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY));
        }

        var projection = ((pointX - startX) * segmentX + (pointY - startY) * segmentY) / segmentLengthSquared;
        var clampedProjection = Math.Clamp(projection, 0.0, 1.0);
        var projectedX = startX + (segmentX * clampedProjection);
        var projectedY = startY + (segmentY * clampedProjection);
        var projectedDeltaX = pointX - projectedX;
        var projectedDeltaY = pointY - projectedY;
        return Math.Sqrt((projectedDeltaX * projectedDeltaX) + (projectedDeltaY * projectedDeltaY));
    }

    private static Dictionary<int, (double LayoutWidth, double LayoutHeight)> BuildPageLayoutMetrics(HandwritingDocumentState state)
    {
        var layouts = new Dictionary<int, (double LayoutWidth, double LayoutHeight)>();

        foreach (var pageState in state.Pages)
        {
            if (pageState.PageNumber < 1 || pageState.LayoutWidth <= 0 || pageState.LayoutHeight <= 0)
            {
                continue;
            }

            layouts[pageState.PageNumber] = (pageState.LayoutWidth, pageState.LayoutHeight);
        }

        return layouts;
    }

    private sealed record ProjectedStrokePoint(double X, double Y, double Pressure);

    private sealed record StrokeProjection(
        IReadOnlyList<ProjectedStrokePoint> PagePoints,
        IReadOnlyList<ProjectedStrokePoint> LocalPoints,
        PdfRectangle Bounds,
        double BaseThickness);

    private static int NormalizeRotation(int rotation)
    {
        var normalized = rotation % 360;
        return normalized < 0 ? normalized + 360 : normalized;
    }

    private static void ReplaceAssociatedPayload(PdfDocument pdfDocument, HandwritingDocumentState state)
    {
        RemoveAssociatedPayload(pdfDocument);

        // LoadEditableState restores the current location. Never carry local paths to recipients.
        static HandwritingDocumentState ForSharing(HandwritingDocumentState value) => value with
        {
            SourcePath = string.Empty,
            Layers = value.Layers?.Select(layer => layer with { Content = ForSharing(layer.Content) }).ToArray()
        };
        var payload = HandwritingDocumentStateSerializer.Serialize(ForSharing(state));
        var payloadBytes = System.Text.Encoding.UTF8.GetBytes(payload);
        var fileSpec = PdfFileSpec.CreateEmbeddedFileSpec(pdfDocument,payloadBytes,
            "Inkboard handwriting",HandwritingAttachmentName,HandwritingMimeType,null,PdfName.Data);
        ((PdfDictionary)fileSpec.GetPdfObject()).Put(PdfMarkupWriter.Owner,PdfMarkupWriter.OwnerValue);
        var names = pdfDocument.GetCatalog().GetNameTree(PdfName.EmbeddedFiles).GetNames();
        var name = HandwritingAttachmentName;
        if (names.ContainsKey(new PdfString(name))) name = $"Inkboard-{Guid.NewGuid():N}.json";
        pdfDocument.AddAssociatedFile(name,fileSpec);
    }

    private static bool IsInkboardPayload(PdfDictionary? spec)
    {
        if (spec is null) return false;
        if (PdfMarkupWriter.OwnerValue.Equals(spec.GetAsName(PdfMarkupWriter.Owner))) return true;
        if (spec.GetAsString(PdfName.F)?.ToUnicodeString() != "Inkboard handwriting" &&
            spec.GetAsString(PdfName.Desc)?.ToUnicodeString() != "Inkboard handwriting") return false;
        var bytes = PayloadStream(spec)?.GetBytes();
        if (bytes is null) return false;
        try
        {
            using var json = JsonDocument.Parse(bytes);
            return json.RootElement.ValueKind == JsonValueKind.Object &&
                   json.RootElement.TryGetProperty("SourcePath",out _) &&
                   json.RootElement.TryGetProperty("Pages",out var pages) && pages.ValueKind == JsonValueKind.Array;
        }
        catch (JsonException) { return false; }
    }

    private static PdfStream? PayloadStream(PdfDictionary spec) =>
        spec.GetAsDictionary(PdfName.EF)?.GetAsStream(PdfName.F) ??
        spec.GetAsDictionary(PdfName.EF)?.GetAsStream(PdfName.UF);

    private static void RemoveAssociatedPayload(PdfDocument pdfDocument)
    {
        var catalog = pdfDocument.GetCatalog();
        var associated = pdfDocument.GetAssociatedFiles();
        if (associated is not null)
        {
            for (var i=associated.Size()-1; i>=0; i--)
                if (IsInkboardPayload(associated.GetAsDictionary(i))) associated.Remove(i);
            if (associated.Size() == 0) catalog.GetPdfObject().Remove(PdfName.AF);
            else associated.SetModified();
        }
        var tree = catalog.GetNameTree(PdfName.EmbeddedFiles);
        foreach (var pair in tree.GetNames().ToArray())
        {
            var obj = pair.Value is PdfIndirectReference reference ? reference.GetRefersTo() : pair.Value;
            if (IsInkboardPayload(obj as PdfDictionary)) tree.RemoveEntry(pair.Key);
        }
    }

    private static string? TryReadAssociatedPayload(PdfDocument pdfDocument)
    {
        var files = pdfDocument.GetAssociatedFiles();
        if (files is null) return null;
        for (var i = files.Size()-1; i>=0; i--)
        {
            var spec = files.GetAsDictionary(i);
            if (!IsInkboardPayload(spec)) continue;
            var bytes = PayloadStream(spec)?.GetBytes();
            if (bytes is null) throw new InvalidDataException("Inkboard 批注数据不完整。");
            return System.Text.Encoding.UTF8.GetString(bytes);
        }
        return null;
    }
}
