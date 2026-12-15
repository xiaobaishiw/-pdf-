using System.Windows;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class PdfWorkspace
{
    private DispatcherOperation? _restoreEditViewport;
    private (int Number, PageZoomAnchor Anchor)? _editFocus;

    // A document scroll offset can include hundreds of preceding pages. Map
    // a visible point on this sheet between the continuous and single hosts.
    private void CaptureEditViewport(object? sender, EventArgs e)
    {
        _restoreEditViewport?.Abort();
        _restoreEditViewport = null;
        if (!IsLoaded || _viewModel is not { } editor) return;
        var page = editor.CurrentPageNumber;
        var entering = editor.IsContinuousPageMode;
        FrameworkElement? Paper() => editor.IsContinuousPageMode
            ? FindContinuousPageSurface(page)?.SurfaceRoot : PageStage;
        if (Paper() is not { IsVisible: true, ActualWidth: > 0, ActualHeight: > 0 } original) return;
        var viewport = new Rect(0, 0, PageScrollViewer.ViewportWidth, PageScrollViewer.ViewportHeight);
        var point = new Point(viewport.Width * .5, viewport.Height * .5);
        if (entering && editor.ActiveTextRange is { Quads.Count: > 0 } range &&
            range.PageNumber == page && editor.PageSpace(page) is { } space)
        {
            var location = space.ToView(range.Quads[0].Center, original.RenderSize);
            var focus = original.TranslatePoint(location, PageScrollViewer);
            if (viewport.Contains(focus)) point = focus;
        }
        else if (!entering && _editFocus is { } old && old.Number == page)
        {
            var focus = original.TranslatePoint(old.Anchor.Resolve(original.RenderSize), PageScrollViewer);
            if (viewport.Contains(focus)) point = focus;
        }
        var anchor = PageZoomAnchor.Capture(PageScrollViewer.TranslatePoint(point, original), original.RenderSize);
        _editFocus = entering ? (page, anchor) : null;
        _smoothScroll?.Stop();
        var document = editor.DocumentPath;
        _restoreEditViewport = Dispatcher.InvokeAsync(() =>
        {
            _restoreEditViewport = null;
            if (!IsLoaded || _viewModel != editor || editor.DocumentPath != document ||
                editor.CurrentPageNumber != page || editor.IsContinuousPageMode == entering) return;
            CancelPageNavigation();
            CancelPendingZoom();
            _isContinuousScrollSyncChangingPage = true;
            PageScrollViewer.UpdateLayout();
            if (!entering && PageStack?.GetPageOffset(page) is double top)
            {
                // Realize the target row before asking for its exact transform.
                PageScrollViewer.ScrollToVerticalOffset(Math.Max(0,
                    top + anchor.Fraction.Y * editor.CurrentPageDisplayHeight - point.Y));
                PageScrollViewer.UpdateLayout();
                PageStack?.UpdateViewport();
                PageScrollViewer.UpdateLayout();
            }
            if (Paper() is not { IsVisible: true } paper)
            {
                _isContinuousScrollSyncChangingPage = false;
                QueueCurrentPageNavigation();
                return;
            }
            _zoomAnchor = anchor;
            _zoomTarget = point;
            _zoomPaper = paper;
            _hasPendingZoomAnchor = true;
            ApplyPendingZoomAnchor();
        }, DispatcherPriority.Loaded);
    }
}
