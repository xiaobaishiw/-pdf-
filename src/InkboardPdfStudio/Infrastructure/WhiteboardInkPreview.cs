using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace InkboardPdfStudio.Infrastructure;

/// <summary>
/// A temporary rendering of the ink for moving the viewport. Only the actual InkCanvas
/// handles input. The renderer never accesses live strokes from the worker thread.
/// </summary>
internal sealed class WhiteboardInkPreview
{
    private const int MinimumStrokes = 128;
    private readonly FrameworkElement _ink;
    private readonly Image _preview;
    private readonly DispatcherTimer _idle = new(DispatcherPriority.ApplicationIdle)
    {
        Interval = TimeSpan.FromMilliseconds(350)
    };
    private StrokeCollection? _strokes;
    private int _revision;
    private bool _rendering;
    private bool _restartPending;

    public WhiteboardInkPreview(FrameworkElement ink, Image preview)
    {
        _ink = ink;
        _preview = preview;
        _idle.Tick += Prepare;
        _ink.SizeChanged += (_, _) => Invalidate();
    }

    public void Track(StrokeCollection? strokes)
    {
        if (ReferenceEquals(_strokes, strokes)) return;
        if (_strokes is not null)
        {
            _strokes.StrokesChanged -= OnStrokesChanged;
            foreach (var stroke in _strokes) stroke.Invalidated -= OnStrokeInvalidated;
        }

        _strokes = strokes;
        if (strokes is not null)
        {
            strokes.StrokesChanged += OnStrokesChanged;
            foreach (var stroke in strokes) stroke.Invalidated += OnStrokeInvalidated;
        }

        Invalidate();
    }

    private void OnStrokesChanged(object? sender, StrokeCollectionChangedEventArgs e)
    {
        foreach (var stroke in e.Removed) stroke.Invalidated -= OnStrokeInvalidated;
        foreach (var stroke in e.Added) stroke.Invalidated += OnStrokeInvalidated;
        Invalidate();
    }

    private void OnStrokeInvalidated(object? sender, EventArgs e) => Invalidate();

    private void Invalidate()
    {
        _revision++;
        if (_preview.Source is not null)
        {
            Hide();
            _preview.Source = null;
        }

        // A world translation invalidates every stroke in the same dispatcher
        // pass. Restart the idle timer just once, regardless of board size.
        if (_restartPending) return;
        _idle.Stop();
        if (_strokes is not { Count: >= MinimumStrokes }) return;
        _restartPending = true;
        _ink.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _restartPending = false;
            if (_strokes is { Count: >= MinimumStrokes }) _idle.Start();
        }));
    }

    public bool Show()
    {
        if (_preview.Source is null) return false;
        if (_preview.Opacity == 0)
        {
            _preview.Opacity = 1;
            _ink.Opacity = 0;
        }
        return true;
    }

    public void Hide()
    {
        _ink.Opacity = 1;
        _preview.Opacity = 0;
    }

    private async void Prepare(object? sender, EventArgs e)
    {
        if (_rendering) return;
        _idle.Stop();
        var size = _ink.RenderSize;
        if (_strokes is not { Count: >= MinimumStrokes } strokes || size.Width <= 0 || size.Height <= 0) return;

        _rendering = true;
        var revision = _revision;
        try
        {
            // WPF already has the stroke geometries. Freeze a drawing to keep pressure,
            // transparency and highlighter ordering without serializing the whole board.
            var drawing = new DrawingGroup();
            using (var context = drawing.Open()) strokes.Draw(context);
            drawing.Freeze();
            var bitmap = await RenderAsync(drawing, size);
            if (revision == _revision) _preview.Source = bitmap;
        }
        catch (Exception error)
        {
            DebugLog.WriteException("Whiteboard ink preview unavailable", error);
        }
        finally
        {
            _rendering = false;
        }
    }

    private static Task<BitmapSource> RenderAsync(Drawing drawing, Size size)
    {
        var completion = new TaskCompletionSource<BitmapSource>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try
            {
                var dimensions = GetPixelSize(size);
                var bitmap = new RenderTargetBitmap((int)dimensions.Width, (int)dimensions.Height, 96, 96, PixelFormats.Pbgra32);
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    context.PushTransform(new ScaleTransform(dimensions.Width / size.Width, dimensions.Height / size.Height));
                    context.DrawDrawing(drawing);
                    context.Pop();
                }

                bitmap.Render(visual);
                bitmap.Freeze();
                completion.SetResult(bitmap);
            }
            catch (Exception error)
            {
                completion.SetException(error);
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Whiteboard ink preview" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return completion.Task;
    }

    internal static Size GetPixelSize(Size size)
    {
        // A single bounded image, including for very long boards. Never crop the paper.
        var edgeLimit = 4096 / Math.Max(size.Width, size.Height);
        var areaLimit = Math.Sqrt(8_000_000 / (size.Width * size.Height));
        var scale = Math.Min(1.5, Math.Min(edgeLimit, areaLimit));
        return new Size(Math.Max(1, Math.Floor(size.Width * scale)), Math.Max(1, Math.Floor(size.Height * scale)));
    }
}
