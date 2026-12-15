using System.ComponentModel;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.ViewModels;

public sealed class DocumentTabViewModel : ObservableObject, IDisposable
{
    private readonly EditorViewModel _editor;
    private bool _isActive;
    private bool _isLoaded;
    private bool _isLoading;

    public DocumentTabViewModel(Guid tabId, EditorViewModel editor)
    {
        TabId = tabId;
        _editor = editor;
        _editor.PropertyChanged += EditorOnPropertyChanged;
        _isLoaded = _editor.HasDocument;
    }

    public Guid TabId { get; }
    public EditorViewModel Editor => _editor;
    public string FilePath => _editor.DocumentPath;
    public string Title => _editor.DocumentTitle;
    public string DisplayTitle => IsLoading
        ? FormattableString.Invariant($"{Title} · 正在打开")
        : HasUnsavedChanges
            ? FormattableString.Invariant($"{Title} *")
            : Title;
    public bool HasUnsavedChanges => _editor.HasUnsavedChanges;
    public bool IsLoaded
    {
        get => _isLoaded;
        set => SetProperty(ref _isLoaded, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            if (SetProperty(ref _isLoading, value))
            {
                RaisePropertyChanged(nameof(DisplayTitle));
            }
        }
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }

    private void EditorOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EditorViewModel.DocumentPath) or nameof(EditorViewModel.DocumentTitle))
        {
            RaisePropertyChanged(nameof(FilePath));
            RaisePropertyChanged(nameof(Title));
            RaisePropertyChanged(nameof(DisplayTitle));
            return;
        }

        if (e.PropertyName is nameof(EditorViewModel.HasUnsavedChanges))
        {
            RaisePropertyChanged(nameof(HasUnsavedChanges));
            RaisePropertyChanged(nameof(DisplayTitle));
            return;
        }

        if (e.PropertyName is nameof(EditorViewModel.HasDocument))
        {
            IsLoaded = _editor.HasDocument;
        }
    }

    public void Dispose()
    {
        _editor.ReleaseTextSession();
        _editor.PropertyChanged -= EditorOnPropertyChanged;
    }
}
