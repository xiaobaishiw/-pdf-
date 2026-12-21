using System.Windows;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.PdfEngine;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    internal event EventHandler? ReadingJumpStarting;

    internal PageLink? LinkAt(int page, Point position, Size view)
    {
        if (!IsPdfDocument || IsPdfEditing || IsChoosingOcrArea || InputTool != EditorToolKind.Select ||
            _currentDocument?.EngineDocument is not { } doc || page < 1 || page > doc.PageCount ||
            !(view.Width > 0 && view.Height > 0)) return null;
        var layout = doc.PageLayouts[page - 1];
        if (layout.Links.Length == 0) return null;
        var local = layout.Coordinates.FromView(position, view);
        PageLink? found = null;
        foreach (var link in layout.Links)
        {
            if (!link.Contains(local)) continue;
            if (found != null && found.Target != link.Target) return null;
            found = link;
        }
        return found;
    }

    internal async Task<DocumentContents?> ReadContentsAsync(CancellationToken token)
    {
        if (_currentDocument?.EngineDocument is not { } source || !IsPdfDocument) return null;
        var contents = await Task.Run(() => DocumentContents.Read(source, token), token);
        token.ThrowIfCancellationRequested();
        return ReferenceEquals(source, _currentDocument?.EngineDocument) ? contents : null;
    }

    internal async Task<ContentsEntry?> ReadPagePreviewAsync(int number, CancellationToken token)
    {
        if (_currentDocument?.EngineDocument is not { } source || number < 1 || number > source.PageCount) return null;
        await _restoreOcr.WaitAsync(token);
        token.ThrowIfCancellationRequested();
        if (!ReferenceEquals(source, _currentDocument?.EngineDocument)) return null;
        if (!source.PageLayouts[number - 1].HasNativeText && !HasAdditionalText(number))
            return new($"第 {number} 页", number);
        var index = await ReadTextPageAsync(number, token);
        return ReferenceEquals(source, _currentDocument?.EngineDocument) ? DocumentContents.PagePreview(number, index) : null;
    }
}
