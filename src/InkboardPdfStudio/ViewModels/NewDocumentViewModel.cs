using System.Windows.Media;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;

namespace InkboardPdfStudio.ViewModels;

public sealed class NewDocumentViewModel : ObservableObject
{
    private NewDocumentKind _selectedKind = NewDocumentKind.Pdf;
    private string _selectedPaper = "A4";
    private bool _isLandscape;
    private double _pageWidth = 595;
    private double _pageHeight = 842;
    private double _margin = 36;
    private string _pdfBackgroundColor = "#FFFFFF";
    private string _whiteboardBackgroundColor = "#F9FAFC";
    private WhiteboardBackgroundPattern _whiteboardPattern = WhiteboardBackgroundPattern.Dots;

    public NewDocumentViewModel()
    {
        SelectKindCommand = new RelayCommand(value => SelectedKind = value is NewDocumentKind kind ? kind : NewDocumentKind.Pdf);
        SelectPaperCommand = new RelayCommand(value => SelectPaper(value?.ToString()));
        SetOrientationCommand = new RelayCommand(value => IsLandscape = value is true or "Landscape");
        SelectPdfColorCommand = new RelayCommand(value => PdfBackgroundColor = value?.ToString() ?? PdfBackgroundColor);
        SelectWhiteboardColorCommand = new RelayCommand(value => WhiteboardBackgroundColor = value?.ToString() ?? WhiteboardBackgroundColor);
        SelectPatternCommand = new RelayCommand(value =>
        {
            if (value is WhiteboardBackgroundPattern pattern) WhiteboardPattern = pattern;
        });
    }

    public RelayCommand SelectKindCommand { get; }
    public RelayCommand SelectPaperCommand { get; }
    public RelayCommand SetOrientationCommand { get; }
    public RelayCommand SelectPdfColorCommand { get; }
    public RelayCommand SelectWhiteboardColorCommand { get; }
    public RelayCommand SelectPatternCommand { get; }

    public NewDocumentKind SelectedKind
    {
        get => _selectedKind;
        set
        {
            if (SetProperty(ref _selectedKind, value))
            {
                RaisePropertyChanged(nameof(IsPdf));
                RaisePropertyChanged(nameof(IsWhiteboard));
                RaisePropertyChanged(nameof(DialogTitle));
                RaisePropertyChanged(nameof(PreviewBackground));
            }
        }
    }

    public bool IsPdf => SelectedKind == NewDocumentKind.Pdf;
    public bool IsWhiteboard => SelectedKind == NewDocumentKind.Whiteboard;
    public string DialogTitle => IsPdf ? "新建空白 PDF" : "新建无限白板";

    public string SelectedPaper { get => _selectedPaper; private set => SetProperty(ref _selectedPaper, value); }
    public bool IsLandscape
    {
        get => _isLandscape;
        set
        {
            if (SetProperty(ref _isLandscape, value) && SelectedPaper != "自定义") ApplyPaperSize();
        }
    }
    public double PageWidth { get => _pageWidth; set => SetProperty(ref _pageWidth, Math.Clamp(value, 144, 2880)); }
    public double PageHeight { get => _pageHeight; set => SetProperty(ref _pageHeight, Math.Clamp(value, 144, 2880)); }
    public double Margin { get => _margin; set => SetProperty(ref _margin, Math.Clamp(value, 0, 144)); }
    public string PdfBackgroundColor
    {
        get => _pdfBackgroundColor;
        set
        {
            if (SetProperty(ref _pdfBackgroundColor, value)) RaisePropertyChanged(nameof(PreviewBackground));
        }
    }

    public string WhiteboardBackgroundColor
    {
        get => _whiteboardBackgroundColor;
        set
        {
            if (SetProperty(ref _whiteboardBackgroundColor, value)) RaisePropertyChanged(nameof(PreviewBackground));
        }
    }
    public WhiteboardBackgroundPattern WhiteboardPattern { get => _whiteboardPattern; set => SetProperty(ref _whiteboardPattern, value); }

    public Brush PreviewBackground
    {
        get
        {
            var value = IsPdf ? PdfBackgroundColor : WhiteboardBackgroundColor;
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        }
    }

    public PdfCreationOptions ToPdfOptions() => new(PageWidth, PageHeight, PdfBackgroundColor, Margin);
    public WhiteboardCreationOptions ToWhiteboardOptions() => new(WhiteboardBackgroundColor, WhiteboardPattern);

    private void SelectPaper(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        SelectedPaper = name;
        ApplyPaperSize();
    }

    private void ApplyPaperSize()
    {
        var portrait = SelectedPaper switch
        {
            "A5" => (420d, 595d),
            "Letter" => (612d, 792d),
            "方形" => (720d, 720d),
            "自定义" => (PageWidth, PageHeight),
            _ => (595d, 842d),
        };
        PageWidth = IsLandscape ? portrait.Item2 : portrait.Item1;
        PageHeight = IsLandscape ? portrait.Item1 : portrait.Item2;
    }
}
