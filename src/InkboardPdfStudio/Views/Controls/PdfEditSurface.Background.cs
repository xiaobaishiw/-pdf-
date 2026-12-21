using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Views.Controls;

public sealed partial class PdfEditSurface
{
    private CancellationTokenSource? _backgroundJob;
    private PdfEditBlock? _backgroundTarget;
    private ImageSource? _backgroundPage;
    private Brush _paper = Brushes.White;
    private readonly List<(Rect Area, BitmapSource Image)> _scanPreview = [];

    private async void UpdateEditBackground()
    {
        var target = _editor?.EditTarget;
        if (ReferenceEquals(_backgroundTarget, target)) return;
        _backgroundJob?.Cancel();
        _backgroundJob = null;
        _backgroundPage = null;
        _scanPreview.Clear();
        _backgroundTarget = target;
        if (target == null || _editor is not { } editor) return;
        _paper = target.ScanChange != null ? new SolidColorBrush(target.ScanChange.Paper) :
            SamplePaper(target, editor.CurrentPageImage as BitmapSource);
        if (_input != null && _paper is SolidColorBrush paper)
            _input.CaretBrush = IsLight(paper.Color) ? Brushes.Black : Brushes.White;
        if (target.TextBox == null && target.Image == null) return;
        // While the PDF renderer prepares an exact backdrop, use the very
        // same pixel mask as the writer. Never cover a neighbouring rule
        // or a gap between two selected rows with a solid rectangle.
        foreach (var patch in target.ScanPatches.DistinctBy(p => p.Restore))
        {
            if (patch.Restore is not { } map) continue;
            var pixels = new byte[map.Mask.Length * 4];
            for (int i = 0; i < map.Mask.Length; i++)
            {
                if (map.Mask[i] == 0) continue;
                var c = map.At(i % map.Width, i / map.Width);
                pixels[i*4] = c.B;
                pixels[i*4+1] = c.G;
                pixels[i*4+2] = c.R;
                pixels[i*4+3] = 255;
            }
            var image = BitmapSource.Create(map.Width, map.Height, 96, 96, PixelFormats.Pbgra32, null, pixels, map.Width*4);
            image.Freeze();
            if (patch.ImageQuarterTurns != 0)
            {
                image = new TransformedBitmap(image, new RotateTransform(patch.ImageQuarterTurns * 90));
                image.Freeze();
            }
            _scanPreview.Add((map.Area, image));
        }
        using var job = new CancellationTokenSource();
        _backgroundJob = job;
        try
        {
            // Do not block the first caret or render intermediate clicks.
            await Task.Delay(50, job.Token);
            var page = await editor.RenderEditBackgroundAsync(target, job.Token);
            if (job.IsCancellationRequested || page == null || _backgroundJob != job) return;
            _backgroundPage = page;
            InvalidateVisual();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { DebugLog.Write($"Using sampled edit background ({ex.GetType().Name})."); }
        finally { if (_backgroundJob == job) _backgroundJob = null; }
    }

    private static bool IsLight(Color color) => color.R * .299 + color.G * .587 + color.B * .114 >= 145;

    private Brush SamplePaper(PdfEditBlock target, BitmapSource? page)
    {
        var fallback = target.TextBox is { } box && IsLight(box.Style.Foreground) ? Brushes.DimGray : Brushes.White;
        if (page == null || Space is not { } space || page.PixelWidth < 4 || page.PixelHeight < 4 ||
            page.Format != PixelFormats.Bgra32 && page.Format != PixelFormats.Pbgra32 && page.Format != PixelFormats.Bgr32)
            return fallback;
        var bounds = space.ToView(target.Bounds, new Size(page.PixelWidth, page.PixelHeight));
        var sample = new byte[4];
        var colors = new List<Color>();
        foreach (var y in new[] { bounds.Top - 2, bounds.Bottom + 2 })
        for (var i = 0; i <= 6; i++)
        {
            var x = bounds.Left + i * bounds.Width / 6;
            if (x < 0 || x >= page.PixelWidth || y < 0 || y >= page.PixelHeight) continue;
            page.CopyPixels(new Int32Rect((int)x, (int)y, 1, 1), sample, 4, 0);
            colors.Add(Color.FromRgb(sample[2], sample[1], sample[0]));
        }
        if (colors.Count == 0) return fallback;
        var bg = colors.OrderBy(c => c.R + c.G + c.B).ElementAt(colors.Count / 2);
        return new SolidColorBrush(bg);
    }

    private void RevealPaper(DrawingContext dc, Rect painted)
    {
        if (_backgroundPage == null) dc.DrawRectangle(_paper, null, painted);
        else
        {
            dc.PushClip(new RectangleGeometry(painted));
            dc.DrawImage(_backgroundPage, new Rect(RenderSize));
            dc.Pop();
        }
    }
}
