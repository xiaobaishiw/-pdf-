using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Views.Controls;

public sealed partial class PdfEditSurface
{
    private sealed record Spacing(FlowDocument Document, string Text, PdfTextStyle Style,
        IReadOnlyList<TextStyleSpan> Formatting, double Tracking, double Width, double WidthScale, double Factor);
    private Spacing? _spacing;

    // WPF has no letter-spacing property. Let its normal editor keep IME,
    // selection, copy, undo and the caret. Give it the total line advance
    // and compensate each printed glyph so extra space stays between glyphs.
    private double InputSpacing(PdfTextBox box, RichTextBox input)
    {
        if (box.Tracking == 0 && _spacing == null) return 1;
        var doc = input.Document;
        if (_spacing is { } previous && previous.Document == doc && previous.Text == box.Text &&
            previous.Style == box.Style && ReferenceEquals(previous.Formatting,box.Formatting) &&
            previous.Tracking == box.Tracking && previous.Width == box.Width &&
            previous.WidthScale == box.WidthScale) return previous.Factor;
        double factor = 1;
        bool multiple = false;
        if (box.Tracking != 0 && box.Text.Length > 0)
        {
            static Typeface Face(PdfTextStyle style) => new(new FontFamily(style.Family),
                style.Italic ? FontStyles.Italic : FontStyles.Normal,
                style.Bold ? FontWeights.Bold : FontWeights.Normal,FontStretches.Normal);
            // Measure a bounded sample. Do not run a new text layout for a
            // whole chapter on every keystroke.
            var sample = box.Text[..Math.Min(1024,box.Text.Length)].Replace('\n',' ').Replace('\t',' ');
            var extra = sample.Length * box.Style.Size;
            var line = new FormattedText(sample,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                Face(box.Style),box.Style.Size,Brushes.Black,1);
            foreach (var span in box.Formatting)
            {
                if (span.Start < 0 || span.Length <= 0 || span.Start >= sample.Length) continue;
                int n = Math.Min(span.Length,sample.Length-span.Start);
                line.SetFontTypeface(Face(span.Style),span.Start,n);
                line.SetFontSize(span.Style.Size,span.Start,n);
                extra += n*(span.Style.Size-box.Style.Size);
            }
            var natural = line.WidthIncludingTrailingWhitespace;
            if (natural > .01) factor = Math.Clamp(1 + box.Tracking*extra/natural,.75,1.7);
            multiple = box.Text.Contains('\n') || natural * factor * box.WidthScale > box.Width + .1;
        }
        var recipe = _spacing = new Spacing(doc,box.Text,box.Style,box.Formatting,box.Tracking,box.Width,box.WidthScale,factor);
        // Defer to the end of an edit transaction. A keystroke, undo or tab
        // switch invalidates stale transforms before they can touch the input.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(() =>
        {
            if (_input != input || input.Document != doc || !ReferenceEquals(recipe,_spacing)) return;
            var formatting = _formatting;
            _formatting = true;
            try
            {
                var runs = new List<Run>();
                for (var p = doc.ContentStart; p != null; p = p.GetNextContextPosition(LogicalDirection.Forward))
                    if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.ElementStart &&
                        p.GetAdjacentElement(LogicalDirection.Forward) is Run run) runs.Add(run);
                var apply = factor != 1 && box.Text.Length <= 512 &&
                    box.Text.All(ch => (ch == '\n' || !char.IsControl(ch)) && !char.IsSurrogate(ch) &&
                        char.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) &&
                    string.Concat(runs.Select(r => r.Text)) == box.Text.Replace("\n","");
                var pending = new List<(Run Run, TextEffectCollection Effects)>();
                if (apply && multiple) input.UpdateLayout();
                double extra = 0;
                int lineStart = -1;
                foreach (var run in runs)
                {
                    if (!apply)
                    {
                        if (run.TextEffects is { Count: > 0 }) run.ClearValue(TextElement.TextEffectsProperty);
                        continue;
                    }
                    var effects = new TextEffectCollection();
                    var at = doc.ContentStart.GetOffsetToPosition(run.ContentStart);
                    for (int i=0; i<run.Text.Length; i++)
                    {
                        if (multiple && run.ContentStart.GetPositionAtOffset(i, LogicalDirection.Forward) is { HasValidLayout:true } atChar &&
                            atChar.GetLineStartPosition(0) is { } start)
                        {
                            var paragraph = doc.ContentStart.GetOffsetToPosition(start);
                            if (paragraph != lineStart) { lineStart = paragraph; extra = 0; }
                        }
                        var shift = new MatrixTransform(1 / factor, 0, 0, 1, extra / factor, 0);
                        effects.Add(new TextEffect(shift,null,null,at+i,1));
                        extra += box.Tracking * run.FontSize;
                    }
                    effects.Freeze();
                    pending.Add((run,effects));
                }
                foreach (var item in pending) item.Run.TextEffects = item.Effects;
            }
            finally { _formatting = formatting; }
        }));
        return factor;
    }
}
