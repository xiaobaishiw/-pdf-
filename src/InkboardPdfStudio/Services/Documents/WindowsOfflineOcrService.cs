using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Tesseract;
using WpfRect = System.Windows.Rect;

namespace InkboardPdfStudio.Services.Documents;

public sealed class WindowsOfflineOcrService : IPdfOfflineOcrService
{
    private static readonly string[] LanguageCandidates = ["eng+chi_sim", "eng", "chi_sim"];

    public Task<PdfTextSelectionResult> RecognizeAsync(ImageSource pageImage, WpfRect selectionBounds, Size displaySize, CancellationToken cancellationToken = default)
    {
        if (pageImage is not BitmapSource bitmapSource || displaySize.Width <= 0 || displaySize.Height <= 0)
        {
            return Task.FromResult(PdfTextSelectionResult.Empty);
        }

        var normalizedSelection = NormalizeSelection(selectionBounds, displaySize);
        if (normalizedSelection.Width <= 0 || normalizedSelection.Height <= 0)
        {
            return Task.FromResult(PdfTextSelectionResult.Empty);
        }

        var cropped = CreateCrop(bitmapSource, normalizedSelection, displaySize);
        if (cropped is null)
        {
            return Task.FromResult(PdfTextSelectionResult.Empty);
        }

        return Task.Run(() => RecognizeCore(cropped, normalizedSelection, cancellationToken), cancellationToken);
    }

    private static PdfTextSelectionResult RecognizeCore(BitmapSource croppedImage, WpfRect selectionBounds, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var engine = CreateEngine();
        if (engine is null)
        {
            return PdfTextSelectionResult.Empty;
        }

        using var pix = CreatePix(croppedImage);
        using var page = engine.Process(pix, PageSegMode.SparseText);

        cancellationToken.ThrowIfCancellationRequested();

        var text = page.GetText()?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return PdfTextSelectionResult.Empty;
        }

