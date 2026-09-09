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
    string? LayerId = null);

public enum CommentAnnotationKind
{
    Text,
    Layer,
}
