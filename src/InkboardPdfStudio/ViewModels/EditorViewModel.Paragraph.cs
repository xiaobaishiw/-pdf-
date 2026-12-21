using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    public bool CanFlowParagraph => _boxDraft is { } box && PdfParagraphs.CanFlow(box);
    public bool CanFitParagraph => _boxDraft is { Text.Length: <= 100000 } box && !string.IsNullOrWhiteSpace(box.Text)
        && !CanFitOriginalWidth;

    internal bool FlowParagraph()
    {
        if (IsApplyingEdit || _transformStart != null || _boxDraft is not { } draft || !CanFlowParagraph) return false;
        var (box, start, length) = PdfParagraphs.Flow(draft, InitialCharacter, InitialLength);
        if (box == draft)
        {
            Notice("没有可合并的换行。可跨行选择正文，或单击段内后重排整段。", 4500);
            return false;
        }
        var before = CaptureDraft();
        RestoreDraft(before with { Box = box, Start = start, Length = length, ManualWidth = true });
        RecordDraftStep(before);
        Notice("已按框宽重排 · 拖动左右边框可调整行宽 · Ctrl+Z 撤回");
        return true;
    }

    internal bool SetCharacterSpacing(double? em)
    {
        if (IsApplyingEdit || _transformStart != null || _boxDraft is not { } draft ||
            em.HasValue && em is not (>= -.032 and <= .155)) return false;
        var amount = em ?? _editTarget?.TextBox?.TrackingEm ?? 0;
        if (draft.TrackingEm == amount) return false;
        var before = CaptureDraft();
        var next = FitSingleLine(draft with { TrackingEm = amount });
        RestoreDraft(before with { Box = next, Bounds = next.Bounds });
        RecordDraftStep(before);
        return true;
    }

    internal bool SetParagraphSpacing(double? multiplier)
    {
        if (IsApplyingEdit || _transformStart != null || _boxDraft is not { } draft ||
            multiplier.HasValue && multiplier is not (>= 1.16 and <= 3)) return false;
        var spacing = multiplier.HasValue ? Math.Round(draft.Style.Size * multiplier.Value, 2)
            : _editTarget?.TextBox?.LineSpacing;
        if (draft.LineSpacing == spacing) return false;
        var before = CaptureDraft();
        RestoreDraft(before with { Box = draft with { LineSpacing = spacing } });
        RecordDraftStep(before);
        return true;
    }

    internal async Task<string?> MeasureParagraphAsync()
    {
        if (_boxDraft is not { } draft || string.IsNullOrWhiteSpace(draft.Text)) return null;
        try
        {
            var layout = await Task.Run(() => PdfTextLayout.Create(draft, new PdfEditFonts()));
            if (_boxDraft != draft) return null;
            return $"{layout.RowCount} 行 · 预计占高 {layout.Height:0.#} 磅" +
                (layout.Height > draft.Height + .05 ? " · 应用时会增高" : "");
        }
        catch (Exception ex)
        {
            return ex is InvalidDataException ? ex.Message : "暂时无法测量排版";
        }
    }

    internal async Task<bool> FitParagraphAsync(double minimum = 8)
    {
        if (!CanFitParagraph || IsApplyingEdit || _transformStart != null || _boxDraft is not { } draft ||
            _editTarget is not { } target || PageSpace(draft.PageNumber) is not { } page) return false;
        var version = _documentVersion;
        bool Current() => version == _documentVersion && _editTarget == target && _boxDraft == draft &&
            !IsApplyingEdit && _transformStart == null;
        try
        {
            var source = target.TextBox ?? draft;
            var fitted = await Task.Run(() => FitParagraph(draft,
                draft.Rotation == 0 ? source.Bounds : source.LocalBounds, page));
            if (!Current()) return false;
            if (!AllowSmallerType(draft, fitted, minimum)) return false;
            if (draft == fitted)
            {
                Notice("段落已在框内，无需缩小。");
                return true;
            }
            var before = CaptureDraft();
            RestoreDraft(before with { Box = fitted, Bounds = fitted.Bounds, ManualWidth = true });
            RecordDraftStep(before);
            Notice($"已适应原框 · 正文字号 {fitted.Style.Size:0.##} 磅 · Ctrl+Z 撤回");
            return true;
        }
        catch (Exception ex)
        {
            if (Current()) Notice(ex is InvalidDataException ? ex.Message : "无法在原框内排下文字，请手动调整行宽或字号。");
            return false;
        }
    }

    // Use actual painted extents, including styled runs, underline and leading.
    // Never silently shrink a paragraph while the user is typing or saving.
    internal static PdfTextBox FitParagraph(PdfTextBox draft, Rect original, PageCoordinates page)
    {
        var fonts = new PdfEditFonts();
        if (draft.Rotation != 0)
        {
            var plain = draft with { Rotation = 0, X = 512, Y = 512 };
            var local = FitParagraph(plain,original,new PageCoordinates(0,0,1024+original.Width,1024+original.Height,0));
            var frame = draft.Reframe(new(0,0,local.Width,local.Height));
            var result = local with { X = frame.X, Y = frame.Y, Rotation = draft.Rotation };
            PdfTextLayout.Create(result,fonts).CheckPage(page,result);
            return result;
        }
        var box = draft with
        {
            Width = Math.Min(original.Width, page.Size.Width - draft.X),
            Height = Math.Min(original.Height, page.Size.Height - draft.Y)
        };
        if (box.Width < 1 || box.Height < 1) throw new InvalidDataException("请先把文本框移回页面内。");
        PdfTextBox? Attempt(PdfTextBox candidate)
        {
            try
            {
                var layout = PdfTextLayout.Create(candidate, fonts);
                // When a Chinese run is moved up to the first row of a Latin
                // paragraph its ascent may exceed the original baseline.
                if (layout.PaintedAreas.Count > 0)
                {
                    var rise = candidate.Y - layout.PaintedAreas.Min(area => area.Top);
                    if (rise > .05)
                    {
                        candidate = candidate with { FirstBaseline = layout.FirstBaseline + rise };
                        layout = PdfTextLayout.Create(candidate, fonts);
                    }
                }
                if (layout.Height > candidate.Height + .05) return null;
                var limits = page.Bounds;
                limits.Inflate(.05, .05);
                return layout.PaintedAreas.All(area => limits.Contains(area) &&
                    area.Right <= candidate.Bounds.Right + .1 && area.Top >= candidate.Y - .1) ? candidate : null;
            }
            catch (InvalidDataException) { return null; }
        }
        if (Attempt(box) is { } current) return current;
        var minSize = Math.Min(box.Style.Size, box.Formatting.Select(s => s.Style.Size).DefaultIfEmpty(box.Style.Size).Min());
        double low = 1 / minSize, high = 1;
        PdfTextBox? best = null;
        for (int i = 0; i < 13 && low <= high; i++)
        {
            double ratio = i == 0 ? low : (low + high) * .5;
            PdfTextStyle Scale(PdfTextStyle style) =>
                style with { Size = Math.Max(1, Math.Floor(style.Size * ratio * 100) / 100) };
            var candidate = box with
            {
                Style = Scale(box.Style),
                Formatting = box.Formatting.Select(run => run with { Style = Scale(run.Style) }).ToArray(),
                FirstBaseline = box.FirstBaseline * ratio,
                LineSpacing = box.LineSpacing * ratio
            };
            if (Attempt(candidate) is { } fitted)
            {
                best = fitted;
                low = ratio;
            }
            else
            {
                if (i == 0) break;
                high = ratio;
            }
        }
        return best ?? throw new InvalidDataException("原框空间不足或字体无法显示。请加宽文本框或分段编辑。");
    }
}
