using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Models;
using System.Text.Json.Serialization;
using System.Windows.Ink;

namespace InkboardPdfStudio.Services;

public sealed class DocumentSession : ObservableObject
{
    private string _title = "No document loaded";
    private string? _filePath;
    private int _pageCount;
    private int _currentPage = 1;
    private bool _hasPendingInk;
    private bool _hasCommittedInk;
    private bool _hasUnsavedChanges;
    private bool _hasPendingSourcePdfEdits;
    private double _zoomFactor = 1.0;
    private string? _currentSessionPath;
    private WorkspaceMode _workspaceMode = WorkspaceMode.PdfMarkup;
    private ShellMode _shellMode = ShellMode.Professional;
    private bool _isActive;

    public string Title
    {
        get => _title;
        set
        {
            if (SetProperty(ref _title, string.IsNullOrWhiteSpace(value) ? "No document loaded" : value))
            {
                RaisePropertyChanged(nameof(TabLabel));
                RaisePropertyChanged(nameof(TabTooltip));
            }
        }
    }

    public string? FilePath
    {
        get => _filePath;
        set
        {
            if (SetProperty(ref _filePath, value))
            {
                RaisePropertyChanged(nameof(TabTooltip));
            }
        }
    }

    public int PageCount
    {
        get => _pageCount;
        set => SetProperty(ref _pageCount, Math.Max(0, value));
    }

    public int CurrentPage
    {
        get => _currentPage;
        set => SetProperty(ref _currentPage, Math.Max(1, value));
    }

    public bool HasPendingInk
    {
        get => _hasPendingInk;
        set => SetProperty(ref _hasPendingInk, value);
    }

    public bool HasCommittedInk
    {
        get => _hasCommittedInk;
        set => SetProperty(ref _hasCommittedInk, value);
    }

    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        set
        {
            if (SetProperty(ref _hasUnsavedChanges, value))
            {
                RaisePropertyChanged(nameof(TabLabel));
            }
        }
    }

    public bool HasPendingSourcePdfEdits
    {
        get => _hasPendingSourcePdfEdits;
        set
        {
            if (SetProperty(ref _hasPendingSourcePdfEdits, value))
            {
                RaisePropertyChanged(nameof(TabLabel));
            }
        }
    }

    public double ZoomFactor
    {
        get => _zoomFactor;
        set => SetProperty(ref _zoomFactor, Math.Clamp(value, 0.2, 4.0));
    }

    public string? CurrentSessionPath
    {
        get => _currentSessionPath;
        set => SetProperty(ref _currentSessionPath, value);
    }

    public WorkspaceMode WorkspaceMode
    {
        get => _workspaceMode;
        set => SetProperty(ref _workspaceMode, value);
    }

    public ShellMode ShellMode
    {
        get => _shellMode;
        set => SetProperty(ref _shellMode, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    public Dictionary<int, CanvasWorkspaceState> RuntimePdfPageStates { get; } = new();

    public CanvasWorkspaceState RuntimeWhiteboardState { get; } = new()
    {
        SurfaceWidth = 2200,
        SurfaceHeight = 1600
    };

    public Dictionary<int, CanvasStateData> PdfPageStates { get; set; } = new();

    public CanvasStateData WhiteboardState { get; set; } = new();

    [JsonIgnore]
    public string TabLabel => string.IsNullOrWhiteSpace(Title)
        ? "Untitled"
        : HasUnsavedChanges || HasPendingSourcePdfEdits
            ? $"{Title} *"
            : Title;

    [JsonIgnore]
    public string TabTooltip => string.IsNullOrWhiteSpace(FilePath) ? Title : FilePath;
}
