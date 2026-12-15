using System.Globalization;
using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    // A source line is often exactly as wide as its original glyph advances.
    // Let a slightly wider replacement grow into available whitespace. A
    // deliberate width adjustment always wins, as do existing paragraph wraps.
    private PdfTextBox FitSingleLine(PdfTextBox box)
    {
        if (_manualLineWidth || _editTarget is not { TextBox: { } original } target ||
            target.SourceLines.Count > 1 || box.LineSpacing != null || box.Text.Length > 2048 ||
            box.Text.Contains('\n') || original.Text.Contains('\n') || box.Text.Length == 0 ||
            target.SourceLines.Count == 0 && box.Height > original.Style.Size * 1.72 ||
            PageSpace(box.PageNumber) is not { } space || !double.IsFinite(box.Style.Size) ||
            box.Style.Size is < 1 or > 512) return box;
        var minimum = Math.Min(original.Width, space.Size.Width - box.X);
        if (box.Text == original.Text && box.Style == original.Style && box.Formatting.SequenceEqual(original.Formatting))
            return box with { Width = minimum };

        static Typeface Face(PdfTextStyle style) => new(new FontFamily(style.Family),
            style.Italic ? FontStyles.Italic : FontStyles.Normal,
            style.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        var ink = new FormattedText(box.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            Face(box.Style), box.Style.Size, Brushes.Black, 1d);
        foreach (var span in box.Formatting)
        {
            if (span.Start < 0 || span.Length < 1 || span.Start > box.Text.Length - span.Length ||
                span.Style.Size is < 1 or > 512 || !double.IsFinite(span.Style.Size)) return box;
            ink.SetFontTypeface(Face(span.Style), span.Start, span.Length);
            ink.SetFontSize(span.Style.Size, span.Start, span.Length);
        }
        var width = Math.Ceiling(ink.WidthIncludingTrailingWhitespace * box.WidthScale + Math.Max(1.5, box.Style.Size * .08));
        var room = space.Size.Width - box.X;
        foreach (var other in _editBlocks)
        {
            if (other.Id == target.Id || other.Kind == PdfBlockKind.Scan) continue;
            foreach (var occupied in other.Occupied)
            {
                if (occupied.Bottom <= box.Y || occupied.Top >= box.Y + box.Height ||
                    occupied.Left < box.X + minimum - .5) continue;
                room = Math.Min(room, occupied.Left - box.X - 1);
            }
        }
        return box with { Width = Math.Max(minimum, Math.Min(width, room)) };
    }
}
