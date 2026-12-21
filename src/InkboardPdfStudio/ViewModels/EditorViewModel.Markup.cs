using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private PdfStudioState _studio = PdfStudioState.Empty;
    private string? _activeMarkId;
    private Color _lastMarkColor = Color.FromRgb(255, 211, 59);

    public PdfStudioState Studio => _studio;
    public PdfTextMark? ActiveMark => _activeMarkId is null ? null : _studio.Marks.FirstOrDefault(m => m.Id == _activeMarkId);
    public bool HasActiveMark => ActiveMark is not null;
    public bool ShowTextBar => (HasTextRange || HasActiveMark) && IsPdfDocument;
    public Brush LastMarkBrush => new SolidColorBrush(_lastMarkColor);

    internal PageCoordinates? PageSpace(int page) =>
        _currentDocument?.EngineDocument is { } doc && page >= 1 && page <= doc.PageCount
            ? doc.PageLayouts[page - 1].Coordinates : null;

    private void MarkStateChanged()
    {
        RaisePropertyChanged(nameof(Studio));
        RaisePropertyChanged(nameof(HasActiveMark));
        RaisePropertyChanged(nameof(ActiveMark));
        RaisePropertyChanged(nameof(ShowTextBar));
        RaisePropertyChanged(nameof(LastMarkBrush));
    }

    partial void ResetStudio()
    {
        _studio = PdfStudioState.Empty;
        _activeMarkId = null;
        MarkStateChanged();
        ResetEditing();
    }

    partial void ResetEditing();
    partial void StudioBoxesChanged(PdfStudioState previous);

    private void RestoreStudio(PdfStudioState? state)
    {
        var old = _studio;
        _studio = state ?? PdfStudioState.Empty;
        _activeMarkId = null;
        if (!old.SamePageContent(_studio)) StudioBoxesChanged(old);
        MarkStateChanged();
        NotifyTextSurface();
    }

    private void CommitStudio(PdfStudioState next, string? action = null)
    {
        if (!HasDocument || !IsPdfDocument || next == _studio) return;
        var previous = _studio;
        BeginHistoryTransaction();
        try
        {
            _studio = next;
            MarkDocumentDirty();
            if (!previous.SamePageContent(_studio)) StudioBoxesChanged(previous);
        }
        finally { FinishHistoryTransaction(true, action); }
        MarkStateChanged();
        NotifyTextSurface();
    }

    public void ApplyTextMark(PdfTextMarkKind kind, Color? selectedColor = null)
    {
        if (!CanModifyPdf()) return;
        var selected = _activeRange;
        if (selected is null && ActiveMark is null) return;
        var color = selectedColor ?? (ActiveMark is { } active
            ? active.Color : kind == PdfTextMarkKind.Highlight ? _lastMarkColor : Color.FromRgb(36, 116, 221));
        color.A = kind == PdfTextMarkKind.Highlight ? (byte)112 : (byte)255;
        if (kind == PdfTextMarkKind.Highlight)
            _lastMarkColor = Color.FromRgb(color.R, color.G, color.B);
        if (ActiveMark is { } current)
        {
            if (current.Color == color && current.Kind == kind) return;
            CommitStudio(_studio with
            {
                Marks = _studio.Marks.Select(m => m.Id == current.Id
                ? m with { Color = color, Kind = kind } : m).ToArray()
            });
            return;
        }
        if (selected is null) return;
        var mark = PdfTextMark.Create(selected.PageNumber, kind, color, _rangeSpace, selected.Quads);
        if (selected.OnInsertedImage)
        {
            var ids = selected.Atoms.Select(a => a.ObjectId).Distinct().ToArray();
            if (ids.Length != 1 || GetOcrImages(selected.PageNumber).FirstOrDefault(i => i.Id == ids[0]) is not { } picture)
            {
                Notice("请分别标记可移动图片和页面中的文字，标记才能跟随图片移动");
                return;
            }
            mark = mark.Attach(picture.Id, picture.Box, picture.Angle, _rangeSpace);
        }
        var match = _studio.Marks.FirstOrDefault(m => m.PageNumber == mark.PageNumber &&
            m.Kind == mark.Kind && m.Points.SequenceEqual(mark.Points));
        ClearTextRange();
        _activeMarkId = match?.Id ?? mark.Id;
        if (match is null) CommitStudio(_studio with { Marks = [.. _studio.Marks, mark] });
        else if (match.Color != color)
            CommitStudio(_studio with { Marks = _studio.Marks.Select(m => m.Id == match.Id ? m with { Color = color } : m).ToArray() });
        else NotifyTextSurface();
    }

    public bool TrySelectMark(int page, Point position, Size view)
    {
        if (PageSpace(page) is not { } space || view.Width <= 0 || view.Height <= 0) return false;
        var point = space.FromView(position, view);
        var hit = _studio.Marks.LastOrDefault(m => m.PageNumber == page && m.Quads(space).Any(q => q.Contains(point, 1)));
        if (hit is null) return false;
        ClearTextRange();
        _activeMarkId = hit.Id;
        _lastMarkColor = Color.FromRgb(hit.Color.R, hit.Color.G, hit.Color.B);
        NotifyTextSurface();
        return true;
    }

    public void DeleteTextMark()
    {
        if (ActiveMark is not { } mark || !CanModifyPdf()) return;
        _activeMarkId = null;
        CommitStudio(_studio with { Marks = _studio.Marks.Where(m => m.Id != mark.Id).ToArray() });
    }

    private void PictureGeometryChanged(ImageAnnotationViewModel image)
    {
        if (!IsPdfDocument || _isRestoringHistory || PageSpace(image.PageNumber) is not { } space ||
            !_studio.Marks.Any(m => m.PictureId == image.ImageId)) return;
        var bounds = new Rect(image.BaseX, image.BaseY, image.BaseWidth, image.BaseHeight);
        _studio = _studio with
        {
            Marks = _studio.Marks.Select(m => m.PictureId == image.ImageId && m.PageNumber == image.PageNumber
            ? m.Reposition(bounds, image.Rotation, space) : m).ToArray()
        };
        NotifyTextSurface();
    }

    private void PicturesChanged(int page, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
    {
        if (!IsPdfDocument) return;
        InvalidateTextIndex(page);
        if (args.NewItems != null)
            foreach (var image in args.NewItems.OfType<ImageAnnotationViewModel>()) TrackImageAnnotation(image);
        if (args.OldItems != null)
            foreach (var image in args.OldItems.OfType<ImageAnnotationViewModel>())
                if (_trackedImages.Remove(image)) image.PropertyChanged -= ImageAnnotation_PropertyChanged;
        if (_activeRange?.PageNumber == page) ClearTextRange();
        if (!_isRestoringHistory && args.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Add &&
            _studio.Marks.Any(m => m.PageNumber == page && m.PictureId != null))
        {
            var ids = GetOcrImages(page).Select(i => i.Id).ToHashSet();
            _studio = _studio with
            {
                Marks = _studio.Marks.Where(m => m.PageNumber != page || m.PictureId == null ||
                ids.Contains(m.PictureId)).ToArray()
            };
            NotifyTextSurface();
        }
    }
}