        var highlightBounds = BuildHighlightBounds(page, selectionBounds, croppedImage.PixelWidth, croppedImage.PixelHeight);
        return new PdfTextSelectionResult(text, highlightBounds);
    }

    private static TesseractEngine? CreateEngine()
    {
        var tessdataPath = ResolveTessdataPath();
        if (tessdataPath is null)
        {
            return null;
        }

        foreach (var language in BuildLanguageCandidates(tessdataPath))
        {
            try
            {
                return new TesseractEngine(tessdataPath, language, EngineMode.Default);
            }
            catch
            {
                // Try the next available language combination.
            }
        }

        return null;
    }

    private static IEnumerable<string> BuildLanguageCandidates(string tessdataPath)
    {
        var hasEnglish = HasLanguageData(tessdataPath, "eng");
        var hasChinese = HasLanguageData(tessdataPath, "chi_sim");

        if (hasEnglish && hasChinese)
        {
            yield return "eng+chi_sim";
        }

        if (hasEnglish)
        {
            yield return "eng";
        }

        if (hasChinese)
        {
            yield return "chi_sim";
        }
    }

    private static bool HasLanguageData(string tessdataPath, string language)
        => File.Exists(Path.Combine(tessdataPath, $"{language}.traineddata"));

    private static string? ResolveTessdataPath()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var directCandidate = Path.Combine(current.FullName, "tessdata");
            if (HasSupportedLanguageData(directCandidate))
            {
                return directCandidate;
            }

            var sourceCandidate = Path.Combine(current.FullName, "src", "InkboardPdfStudio", "tessdata");
            if (HasSupportedLanguageData(sourceCandidate))
            {
                return sourceCandidate;
            }

            current = current.Parent;
        }

        return null;
    }

    private static bool HasSupportedLanguageData(string tessdataPath)
        => HasLanguageData(tessdataPath, "eng") || HasLanguageData(tessdataPath, "chi_sim");

    private static Pix CreatePix(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));

        using var stream = new MemoryStream();
        encoder.Save(stream);
        return Pix.LoadFromMemory(stream.ToArray());
    }

    private static CroppedBitmap? CreateCrop(BitmapSource source, WpfRect selectionBounds, Size displaySize)
    {
        var pixelLeft = (int)Math.Round((selectionBounds.Left / displaySize.Width) * source.PixelWidth, MidpointRounding.AwayFromZero);
        var pixelTop = (int)Math.Round((selectionBounds.Top / displaySize.Height) * source.PixelHeight, MidpointRounding.AwayFromZero);
        var pixelWidth = Math.Max(1, (int)Math.Round((selectionBounds.Width / displaySize.Width) * source.PixelWidth, MidpointRounding.AwayFromZero));
        var pixelHeight = Math.Max(1, (int)Math.Round((selectionBounds.Height / displaySize.Height) * source.PixelHeight, MidpointRounding.AwayFromZero));

        var clampedLeft = Math.Clamp(pixelLeft, 0, Math.Max(0, source.PixelWidth - 1));
        var clampedTop = Math.Clamp(pixelTop, 0, Math.Max(0, source.PixelHeight - 1));
        var clampedWidth = Math.Max(1, Math.Min(pixelWidth, source.PixelWidth - clampedLeft));
        var clampedHeight = Math.Max(1, Math.Min(pixelHeight, source.PixelHeight - clampedTop));

        if (clampedWidth <= 0 || clampedHeight <= 0)
        {
            return null;
        }

        var cropped = new CroppedBitmap(source, new Int32Rect(clampedLeft, clampedTop, clampedWidth, clampedHeight));
        if (cropped.CanFreeze)
        {
            cropped.Freeze();
        }

        return cropped;
    }

    private static IReadOnlyList<WpfRect> BuildHighlightBounds(Page page, WpfRect selectionBounds, int cropWidth, int cropHeight)
    {
        var iterator = page.GetIterator();
        if (iterator is null)
        {
            return Array.Empty<WpfRect>();
        }

        var highlightRects = new List<WpfRect>();
        iterator.Begin();

        do
        {
            if (!iterator.TryGetBoundingBox(PageIteratorLevel.Word, out var wordBounds))
            {
                continue;
            }

            var wordText = iterator.GetText(PageIteratorLevel.Word);
            if (string.IsNullOrWhiteSpace(wordText) || wordBounds.Width <= 0 || wordBounds.Height <= 0)
            {
                continue;
            }

            var mapped = MapCropRectToDisplayRect(wordBounds, selectionBounds, cropWidth, cropHeight);
            if (mapped.Width > 0 && mapped.Height > 0)
            {
                highlightRects.Add(mapped);
            }
        }
        while (iterator.Next(PageIteratorLevel.Word));

        return MergeDisplayRects(highlightRects);
    }

    private static WpfRect MapCropRectToDisplayRect(Tesseract.Rect cropRect, WpfRect selectionBounds, int cropWidth, int cropHeight)
    {
        var width = Math.Max(1, cropWidth);
        var height = Math.Max(1, cropHeight);

        var left = selectionBounds.Left + (cropRect.X1 / (double)width) * selectionBounds.Width;
        var top = selectionBounds.Top + (cropRect.Y1 / (double)height) * selectionBounds.Height;
        var mappedWidth = (cropRect.Width / (double)width) * selectionBounds.Width;
        var mappedHeight = (cropRect.Height / (double)height) * selectionBounds.Height;

        return new WpfRect(left, top, Math.Max(0, mappedWidth), Math.Max(0, mappedHeight));
    }

    private static IReadOnlyList<WpfRect> MergeDisplayRects(IEnumerable<WpfRect> rects)
    {
        const double lineTolerance = 4;
        const double horizontalGapTolerance = 4;

        var ordered = rects.OrderBy(rect => rect.Top).ThenBy(rect => rect.Left).ToList();
        if (ordered.Count == 0)
        {
            return Array.Empty<WpfRect>();
        }

        var merged = new List<WpfRect>();
        foreach (var rect in ordered)
        {
            if (merged.Count == 0)
            {
                merged.Add(rect);
                continue;
            }

            var last = merged[^1];
            var sameLine = Math.Abs(rect.Top - last.Top) <= lineTolerance;
            var closeEnough = rect.Left <= last.Right + horizontalGapTolerance;
            if (sameLine && closeEnough)
            {
                merged[^1] = Unite(last, rect);
                continue;
            }

            merged.Add(rect);
        }

        return merged;
    }

    private static WpfRect Unite(WpfRect left, WpfRect right)
    {
        var mergedLeft = Math.Min(left.Left, right.Left);
        var mergedTop = Math.Min(left.Top, right.Top);
        var mergedRight = Math.Max(left.Right, right.Right);
        var mergedBottom = Math.Max(left.Bottom, right.Bottom);

        return new WpfRect(mergedLeft, mergedTop, Math.Max(0, mergedRight - mergedLeft), Math.Max(0, mergedBottom - mergedTop));
    }

    private static WpfRect NormalizeSelection(WpfRect selectionBounds, Size displaySize)
    {
        var left = Math.Clamp(selectionBounds.Left, 0, displaySize.Width);
        var top = Math.Clamp(selectionBounds.Top, 0, displaySize.Height);
        var right = Math.Clamp(selectionBounds.Right, 0, displaySize.Width);
        var bottom = Math.Clamp(selectionBounds.Bottom, 0, displaySize.Height);

        var normalizedLeft = Math.Min(left, right);
        var normalizedTop = Math.Min(top, bottom);
        var normalizedRight = Math.Max(left, right);
        var normalizedBottom = Math.Max(top, bottom);

        return new WpfRect(normalizedLeft, normalizedTop, Math.Max(0, normalizedRight - normalizedLeft), Math.Max(0, normalizedBottom - normalizedTop));
    }
}
