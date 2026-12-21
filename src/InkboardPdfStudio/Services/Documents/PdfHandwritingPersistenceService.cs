using System.IO;
using System.Security.Cryptography;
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

public sealed partial class PdfHandwritingPersistenceService : IHandwritingPersistenceService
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

        return RestoreState(fullPath,pdfDocument);
    }

    internal static HandwritingDocumentState ReadSnapshot(string path,byte[] bytes)
    {
        using var reader=PdfReaders.Open(bytes);
        using var pdf=new PdfDocument(reader);
        if(reader.IsEncrypted() || reader.HasRebuiltXref() || reader.HasFixedXref())
            throw new InvalidDataException("此版本无法完整还原。");
        return RestoreState(path,pdf);
    }

    private static HandwritingDocumentState RestoreState(string fullPath,PdfDocument pdfDocument)
    {
        var payload = TryReadAssociatedPayload(pdfDocument);
        if (payload is not { Length: > 0 })
        {
            return new HandwritingDocumentState(fullPath, Array.Empty<HandwritingPageState>());
        }

        var restored = HandwritingDocumentStateSerializer.Deserialize(payload);
        return restored with
        {
            SourcePath = fullPath,
            Pages = restored.SourcePath == string.Empty
                ? restored.Pages.Select(InkSnapshotCache.FreezeRestored).ToArray()
                : restored.Pages,
            PictureAssets = PdfPictureStore.Read(pdfDocument, restored)
        };
    }

    internal static void RecordOpened(PdfFileRevision revision, HandwritingDocumentState state)
    {
        if (state.Pages.All(InkSnapshotCache.IsCaptured) && state.Layers is not { Count: > 0 } &&
            CreateSavePoint(state, out _) is { } point)
            revision.Opened(point);
    }

    private static PdfFileRevision.SavePoint? CreateSavePoint(HandwritingDocumentState state, out byte[]? payload)
    {
        payload = null;
        if (state.Images?.Any(image => state.PictureAssets?.ContainsKey(image.ImageId) != true) == true) return null;
        // The tab can share immutable page snapshots. For other callers compare the complete
        // serialized payload, including every point. Never rely on dirty flags or stroke counts.
        var pages = state.Pages.All(InkSnapshotCache.IsCaptured) ? state.Pages.ToArray() : null;
        if (pages is null) payload = EncodePayload(state);
        var digest = SHA256.HashData(payload ?? EncodePayload(state with { Pages = [] }));
        // Native text and image operations can change the base PDF without changing any JSON.
        if (state.EditedContent is { } content)
            digest = [..digest, ..SHA256.HashData(content.GetAwaiter().GetResult())];
        return new(digest, pages, state.PictureAssets is not null &&
            state.Images is not { Count: > 0 } && state.Shapes is not { Count: > 0 } &&
            state.TextStudio?.Marks.Count is not > 0);
    }

    public void SaveEditableState(string pdfPath, HandwritingDocumentState state)
    {
        var fullPath = Path.GetFullPath(pdfPath);
        var snapshot = state with { SourcePath = fullPath };
        byte[]? payload = null;
        var savePoint = state.FileRevision is null ? null : CreateSavePoint(snapshot, out payload);
        if (TrySaveInkAdditions(fullPath, snapshot, savePoint)) return;
        PdfFileTransaction.Write(fullPath, fullPath,
            path =>
            {
                payload ??= EncodePayload(snapshot);
                if (snapshot.PendingWrite?.Get(snapshot, payload, snapshot.FileRevision?.Current.VerifiedPages ?? 0) is { } prepared)
                {
                    using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    prepared.WriteTo(output);
                }
                else WriteEditableState(fullPath, path, snapshot, payload: payload);
            },
            pdf =>
            {
                var written = TryReadAssociatedPayload(pdf);
                if (written is null || payload is null || !payload.AsSpan().SequenceEqual(written))
                    throw new InvalidDataException("文字或批注数据不完整，已保留原文档。");
            }, revision: state.FileRevision, savePoint: savePoint, layout:state.RestoredLayout, recording: state.VersionWrite, progress: state.Progress,
            unchanged: pdf =>
            {
                if (state.EditedContent is not null || state.FileRevision?.Current.Saved is not null) return false;
                var previous = TryReadAssociatedPayload(pdf);
                if (previous is null)
                    return snapshot.Pages.Count == 0 && snapshot.TextStudio?.HasContent != true &&
                        snapshot.Comments is not { Count: > 0 } && snapshot.Shapes is not { Count: > 0 } &&
                        snapshot.Images is not { Count: > 0 } && snapshot.Layers is not { Count: > 0 };
                return previous.AsSpan().SequenceEqual(payload ??= EncodePayload(snapshot));
            });
    }

    public void MergeIntoPdf(string pdfPath, HandwritingDocumentState state)
    {
        var fullPath = Path.GetFullPath(pdfPath);
        PdfFileTransaction.Write(fullPath,fullPath,
            path => WriteMergedState(fullPath,path,state with { SourcePath = fullPath }),revision:state.FileRevision, layout:state.RestoredLayout);
    }

    internal static void ExportCopy(string source, string destination, HandwritingDocumentState state,
        bool unchanged, CancellationToken token)
    {
        var output = ExportFile.CheckName(source, destination, ".pdf");
        // An untouched document can be copied byte for byte. An unsaved page
        // layout, drawing or inline edit must be rendered into the new file.
        var exact = unchanged && state.EditedContent == null && state.RestoredLayout == null &&
            state.FileRevision != null;
        byte[]? payload = null;
        var copy = state with { SourcePath = output };
        PdfFileTransaction.Write(source, output,
            path =>
            {
                token.ThrowIfCancellationRequested();
                if (exact)
                {
                    using (var input = File.OpenRead(source))
                    using (var file = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        input.CopyTo(file);
                    if (!state.FileRevision!.Current.Matches(path))
                        throw new InvalidDataException("副本与原文件不一致，已停止导出。");
                }
                else WriteEditableState(source, path, copy, payload: payload = EncodePayload(copy));
            },
            pdf =>
            {
                if (exact) return;
                var metadata = TryReadAssociatedPayload(pdf);
                if (metadata == null || payload == null || !payload.AsSpan().SequenceEqual(metadata))
                    throw new InvalidDataException("副本中的文字或批注数据不完整，已停止导出。");
            },
            revision: state.FileRevision, layout: state.RestoredLayout, token: token);
    }

    internal static int ExportSearchable(string sourcePath, string destinationPath, HandwritingDocumentState state,
        IReadOnlyDictionary<int,InkboardPdfStudio.Services.Text.TextLine[]> recognized, CancellationToken token)
    {
        if (string.Equals(Path.GetFullPath(sourcePath),Path.GetFullPath(destinationPath),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请为可搜索副本选择不同于原文件的名称。");
        var count = 0;
        var proof = new SearchLayerProof();
        var snapshot = state with { SourcePath = Path.GetFullPath(destinationPath) };
        byte[]? payload = null;
        PdfFileTransaction.Write(sourcePath, destinationPath, path =>
        {
            token.ThrowIfCancellationRequested();
            using var reader = OpenSource(sourcePath, snapshot);
            using var writer = new PdfWriter(path);
            using var pdf = new PdfDocument(reader, writer);
            payload = SearchablePayload(snapshot);
            // Compare all shared metadata, including every stroke point. If
            // identical, leave original appearances and annotation IDs alone.
            // An editor image must still be placed beneath its searchable text.
            var reuse = snapshot.Images is not { Count: > 0 } && snapshot.Shapes is not { Count: > 0 } &&
                snapshot.EditedContent == null &&
                snapshot.RestoredLayout == null && payload.AsSpan().SequenceEqual(TryReadAssociatedPayload(pdf)) &&
                !snapshot.Pages.Any(p => p.PageNumber < 1 || p.PageNumber > pdf.GetNumberOfPages() ||
                    NeedsInkUpdate(pdf.GetPage(p.PageNumber), p, p.Strokes.Count));
            token.ThrowIfCancellationRequested();
            if (!reuse) ApplyEditableState(pdf, snapshot, searchable: true, payload);
            token.ThrowIfCancellationRequested();
            count = PdfSearchLayer.Append(pdf, recognized, token, proof);
        }, pdf =>
        {
            if (!payload.AsSpan().SequenceEqual(TryReadAssociatedPayload(pdf)))
                throw new InvalidDataException("可搜索副本中的批注数据不完整，已保留目标文件。");
            proof.Verify(pdf, token);
        }, revision: state.FileRevision, token: token, layout: state.RestoredLayout);
        return count;
    }

    // Editor images become PDF page content in this copy. Keep highlights in
    // page space, without references to the now-merged editor objects.
    private static byte[]? SearchablePayload(HandwritingDocumentState state)
    {
        if (!state.Pages.Any(p => p.Strokes.Count > 0 || !string.IsNullOrEmpty(p.SerializedInk)) &&
            state.TextStudio?.HasContent != true && state.Comments is not { Count: > 0 } &&
            state.Shapes is not { Count: > 0 } && state.Layers is not { Count: > 0 }) return null;
        return EncodePayload(state with
        {
            Images = [],
            TextStudio = state.TextStudio is { } studio ? studio with
            {
                Marks = studio.Marks.Select(m => m with { PictureId = null, LocalPoints = null }).ToArray()
            } : null
        });
    }

    private static PdfReader OpenSource(string path, HandwritingDocumentState state) =>
        PdfReaders.Open(path, state.EditedContent?.GetAwaiter().GetResult() ?? state.FileRevision?.Current.Bytes);

    private static void WriteEditableState(string sourcePath, string destinationPath, HandwritingDocumentState state, byte[]? payload = null)
    {
        using var reader = OpenSource(sourcePath,state);
        using var writer = new PdfWriter(destinationPath);
        using var pdfDocument = new PdfDocument(reader, writer);
        ApplyEditableState(pdfDocument, state, searchable: false, payload);
    }

    internal static byte[] RecoveryBytes(HandwritingDocumentState state,byte[] input,int pages)
    {
        byte[] payload = EncodePayload(state);
        byte[] content;
        if (state.EditedContent is { IsCompletedSuccessfully: true } ready && ReferenceEquals(input, ready.Result) &&
            state.PendingWrite?.Get(state, payload, pages) is { } prepared)
            content = prepared.Copy();
        else
        {
            using var data = new MemoryStream();
            ComposeEdited(data, state, input, pages, payload);
            content = data.ToArray();
        }
        using var check=new PdfDocument(PdfReaders.Open(content));
        if(check.GetReader().HasRebuiltXref() || check.GetNumberOfPages()!=pages ||
            !payload.AsSpan().SequenceEqual(TryReadAssociatedPayload(check)))
            throw new InvalidDataException("暂存内容未通过校验。");
        return content;
    }

    private static void ApplyEditableState(PdfDocument pdfDocument, HandwritingDocumentState state, bool searchable, byte[]? payload)
    {
        PreserveDetachedAnnotations(pdfDocument);
        var retainedInk = RemoveInkAnnotations(pdfDocument, searchable ? null : state);
        var bare = !searchable && state.EditedContent is null &&
            state.FileRevision?.Current is { Written: true, Saved.NoStampsOrMarks: true };
        if (!bare || state.Images is { Count: > 0 })
            PdfPictureStore.Update(pdfDocument, state, flatten: searchable);
        if (!searchable || payload != null)
            ReplaceAssociatedPayload(pdfDocument, payload ?? EncodePayload(state));
        else
            RemoveAssociatedPayload(pdfDocument);
        AddInkAnnotations(pdfDocument, state, retainedInk);
        if (!bare || state.TextStudio?.Marks.Count > 0 || state.Shapes is { Count: > 0 })
        {
            PdfMarkupWriter.Update(pdfDocument, state.TextStudio, flatten: false);
            WriteShapes(pdfDocument, state, flatten: false);
        }
    }

    private static void WriteMergedState(string sourcePath, string destinationPath, HandwritingDocumentState state)
    {
        using var reader = OpenSource(sourcePath,state);
        using var writer = new PdfWriter(destinationPath);
        using var pdfDocument = new PdfDocument(reader, writer);

        PreserveDetachedAnnotations(pdfDocument);
        PdfPictureStore.Update(pdfDocument,state,flatten:true);
        PdfMarkupWriter.Update(pdfDocument,state.TextStudio,flatten:true);
        DrawHandwriting(pdfDocument, state);
        RemoveInkAnnotations(pdfDocument);
        RemoveAssociatedPayload(pdfDocument);
    }

    private static void AddInkAnnotations(PdfDocument pdfDocument, HandwritingDocumentState state,
        IReadOnlyDictionary<int, int> retainedInk)
    {
        foreach (var pageState in state.Pages)
        {
            if (pageState.PageNumber < 1 || pageState.PageNumber > pdfDocument.GetNumberOfPages())
            {
                continue;
            }

            var page = pdfDocument.GetPage(pageState.PageNumber);
            var start = retainedInk.GetValueOrDefault(pageState.PageNumber);
            if (start >= pageState.Strokes.Count) continue;
            var transform = new InkTransform(page, pageState);
            for (var index = start; index < pageState.Strokes.Count; index++)
            {
                var annotation = CreateInkAnnotation(pdfDocument, transform, pageState.Strokes[index]);
                if (annotation is not null)
                {
                    page.AddAnnotation(annotation);
                }
            }
        }
    }

    private static PdfInkAnnotation? CreateInkAnnotation(PdfDocument pdfDocument, in InkTransform transform, HandwritingStroke stroke)
    {
        var projection = ProjectStroke(transform, stroke, localCoordinates: true);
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
        PdfInkCompression.Pack(appearance.GetPdfObject());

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
        if (transform.ChangedSpace) annotation.GetPdfObject().Put(InkSpace, PdfName.CropBox);
        annotation.SetName(new PdfString(PdfMarkupWriter.InkPrefix + Guid.NewGuid().ToString("N")));
        annotation.SetColor(new DeviceRgb(stroke.Color.R, stroke.Color.G, stroke.Color.B));
        // Let the appearance stream define the visible stroke width.
        annotation.SetBorder(new PdfArray(new[] { 0d, 0d, 0d }));
        annotation.SetFlag(PdfAnnotation.PRINT);
        annotation.SetNormalAppearance(appearance.GetPdfObject());

        return annotation;
    }

    // Leave the unchanged prefix in its original drawing order. A page with stamps needs a
    // rebuild because updating the stamps before the remaining pen strokes changes their z-order.
    private static Dictionary<int, int> RemoveInkAnnotations(PdfDocument pdfDocument,
        HandwritingDocumentState? replacement = null)
    {
        // An edited-content buffer can predate the last Save. Only the verified file on
        // disk can use the previous save point and its exact immutable page identities.
        var known = replacement?.EditedContent is null && replacement?.FileRevision?.Current is { Written: true } version
            ? version.Saved?.Ink : null;
        var payload = known is null ? TryReadAssociatedPayload(pdfDocument) : null;
        var old = payload is null ? null : HandwritingDocumentStateSerializer.Deserialize(payload);
        var retained = new Dictionary<int, int>();
        var previous = (known ?? old?.Pages)?.ToDictionary(p => p.PageNumber);
        var next = replacement?.Pages.ToDictionary(p => p.PageNumber);
        var pictures = replacement?.Images?.Select(image => image.PageNumber).ToHashSet();
        for (var number = 1; number <= pdfDocument.GetNumberOfPages(); number++)
        {
            var oldPage = previous?.GetValueOrDefault(number);
            var nextPage = next?.GetValueOrDefault(number);
            if (known is not null && ReferenceEquals(oldPage, nextPage) && pictures?.Contains(number) != true)
            {
                if (oldPage is not null) retained.Add(number, oldPage.Strokes.Count);
                continue;
            }
            var page = pdfDocument.GetPage(number);
            var reuse = oldPage is not null && nextPage is not null && pictures?.Contains(number) != true &&
                oldPage.LayoutWidth == nextPage.LayoutWidth && oldPage.LayoutHeight == nextPage.LayoutHeight;
            var kept = 0;
            var transform = reuse ? new InkTransform(page, oldPage!) : default;
            HashSet<PdfDictionary>? legacy = null;
            foreach (var annotation in page.GetAnnotations())
            {
                if (!PdfName.Ink.Equals(annotation.GetSubtype())) continue;
                if (PdfMarkupWriter.Owned(annotation,PdfMarkupWriter.InkPrefix))
                {
                    // Later candidates must not fall back to pre-tag matching
                    // after the last tagged annotation has been removed.
                    legacy ??= [];
                    if (reuse && kept < oldPage!.Strokes.Count && kept < nextPage!.Strokes.Count &&
                        CanKeepInk(transform, annotation, oldPage.Strokes[kept], nextPage.Strokes[kept]))
                    {
                        kept++;
                        continue;
                    }
                    reuse = false;
                    page.RemoveAnnotation(annotation);
                    continue;
                }
                if (oldPage is null || LegacyPath(annotation.GetPdfObject()) is null ||
                    !(legacy ??= LegacyMembers(page, oldPage)).Contains(annotation.GetPdfObject())) continue;
                page.RemoveAnnotation(annotation);
            }
            if (kept > 0) retained.Add(number, kept);
        }
        return retained;
    }

    private static bool CanKeepInk(in InkTransform transform, PdfAnnotation annotation,
        HandwritingStroke before, HandwritingStroke after)
    {
        if (!SameInk(before, after) || before.Points.Count == 0) return false;
        var data = annotation.GetPdfObject();
        if (data.GetAsDictionary(PdfName.AP)?.GetAsStream(PdfName.N) is null ||
            data.GetAsArray(PdfName.InkList) is not { } list || list.Size() != 1 ||
            list.GetAsArray(0) is not { } coordinates || coordinates.Size() != 2 * before.Points.Count) return false;
        // The order of annotations, rotation and page boxes may have changed outside Inkboard.
        if (transform.ChangedSpace && !PdfName.CropBox.Equals(data.GetAsName(InkSpace))) return false;
        for (var i = 0; i < before.Points.Count; i++)
        {
            var point = before.Points[i];
            var mapped = transform.Map(point.X, point.Y);
            if (coordinates.GetAsNumber(2 * i) is not { } x || coordinates.GetAsNumber(2 * i + 1) is not { } y ||
                Math.Abs(mapped.X - x.DoubleValue()) > .0051 || Math.Abs(mapped.Y - y.DoubleValue()) > .0051)
                return false;
        }
        return true;
    }

    private static void DrawHandwriting(PdfDocument pdfDocument, HandwritingDocumentState state)
    {
        foreach (var pageState in state.Pages)
        {
            if (pageState.PageNumber < 1 || pageState.PageNumber > pdfDocument.GetNumberOfPages())
            {
                continue;
            }

            DrawPageStrokes(pdfDocument.GetPage(pageState.PageNumber), pageState, default);
        }

        WriteShapes(pdfDocument, state, flatten: true);
    }

    private static void DrawPageStrokes(PdfPage page, HandwritingPageState layout, CancellationToken token)
    {
        if (layout.Strokes.Count == 0) return;
        var transform = new InkTransform(page, layout);
        // Wrap the original streams only once. Their CTM and clipping path
        // must not leak into the live overlay when a document is merged.
        var canvas = new PdfCanvas(page, true);
        foreach (var stroke in layout.Strokes)
        {
            token.ThrowIfCancellationRequested();
            if (ProjectStroke(transform, stroke, localCoordinates: false) is { } projection)
                DrawPressureStroke(canvas, projection.PagePoints, stroke, projection.BaseThickness);
        }
    }

    private static StrokeProjection? ProjectStroke(in InkTransform transform, HandwritingStroke stroke, bool localCoordinates)
    {
        if (stroke.Points.Count == 0)
        {
            return null;
        }

        var scale = transform.Scale;
        var projectedPoints = new List<ProjectedStrokePoint>(stroke.Points.Count);
        var hasBounds = false;
        double minX = 0;
        double minY = 0;
        double maxX = 0;
        double maxY = 0;

        foreach (var point in stroke.Points)
        {
            var mappedPoint = transform.Map(point.X, point.Y);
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

        // IsHighlighter is translucent in WPF even for an opaque author color.
        // The PDF appearance must not paint over the underlying words. Keep
        // the authored opacity in the editable payload and normal pens intact.
        var highlighter = stroke.Tool == EditorToolKind.Highlighter;
        var opacity = Math.Clamp((float)stroke.Opacity, .05f, highlighter ? .5f : 1f);
        var extGState = new PdfExtGState().SetFillOpacity(opacity).SetStrokeOpacity(opacity);
        if (highlighter) extGState.SetBlendMode(PdfExtGState.BM_MULTIPLY);

        var color = new DeviceRgb(stroke.Color.R, stroke.Color.G, stroke.Color.B);
        canvas.SaveState();
        canvas.SetExtGState(extGState);
        var first = points[0];
        if (points.Count > 1 && (highlighter || points.All(p => p.Pressure == first.Pressure)) &&
            points.Any(p => p.X != first.X || p.Y != first.Y))
        {
            // Constant-width ink has an exact PDF representation. Convert the same uniform
            // Catmull-Rom spline to cubic Beziers instead of emitting hundreds of filled discs.
            var width = Math.Max(.12, baseThickness * (highlighter ? .92 : PressureWidthFactor(first.Pressure)));
            canvas.SetStrokeColor(color).SetLineWidth((float)width).SetLineCapStyle(1).SetLineJoinStyle(1);
            canvas.MoveTo(first.X, first.Y);
            for (var i = 1; i < points.Count; i++)
            {
                var start = points[i - 1];
                var end = points[i];
                if (!stroke.SmoothLines)
                {
                    canvas.LineTo(end.X, end.Y);
                    continue;
                }
                var previous = GetSplinePoint(points, i - 2);
                var next = GetSplinePoint(points, i + 1);
                canvas.CurveTo(start.X + (end.X - previous.X) / 6, start.Y + (end.Y - previous.Y) / 6,
                    end.X - (next.X - start.X) / 6, end.Y - (next.Y - start.Y) / 6, end.X, end.Y);
            }
            canvas.Stroke();
        }
        else
        {
            canvas.SetFillColor(color);
            foreach (var sample in BuildVectorStrokeSamples(points, stroke.SmoothLines, baseThickness, highlighter))
                canvas.Circle((float)sample.X, (float)sample.Y, (float)sample.Radius);
            canvas.Fill();
        }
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

    private readonly record struct VectorStrokeSample(double X, double Y, double Radius);

    private static readonly PdfName InkSpace = new("InkboardInkSpace");

    // The view uses the rotated intersection of CropBox and MediaBox. Only
    // old, anonymous ink is matched in the historical MediaBox coordinates.
    private readonly struct InkTransform
    {
        private readonly PageCoordinates _space;
        private readonly double _sx;
        private readonly double _sy;
        private readonly bool _legacyHalfTurn;
        internal bool ChangedSpace { get; }
        internal double Scale => (_sx + _sy) * .5;

        internal InkTransform(PdfPage page, HandwritingPageState layout, bool legacy = false)
        {
            var media = page.GetMediaBox();
            var current = PageCoordinates.FromPage(page);
            var rotation = ((page.GetRotation() % 360) + 360) % 360;
            ChangedSpace = rotation == 180 || current.X != media.GetLeft() || current.Y != media.GetBottom() ||
                current.Width != media.GetWidth() || current.Height != media.GetHeight();
            _space = legacy ? new PageCoordinates(media.GetLeft(), media.GetBottom(),
                media.GetWidth(), media.GetHeight(), rotation) : current;
            _legacyHalfTurn = legacy && rotation == 180;
            var sized = layout.LayoutWidth > 0 && layout.LayoutHeight > 0;
            _sx = sized ? _space.Size.Width / Math.Max(.0001, layout.LayoutWidth) : 1;
            _sy = sized ? _space.Size.Height / Math.Max(.0001, layout.LayoutHeight) : 1;
        }

        internal (double X, double Y) Map(double x, double y)
        {
            var point = _space.ToPdf(new(x * _sx, _legacyHalfTurn ? _space.Height - y * _sy : y * _sy));
            return (point.X, point.Y);
        }
    }

    // An additive save or a search-layer-only copy cannot repair an old
    // appearance. Use the ordinary writer once for those affected pages.
    private static bool NeedsInkUpdate(PdfPage page, HandwritingPageState layout, int existing)
    {
        if (existing <= 0 || !new InkTransform(page, layout).ChangedSpace) return false;
        var updated = 0;
        foreach (var annotation in page.GetAnnotations())
        {
            if (!PdfName.Ink.Equals(annotation.GetSubtype()) ||
                !PdfMarkupWriter.Owned(annotation, PdfMarkupWriter.InkPrefix)) continue;
            if (!PdfName.CropBox.Equals(annotation.GetPdfObject().GetAsName(InkSpace))) return true;
            updated++;
        }
        return updated != existing;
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

    private readonly record struct ProjectedStrokePoint(double X, double Y, double Pressure);

    private sealed record StrokeProjection(
        IReadOnlyList<ProjectedStrokePoint> PagePoints,
        IReadOnlyList<ProjectedStrokePoint> LocalPoints,
        PdfRectangle Bounds,
        double BaseThickness);

    private static byte[] EncodePayload(HandwritingDocumentState state)
    {
        // LoadEditableState restores the current location. Never carry local paths to recipients.
        static HandwritingDocumentState ForSharing(HandwritingDocumentState value) => value with
        {
            SourcePath = string.Empty,
            Layers = value.Layers?.Select(layer => layer with { Content = ForSharing(layer.Content) }).ToArray()
        };
        return HandwritingDocumentStateSerializer.SerializeUtf8(ForSharing(state));
    }

    private static void ReplaceAssociatedPayload(PdfDocument pdfDocument, byte[] payloadBytes)
    {
        RemoveAssociatedPayload(pdfDocument);
        var fileSpec = PdfFileSpec.CreateEmbeddedFileSpec(pdfDocument,payloadBytes,
            "Inkboard handwriting",HandwritingAttachmentName,HandwritingMimeType,null,PdfName.Data);
        var spec = (PdfDictionary)fileSpec.GetPdfObject();
        spec.Put(PdfMarkupWriter.Owner, PdfMarkupWriter.OwnerValue);
        PdfInkCompression.Pack(spec.GetAsDictionary(PdfName.EF)?.GetAsStream(PdfName.F), metadata: true);
        var names = pdfDocument.GetCatalog().GetNameTree(PdfName.EmbeddedFiles).GetNames();
        var name = HandwritingAttachmentName;
        if (names.ContainsKey(new PdfString(name))) name = $"Inkboard-{Guid.NewGuid():N}.json";
        pdfDocument.AddAssociatedFile(name,fileSpec);
    }

    private static bool IsInkboardPayload(PdfDictionary? spec)
    {
        if (spec is null) return false;
        if (PdfMarkupWriter.OwnerValue.Equals(spec.GetAsName(PdfMarkupWriter.Owner)))
        {
            // Some PDF processors retain an empty file specification or an
            // eight-byte Flate stream with zero decoded bytes. Neither owns
            // the visible annotations. Avoid inflating real handwriting
            // payloads on every display/selection probe.
            var stream = PayloadStream(spec);
            return stream != null && (stream.GetLength() > 64 || stream.GetBytes() is { Length: > 0 });
        }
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
        if (associated is null) return;
        // A name-tree entry can outlive the catalog association. Keep it
        // intact just like any other file the user did not attach here.
        var attached = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        for (var i = associated.Size() - 1; i >= 0; i--)
        {
            var spec = associated.GetAsDictionary(i);
            if (spec == null || !IsInkboardPayload(spec)) continue;
            attached.Add(spec);
            associated.Remove(i);
        }
        if (attached.Count == 0) return;
        if (associated.Size() == 0) catalog.GetPdfObject().Remove(PdfName.AF);
        else associated.SetModified();
        var tree = catalog.GetNameTree(PdfName.EmbeddedFiles);
        foreach (var pair in tree.GetNames().ToArray())
        {
            var obj = pair.Value is PdfIndirectReference reference ? reference.GetRefersTo() : pair.Value;
            if (obj is PdfDictionary spec && attached.Contains(spec)) tree.RemoveEntry(pair.Key);
        }
    }

    private static byte[]? TryReadAssociatedPayload(PdfDocument pdfDocument)
    {
        var files = pdfDocument.GetAssociatedFiles();
        if (files is null) return null;
        for (var i = files.Size()-1; i>=0; i--)
        {
            var spec = files.GetAsDictionary(i);
            if (!IsInkboardPayload(spec)) continue;
            var bytes = PayloadStream(spec)?.GetBytes();
            if (bytes is not { Length: > 0 }) throw new InvalidDataException("Inkboard 批注数据不完整。");
            return bytes;
        }
        return null;
    }
}
