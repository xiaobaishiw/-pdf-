using System.IO;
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
        if (_manualLineWidth || box.ParagraphStyle.Wrap || _editTarget is not { TextBox: { } original } target ||
            target.SourceLines.Count > 1 || box.LineSpacing != null || box.Text.Length > 2048 ||
            box.Text.Contains('\n') || original.Text.Contains('\n') || box.Text.Length == 0 ||
            target.SourceLines.Count == 0 && box.Height > original.Style.Size * 1.72 ||
            PageSpace(box.PageNumber) is not { } space || !double.IsFinite(box.Style.Size) ||
            box.Style.Size is < 1 or > 512) return box;
        var room = box.Rotation == 0 ? space.Size.Width - box.X : AvailableLineWidth(box, space);
        var minimum = Math.Min(original.Width, room);
        PdfTextBox Resize(double w) => Math.Abs(box.Width - w) < .001 ? box : box.Reframe(new(0, 0, w, box.Height));
        if (box.Text == original.Text && box.Style == original.Style && box.TrackingEm == original.TrackingEm && box.Paragraph == original.Paragraph &&
            box.Formatting.SequenceEqual(original.Formatting))
            return Resize(minimum);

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
        var width = Math.Ceiling((ink.WidthIncludingTrailingWhitespace + box.ExtraAdvance) * box.WidthScale + Math.Max(1.5, box.Style.Size * .08));
        if (box.Rotation != 0)
            return Resize(Math.Max(minimum, Math.Min(width, room)));
        if (target.ScanChange?.Fragment is { } fragment)
        {
            foreach (var occupied in fragment.ProtectedInk)
                if (occupied.Bottom > box.Y && occupied.Top < box.Y + box.Height && occupied.Left >= box.X + minimum - .5)
                    room = Math.Min(room, occupied.Left - box.X - .5);
        }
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

    private double AvailableLineWidth(PdfTextBox box, PageCoordinates page)
    {
        var axes = box.Axes;
        var room = page.Size.Width + page.Size.Height;
        foreach (var corner in new[] { box.Origin, box.PagePoint(new(0, box.Height)) })
        {
            if (axes.C > 0) room = Math.Min(room, (page.Size.Width - corner.X) / axes.C);
            if (axes.C < 0) room = Math.Min(room, -corner.X / axes.C);
            if (axes.S > 0) room = Math.Min(room, (page.Size.Height - corner.Y) / axes.S);
            if (axes.S < 0) room = Math.Min(room, -corner.Y / axes.S);
        }
        var origin = axes.Align(box.Origin);
        if (_editTarget?.ScanChange?.Fragment is { } fragment)
        {
            foreach (var occupied in fragment.ProtectedInk)
            {
                var local = axes.Align(occupied);
                local.Offset(-origin.X, -origin.Y);
                if (local.Bottom <= 0 || local.Top >= box.Height || local.Left < box.Width - .5) continue;
                room = Math.Min(room, local.Left - .5);
            }
        }
        foreach (var other in _editBlocks)
        {
            if (other.Id == _editTarget?.Id || other.Kind == PdfBlockKind.Scan) continue;
            foreach (var occupied in other.Occupied)
            {
                var local = axes.Align(occupied);
                local.Offset(-origin.X, -origin.Y);
                if (local.Bottom <= 0 || local.Top >= box.Height || local.Left < box.Width - .5) continue;
                room = Math.Min(room, local.Left - 1);
            }
        }
        return Math.Max(box.Width, room);
    }

    public bool CanFitOriginalWidth => _editTarget is { TextBox: { } original, SourceLines.Count: <= 1 } &&
        !original.Text.Contains('\n') && original.LineSpacing == null && _boxDraft is { } draft &&
        draft.Text.Length <= 2048 && !string.IsNullOrWhiteSpace(draft.Text) && !draft.Text.Contains('\n');

    // Only an explicit request may change the type size. Measure with the same
    // fonts and glyph advances as the PDF writer. A delayed measurement must
    // never replace subsequent keystrokes, an undo or a different document.
    internal async Task<bool> FitOriginalWidthAsync(double minimum = 8)
    {
        if (!CanFitOriginalWidth || IsApplyingEdit || _transformStart != null || _boxDraft is not { } draft ||
            _editTarget?.TextBox is not { } source || PageSpace(draft.PageNumber) is not { } space) return false;
        var target = _editTarget;
        var left = 0d;
        var right = space.Size.Width;
        if (draft.Rotation == 0 && target.ScanChange?.Fragment is { } fragment && draft.Bounds.IntersectsWith(source.Bounds))
        {
            var center = source.X + source.Width / 2;
            foreach (var neighbour in fragment.ProtectedInk)
            {
                if (neighbour.Bottom <= draft.Y || neighbour.Top >= draft.Y + draft.Height) continue;
                if (neighbour.Right < center) left = Math.Max(left, neighbour.Right + .12);
                if (neighbour.Left > center) right = Math.Min(right, neighbour.Left - .12);
            }
        }
        var version = _documentVersion;
        bool Current() => version == _documentVersion && ReferenceEquals(target, _editTarget) &&
            ReferenceEquals(draft, _boxDraft) && !IsApplyingEdit && _transformStart == null;
        PdfTextBox fitted;
        try
        {
            fitted = await Task.Run(() => FitWidth(draft, source.Width, space, left, right));
        }
        catch (Exception e)
        {
            if (Current()) Notice(e is InvalidDataException ? e.Message : "暂时无法测量这行文字，请手动调整字号。");
            return false;
        }
        if (!Current()) return false;
        if (!AllowSmallerType(draft, fitted, minimum)) return false;
        if (fitted == draft)
        {
            Notice("文字已在原行宽内。");
            return true;
        }
        var before = CaptureDraft();
        RestoreDraft(before with { Box = fitted, Bounds = fitted.Bounds, ManualWidth = true });
        RecordDraftStep(before);
        Notice(fitted.Style.Size < 8 && fitted.Style.Size < draft.Style.Size
            ? $"已缩至 {fitted.Style.Size:0.##} 磅，字号较小。可加宽文本框或按 Ctrl+Z 撤回。"
            : "已适应原行宽 · Ctrl+Z 撤回");
        return true;
    }

    private static PdfTextBox FitWidth(PdfTextBox draft, double requested, PageCoordinates space, double left, double right)
    {
        if (draft.Rotation != 0)
        {
            // Perform font measurements in script coordinates and restore the
            // baseline anchor before testing the physical page boundaries.
            var plain = draft with { Rotation = 0, X = 512, Y = 512 };
            var localPage = new PageCoordinates(0, 0, 1024 + requested, 1024 + draft.Height, 0);
            var local = FitWidth(plain, requested, localPage, 0, localPage.Width);
            var frame = draft.Reframe(new(local.X - plain.X, local.Y - plain.Y, local.Width, local.Height));
            var result = frame with { Style = local.Style, Formatting = local.Formatting };
            PdfTextLayout.Create(result, new PdfEditFonts()).CheckPage(space, result);
            return result;
        }
        var width = Math.Min(requested, space.Size.Width - draft.X);
        if (width < 1) throw new InvalidDataException("请先把文本框移回页面内。");
        var fonts = new PdfEditFonts();
        var natural = PdfTextLayout.Create(draft with { Width = 10_000_000, Paragraph = draft.ParagraphStyle with { Alignment = PdfParagraphAlignment.Left } }, fonts);
        var ink = natural.PaintedAreas.Aggregate(Rect.Empty, Rect.Union);
        var length = Math.Max(natural.Width, ink.Right - draft.X);
        var move = Math.Max(0, left - ink.Left);
        if (length <= width + .04 && ink.Right + move <= right && natural.Height <= draft.Height + .05)
            return draft with { Width = Math.Min(width, space.Size.Width - draft.X - move), X = draft.X + move };
        var available = Math.Min(width, right - Math.Max(left, draft.X));
        if (available < 1) throw new InvalidDataException("相邻文字之间空间不足，请先移动文本框。");

        // Keep the baseline and the proportions of styled runs. Verify actual
        // wrapping and overhang after rounding instead of relying on estimates.
        var ratio = Math.Min(1, Math.Min((available - .1) / Math.Max(.01, length),
            draft.Height / Math.Max(.01, natural.Height)));
        for (int attempt = 0; attempt < 6; attempt++, ratio *= .98)
        {
            PdfTextStyle Smaller(PdfTextStyle style)
            {
                var size = Math.Floor(style.Size * ratio * 100) / 100;
                if (size < 1) throw new InvalidDataException("文字太长，缩到最小字号仍放不下。请加宽文本框或分行编辑。");
                return style with { Size = size };
            }
            var box = draft with
            {
                Width = width,
                Style = Smaller(draft.Style),
                Formatting = draft.Formatting.Select(run => run with { Style = Smaller(run.Style) }).ToArray()
            };
            var layout = PdfTextLayout.Create(box, fonts);
            if (layout.RowCount != 1 || layout.Height > box.Height + .05 ||
                layout.PaintedAreas.Any(r => r.Right > box.X + width + .05)) continue;
            ink = layout.PaintedAreas.Aggregate(Rect.Empty, Rect.Union);
            move = Math.Max(0, left - ink.Left);
            if (ink.Right + move > right) continue;
            var delta = Math.Max(0, Math.Min(natural.FirstBaseline - layout.FirstBaseline, draft.Height - layout.Height));
            box = box with
            {
                X = draft.X + move, Width = Math.Min(width, space.Size.Width - draft.X - move),
                Y = draft.Y + delta, Height = draft.Height - delta
            };
            layout = PdfTextLayout.Create(box, fonts);
            layout.CheckPage(space, box);
            return box;
        }
        throw new InvalidDataException("这一行无法适应原宽，请调整字号或加宽文本框。");
    }
}
