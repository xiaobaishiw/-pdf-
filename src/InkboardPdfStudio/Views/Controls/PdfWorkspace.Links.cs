using System.Windows;
using System.Windows.Input;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;

namespace InkboardPdfStudio.Views.Controls;

public partial class PdfWorkspace
{
    private sealed record LinkPress(FrameworkElement Paper, int Page, PageLink Link, Point Start, Size Size);
    private LinkPress? _pendingLink;

    internal void HideLinkHint()
    {
        if (LinkHint != null) LinkHint.Visibility = Visibility.Collapsed;
    }

    internal bool ShowLinkHint(FrameworkElement paper, int page, Point position)
    {
        if (!CanTravel || _pendingLink != null || Keyboard.Modifiers != ModifierKeys.None ||
            _viewModel?.LinkAt(page, position, paper.RenderSize) is not { } link)
        {
            HideLinkHint();
            return false;
        }
        var message = $"点击前往第 {link.Target.Page} 页";
        if (LinkHintLabel.Text != message) LinkHintLabel.Text = message;
        var location = paper.TranslatePoint(position, PageScrollViewer);
        var avoidPointer = location.X < 234 && location.Y > PageScrollViewer.ViewportHeight - 130;
        LinkHint.VerticalAlignment = avoidPointer ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        LinkHint.Margin = avoidPointer ? new Thickness(20, 16, 0, 0) : new Thickness(20, 0, 0, 80);
        LinkHint.Visibility = Visibility.Visible;
        return true;
    }

    internal void CancelLink(FrameworkElement? paper = null)
    {
        if (paper == null || _pendingLink?.Paper == paper) _pendingLink = null;
    }

    // Selection drag handles, the OCR area tool and writing keep their own gestures.
    // Defer the jump until release, allowing the normal selection or pan to win.
    internal bool PressLink(FrameworkElement paper, int page, Point position, InputEventArgs e)
    {
        HideLinkHint();
        _pendingLink = null;
        if (!CanTravel || _placeRequest != null || Keyboard.Modifiers != ModifierKeys.None ||
            e is not MouseButtonEventArgs { ChangedButton: MouseButton.Left, StylusDevice: null, ClickCount: 1 } ||
            _viewModel?.CurrentPageNumber != page || _viewModel.LinkAt(page, position, paper.RenderSize) is not { } link)
            return false;
        _pendingLink = new(paper, page, link, position, paper.RenderSize);
        return true;
    }

    internal bool HoldingLink(FrameworkElement paper, Point position)
    {
        if (_pendingLink is not { } press || press.Paper != paper) return false;
        var delta = position - press.Start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return true;
        _pendingLink = null;
        return false;
    }

    internal LocalDestination? ReleaseLink(FrameworkElement paper, Point position)
    {
        if (!HoldingLink(paper, position) || _pendingLink is not { } press) return null;
        _pendingLink = null;
        if (!CanTravel || Keyboard.Modifiers != ModifierKeys.None || !paper.IsVisible ||
            paper.RenderSize != press.Size || _viewModel?.CurrentPageNumber != press.Page ||
            !ReferenceEquals(press.Link, _viewModel.LinkAt(press.Page, position, paper.RenderSize))) return null;
        return press.Link.Target;
    }

    internal void FollowLink(LocalDestination destination)
    {
        HideLinkHint();
        JumpToPage(destination.Page, destination.Fraction);
    }
}
