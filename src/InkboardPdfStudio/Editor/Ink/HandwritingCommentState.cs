using System.Windows.Media;

namespace InkboardPdfStudio.Editor.Ink;

public sealed record HandwritingCommentState(
    int PageNumber,
    double X,
    double Y,
    string Text,
    Color? BorderColor = null,
    Color? FillColor = null,
    double BorderThickness = 0,
    string? Id = null,
    CommentAnnotationKind Kind = CommentAnnotationKind.Text,
    string? LayerId = null,
    Color? MarkerColor = null,
    Color? CardBorderColor = null,
    Color? CardFillColor = null,
    Color? TextColor = null,
    double? CardWidth = null,
    double? CardMinHeight = null,
    double? CardPadding = null,
    double? CardCornerRadius = null,
    double? FontSize = null,
    bool? ShowHoverPreview = null,
    double? MarkerSize = null,
    double? MarkerCornerRadius = null,
    double? MarkerPadding = null,
    double? BoundaryRadius = null);

public enum CommentAnnotationKind
{
    Text,
    Layer,
}
