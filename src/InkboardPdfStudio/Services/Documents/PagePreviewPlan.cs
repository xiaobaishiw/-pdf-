namespace InkboardPdfStudio.Services.Documents;

/// <summary>Screen previews only. OCR, print and the document's point coordinates are independent.</summary>
internal readonly record struct PagePreviewPlan(int Dpi, int Width, int Height, bool Limited)
{
    internal const long MaxPixels = 16_777_216;
    internal const int MaxEdge = 12_288;
    internal long Bytes => (long)Width * Height * 4;

    internal static int RenderDpi(double scale)
    {
        var baseDpi = scale > 1.35 ? 168 : 108;
        var dpi = baseDpi * Math.Pow(Math.Max(0.5, scale), .82);
        return Math.Clamp((int)Math.Round(dpi, MidpointRounding.AwayFromZero), 72, 240);
    }

    internal static PagePreviewPlan For(double width, double height, double scale)
    {
        var dpi = RenderDpi(scale);
        var w = Math.Max(1, width * dpi / 72);
        var h = Math.Max(1, height * dpi / 72);
        var factor = Math.Min(1, Math.Min(MaxEdge / Math.Max(w, h), Math.Sqrt(MaxPixels / (w * h))));
        return new(dpi, Math.Max(1, (int)Math.Floor(w * factor)), Math.Max(1, (int)Math.Floor(h * factor)), factor < 1);
    }

    // Always render visible pages first. A large poster can consume the prefetch budget by itself.
    internal static int[] Schedule(int center, int first, int last, int count, Func<int, long> estimate,
        long budget = PageImageCache.DefaultByteLimit)
    {
        const int lookAhead = 2;
        var pages = new List<int>();
        void AddVisible(int page)
        {
            pages.Add(page);
            budget -= estimate(page);
        }

        AddVisible(center);
        for (var offset = 1; center + offset <= last || center - offset >= first; offset++)
        {
            if (center + offset <= last) AddVisible(center + offset);
            if (center - offset >= first) AddVisible(center - offset);
        }

        void Prefetch(int page)
        {
            if (budget <= 0 || page < 1 || page > count || page >= first && page <= last) return;
            var bytes = estimate(page);
            if (bytes > budget) return;
            pages.Add(page);
            budget -= bytes;
        }
        for (var offset = 1; offset <= lookAhead; offset++)
        {
            Prefetch(center + offset);
            Prefetch(center - offset);
        }
        return pages.ToArray();
    }
}
