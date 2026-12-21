using System.Windows;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class PdfWorkspace
{
    private sealed record ReadingPlace(int Page, PageZoomAnchor Anchor, double Zoom);
    private readonly List<ReadingPlace> _past = [];
    private readonly List<ReadingPlace> _future = [];
    private DispatcherOperation? _placeRequest;
    private bool CanTravel => IsLoaded && _viewModel is { IsPdfDocument: true, HasDocument: true,
        IsPdfEditing: false, IsPageOperationInProgress: false, IsVersionBusy: false, IsCommentEditorOpen: false };

    private FrameworkElement? ReadingPaper(int page) =>
        _viewModel?.IsContinuousPageMode == true ? FindContinuousPageSurface(page)?.SurfaceRoot : PageStage;

    private Point ViewportCenter() => new(PageScrollViewer.ViewportWidth / 2, PageScrollViewer.ViewportHeight / 2);

    private ReadingPlace? CapturePlace()
    {
        if (!CanTravel || _viewModel is not { } editor || editor.CurrentPageNumber < 1) return null;
        var page = editor.CurrentPageNumber;
        if (ReadingPaper(page) is not { IsVisible: true, ActualWidth: > 0, ActualHeight: > 0 } paper ||
            !paper.IsDescendantOf(PageScrollViewer)) return null;
        var anchor = PageZoomAnchor.Capture(PageScrollViewer.TranslatePoint(ViewportCenter(), paper), paper.RenderSize);
        return new(page, anchor, editor.PageZoom);
    }

    private static void PushPlace(List<ReadingPlace> places, ReadingPlace place)
    {
        if (places.Count > 0 && places[^1] is { } last && last.Page == place.Page &&
            Math.Abs(last.Zoom - place.Zoom) < .001 && (last.Anchor.Fraction - place.Anchor.Fraction).Length < .002 &&
            (last.Anchor.Gap - place.Anchor.Gap).Length < 1) return;
        if (places.Count >= 64) places.RemoveAt(0);
        places.Add(place);
    }

    private void BeforeReadingJump(object? sender, EventArgs args)
    {
        if (CapturePlace() is not { } place) return;
        PushPlace(_past, place);
        _future.Clear();
        RefreshReadingCommands();
    }

    private void ResetPlaces()
    {
        ClearReviewCue();
        if (_placeRequest != null)
        {
            _placeRequest.Abort();
            _placeRequest = null;
            _isContinuousScrollSyncChangingPage = false;
        }
        _reviewOrigin = null;
        _past.Clear();
        _future.Clear();
        RefreshReadingCommands();
    }

    private void RefreshReadingCommands()
    {
        if (TravelTools == null) return;
        TravelTools.Visibility = _past.Count + _future.Count > 0 && CanTravel ? Visibility.Visible : Visibility.Collapsed;
        TravelBack.IsEnabled = _past.Count > 0;
        TravelForward.IsEnabled = _future.Count > 0;
        TravelBack.ToolTip = _past.Count == 0 ? "返回原处 (Alt+←)" : $"返回第 {_past[^1].Page} 页的阅读位置 (Alt+←)";
        TravelForward.ToolTip = _future.Count == 0 ? "向前 (Alt+→)" : $"前往第 {_future[^1].Page} 页的阅读位置 (Alt+→)";
    }

    private void BackToPlace(object sender, RoutedEventArgs e) => Travel(false);
    private void ForwardToPlace(object sender, RoutedEventArgs e) => Travel(true);

    internal bool Travel(bool forward)
    {
        var source = forward ? _future : _past;
        if (source.Count == 0 || CapturePlace() is not { } here || _viewModel is not { } editor) return false;
        var target = source[^1];
        if (target.Page < 1 || target.Page > editor.TotalPages) { ResetPlaces(); return false; }
        source.RemoveAt(source.Count - 1);
        PushPlace(forward ? _past : _future, here);
        GoToPlace(editor, target);
        RefreshReadingCommands();
        return true;
    }

    // Keep the start separate from the 64-place browsing history. A pass over a
    // long lecture should not consume the user's previous navigation trail.
    private ReadingPlace? _reviewOrigin;

    internal bool StartReadingRound()
    {
        if (_placeRequest != null || CapturePlace() is not { } place) return false;
        _reviewOrigin = place;
        return true;
    }

    internal bool HasReviewOrigin => _reviewOrigin != null;
    internal bool HasRoundPlace => HasReviewOrigin && CanTravel;

    internal bool FinishReadingRound(bool restore, bool keepTrail)
    {
        ClearReviewCue();
        var start = _reviewOrigin;
        if (restore && (start == null || !CanTravel)) return false;
        _reviewOrigin = null;
        if (start == null || _viewModel is not { } editor || start.Page > editor.TotalPages) return false;
        if (restore)
        {
            GoToPlace(editor, start);
        }
        else if (keepTrail && CanTravel)
        {
            PushPlace(_past, start);
            _future.Clear();
            RefreshReadingCommands();
        }
        return true;
    }

    private void GoToPlace(EditorViewModel editor, ReadingPlace target)
    {
        if (editor.HasTextRange) editor.ClearTextRange();
        if (editor.CurrentPageNumber != target.Page) editor.SelectPage(target.Page);
        if (Math.Abs(editor.PageZoom - target.Zoom) > .0001) editor.ZoomToPageZoom(target.Zoom);
        RestorePlace(editor, target, centered: true);
    }

    internal void JumpToPage(int number, Point? fraction = null, bool centered = false, ReviewItem? cue = null, bool remember = true)
    {
        if (!CanTravel || _viewModel is not { } editor || number < 1 || number > editor.TotalPages) return;
        // Several fast keystrokes can arrive before the first deferred jump.
        // Record the original viewport once, never an intermediate unloaded page.
        if (remember && _placeRequest == null) BeforeReadingJump(this, EventArgs.Empty);
        if (editor.HasTextRange) editor.ClearTextRange();
        if (editor.CurrentPageNumber != number) editor.SelectPage(number);
        var anchor = new PageZoomAnchor(fraction ?? new Point(0, 0), default);
        RestorePlace(editor, new(number, anchor, editor.PageZoom), centered, cue);
    }

    private void RestorePlace(EditorViewModel editor, ReadingPlace place, bool centered, ReviewItem? cue = null)
    {
        ClearReviewCue();
        var generation = _cueGeneration;
        _placeRequest?.Abort();
        CancelPageNavigation();
        CancelPendingZoom();
        _smoothScroll?.Stop();
        var path = editor.DocumentPath;
        _placeRequest = Dispatcher.InvokeAsync(() =>
        {
            _placeRequest = null;
            if (!CanTravel || _viewModel != editor || editor.DocumentPath != path || editor.CurrentPageNumber != place.Page) return;
            CancelPageNavigation();
            CancelPendingZoom();
            // A newly visible horizontal scroll bar can change the extent before
            // the anchor is applied. Do not infer a page from the old scale.
            _isContinuousScrollSyncChangingPage = true;
            PageScrollViewer.UpdateLayout();
            var point = centered ? ViewportCenter() : new Point(22, place.Anchor.Fraction.Y > 0 ? 48 : 8);
            if (editor.IsContinuousPageMode && PageStack?.GetPaperOffset(place.Page) is double top)
            {
                var offset = top + place.Anchor.Fraction.Y * editor.CurrentPageDisplayHeight + place.Anchor.Gap.Y - point.Y;
                PageScrollViewer.ScrollToVerticalOffset(Math.Max(0, offset));
                PageScrollViewer.UpdateLayout();
                PageStack?.UpdateViewport();
                PageScrollViewer.UpdateLayout();
            }
            void Align()
            {
                _placeRequest = null;
                if (!CanTravel || _viewModel != editor || editor.DocumentPath != path ||
                    editor.CurrentPageNumber != place.Page || ReadingPaper(place.Page) is not { IsVisible: true } paper)
                {
                    _isContinuousScrollSyncChangingPage = false;
                    return;
                }
                _zoomPaper = paper;
                _zoomTarget = point;
                _zoomAnchor = place.Anchor;
                _hasPendingZoomAnchor = true;
                ApplyPendingZoomAnchor();
                if (cue != null && generation == _cueGeneration) ShowReviewCue(cue);
            }
            // A virtualized row joins the loaded surface set one dispatcher
            // cycle after a distant jump. Correct rounding before user input.
            if (ReadingPaper(place.Page) == null) _placeRequest = Dispatcher.InvokeAsync(Align, DispatcherPriority.Loaded);
            else Align();
        }, DispatcherPriority.Loaded);
    }
}
