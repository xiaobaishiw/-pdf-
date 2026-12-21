using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Views.Controls;

public partial class OcrProofPanel
{
    internal Task Inspection { get; private set; } = Task.CompletedTask;
    private CancellationTokenSource? _inspection;
    private ImageSource? _layers;
    private ImageSource? _restored;
    private bool _showPaper;

    private void InvalidateProof()
    {
        _inspection?.Cancel();
        _inspection = null;
        _layers = _restored = null;
        _showPaper = false;
        if (Layer == null) return;
        Layer.Source = null;
        Cues.Visibility = Visibility.Visible;
        Guide.Visibility = Visibility.Visible;
        PreviewButton.IsEnabled = true;
        PreviewButton.Content = "分离预览";
        PaperButton.Visibility = Visibility.Collapsed;
        Guide.Stroke = new SolidColorBrush(Color.FromRgb(23,109,239));
        Guide.Fill = new SolidColorBrush(Color.FromArgb(16,23,109,239));
        if (ShowOverlay != null) ShowOverlay.Visibility = Visibility.Collapsed;
    }

    private void ShowPaper(object sender, RoutedEventArgs e)
    {
        _showPaper = !_showPaper;
        Layer.Source = _showPaper ? _restored : _layers;
        PaperButton.Content = _showPaper ? "查看分离" : "查看底图";
        Guide.Visibility = _showPaper ? Visibility.Hidden : Visibility.Visible;
        Status.Text = _showPaper ? "局部修补预览。最终效果可在编辑后点「对照」核实。" :
            "绿色为原字和边缘，蓝色为取样内保留的图线或邻字。";
    }

    private void SourceView(object sender, RoutedEventArgs e)
    {
        InvalidateProof();
        Redraw();
        Status.Text = "已返回原图。";
    }

    private void Inspect(object sender, RoutedEventArgs e)
    {
        if (_work == null || _crop == null || _selection == null || Editor == null) return;
        InvalidateProof();
        var task = CancellationTokenSource.CreateLinkedTokenSource(_work.Token);
        _inspection = task;
        Inspection = InspectAsync(task);
    }

    private async Task InspectAsync(CancellationTokenSource job)
    {
        using (job)
        {
            var token=job.Token;
            PreviewButton.IsEnabled = false;
            PreviewButton.Content = "正在检查…";
            Status.Text = "正在核对原图像素、字形和相邻内容…";
            try
            {
                var crop = _crop!;
                var plan = await Editor!.InspectProofAsync(_selection!,ValueField.Text.Trim(),_move?_quad:null,token);
                var previews = await Task.Run(()=>Layers(crop,plan,token),token);
                if (token.IsCancellationRequested) return;
                (_layers,_restored) = previews;
                Cues.Visibility = Visibility.Collapsed;
                Layer.Source = _layers;
                PaperButton.Visibility = Visibility.Visible;
                PaperButton.Content = "查看底图";
                Guide.Fill = Brushes.Transparent;
                Status.Text = "绿色为原字和边缘，蓝色为取样内保留的图线或邻字。";
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                Guide.Stroke = new SolidColorBrush(Color.FromRgb(217,108,9));
                Guide.Fill = new SolidColorBrush(Color.FromArgb(33,252,166,35));
                Status.Text = "橙框内暂时无法分离。" + (ex is InvalidDataException ? ex.Message : "请重新框选。");
            }
            finally
            {
                if (ReferenceEquals(job,_inspection))
                {
                    _inspection = null;
                    PreviewButton.IsEnabled = true;
                    PreviewButton.Content = "分离预览";
                    ShowOverlay.Visibility = Visibility.Visible;
                }
            }
        }
    }

    // Project the writer's actual source-pixel mask into the proof crop.
    // Blue represents ink that will remain. Halo samples never turn an
    // untouched part of a ruled table into an erased rectangle.
    private static (BitmapSource,BitmapSource) Layers(ProofRegion crop,
        PdfScanTextEditor.Candidate plan, CancellationToken token)
    {
        var pixels = crop.Image;
        if (pixels.Format != PixelFormats.Bgra32 && pixels.Format != PixelFormats.Pbgra32)
            pixels = new FormatConvertedBitmap(pixels,PixelFormats.Bgra32,null,0);
        int w=pixels.PixelWidth, h=pixels.PixelHeight;
        var source = new byte[w*h*4];
        pixels.CopyPixels(source,w*4,0);
        var marked = new byte[source.Length];
        var restored = new byte[source.Length];
        var found = false;
        foreach (var change in plan.Changes.DistinctBy(c=>c.Restore))
        {
            if (change.Restore is not { } map) continue;
            Point start = crop.ToPixel(map.Area.TopLeft), end = crop.ToPixel(map.Area.BottomRight);
            if (!(end.X>start.X && end.Y>start.Y)) continue;
            int x0=Math.Max((int)start.X,0),y0=Math.Max((int)start.Y,0);
            for(int y=y0; y<h && y+.5<end.Y; y++)
            {
                token.ThrowIfCancellationRequested();
                for(int x=x0; x<w && x+.5<end.X;x++)
                {
                    var u=(x+.5-start.X)/(end.X-start.X);
                    var v=(y+.5-start.Y)/(end.Y-start.Y);
                    if (u<0 || v<0) continue;
                    (u,v) = change.ImageQuarterTurns switch {1=>(v,1-u),2=>(1-u,1-v),3=>(1-v,u),_=>(u,v)};
                    var sx = Math.Min(map.Width-1,(int)(u*map.Width));
                    var sy = Math.Min(map.Height-1,(int)(v*map.Height));
                    var i=4*(y*w+x);
                    var k=map.Mask[sy*map.Width+sx];
                    var c=map.At(sx,sy);
                    bool printed = Math.Max(Math.Abs(source[i]-c.B),Math.Max(Math.Abs(source[i+1]-c.G),Math.Abs(source[i+2]-c.R)))>42;
                    if (k != 0)
                    {
                        restored[i]=c.B;restored[i+1]=c.G;restored[i+2]=c.R;restored[i+3]=255;
                        found=true;
                    }
                    if (k==0 && !printed) continue;
                    bool keep = k==0 || k==4;
                    marked[i]=keep?(byte)249:(byte)103;
                    marked[i+1]=keep?(byte)139:(byte)197;
                    marked[i+2]=keep?(byte)38:(byte)17;
                    marked[i+3]=k==2&&!printed?(byte)39:(byte)218;
                }
            }
        }
        if (!found) throw new InvalidDataException("无法显示修补像素。");
        BitmapSource ImageOf(byte[] data)
        {
            var bitmap=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,data,w*4);
            bitmap.Freeze();
            return bitmap;
        }
        return (ImageOf(marked),ImageOf(restored));
    }
}
