using System.Windows.Media;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed class ColorSlotViewModel : ObservableObject
{
    private Color _color;
    private bool _isSelected;

    public ColorSlotViewModel(Guid id, Color color, bool isSelected = false)
    {
        Id = id;
        _color = color;
        _isSelected = isSelected;
    }

    public Guid Id { get; }

    public Color Color
    {
        get => _color;
        set
        {
            if (SetProperty(ref _color, value))
            {
                RaisePropertyChanged(nameof(ColorBrush));
            }
        }
    }

    public SolidColorBrush ColorBrush => new(Color);

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}
