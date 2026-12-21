using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using InkboardPdfStudio.Services.Documents;

namespace InkboardPdfStudio.Views.Controls;

public partial class PdfWorkspace
{
    private int _cueGeneration;

    internal void ClearReviewCue()
    {
        if (ReviewCue == null) return;
        _cueGeneration++;
        ReviewCue.BeginAnimation(OpacityProperty, null);
        ReviewCue.Visibility = Visibility.Hidden;
        ReviewFocus.Data = null;
    }

    // Only a transient workspace guide, never part of a page, ink surface,
    // PDF annotation, selection or undo record.
    private async void ShowReviewCue(ReviewItem item)
    {
        ClearReviewCue();
        var request = _cueGeneration;
        // Defer one layout pass until newly virtualized paper has settled.
        await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Loaded);
        if (request != _cueGeneration || !CanTravel || _viewModel is not { } vm ||
            vm.CurrentPageNumber != item.PageNumber || ReadingPaper(item.PageNumber) is not { IsVisible: true } paper ||
            !paper.IsDescendantOf(PageScrollViewer)) return;

        var center = paper.TranslatePoint(new(item.Fraction.X * paper.ActualWidth, item.Fraction.Y * paper.ActualHeight), ReviewCue);
        var width = item.Kind == ReviewKind.Comment ? 36 * vm.PageScale : 32;
        var height = width;
        if (item.Quads.Length > 0 &&
            vm.CurrentPageLayoutWidth > 0 && vm.CurrentPageLayoutHeight > 0)
        {
            var quad = item.Quads[0];
            width = quad.Bounds.Width * paper.ActualWidth / vm.CurrentPageLayoutWidth + 12;
            height = quad.Bounds.Height * paper.ActualHeight / vm.CurrentPageLayoutHeight + 12;
        }
        if (!double.IsFinite(center.X + center.Y + width + height)) return;
        // A very short last page cannot scroll up to center the target.
        // Keep the corners clear of the scroll bars without moving the page.
        static double Fit(double size, double at, double span, double minimum)
        {
            var room = Math.Min(span - 24, 2 * Math.Min(at, span - at) - 6);
            return Math.Min(Math.Max(size, minimum), Math.Max(22, room));
        }
        width = Fit(width, center.X, PageScrollViewer.ViewportWidth, 28);
        height = Fit(height, center.Y, PageScrollViewer.ViewportHeight, 26);
        var focus = new Rect(center.X - width * .5, center.Y - height * .5, width, height);
        var path = new StreamGeometry();
        using (var drawing = path.Open())
        {
            void Corner(Point origin, int dx, int dy)
            {
                drawing.BeginFigure(new Point(origin.X + dx * 9, origin.Y), false, false);
                drawing.LineTo(origin, true, false);
                drawing.LineTo(new Point(origin.X, origin.Y + dy * 9), true, false);
            }
            Corner(focus.TopLeft, 1, 1);
            Corner(focus.TopRight, -1, 1);
            Corner(focus.BottomRight, -1, -1);
            Corner(focus.BottomLeft, 1, -1);
        }
        path.Freeze();
        ReviewFocus.Data = path;
        ReviewCue.Visibility = Visibility.Visible;
        if (SystemParameters.ClientAreaAnimation)
        {
            var fade = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.HoldEnd };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(.35, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110))));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1250))));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1630))));
            ReviewCue.BeginAnimation(OpacityProperty, fade);
        }
        await Task.Delay(1650);
        if (request == _cueGeneration) ClearReviewCue();
    }
}
