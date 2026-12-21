using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.PdfEngine;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    private sealed record RenderedContent(PdfEngineDocument Source, WeakReference<PdfStudioState> Key, byte[] Data);
    private readonly List<RenderedContent> _recentContent = [];
    internal int ContentReuseCount { get; private set; }

    // Undo and redo restore immutable snapshots. Reuse only the verified PDF
    // for exactly that graph. Marks are applied separately from page content.
    private void RememberRendered(PdfEngineDocument source,PdfStudioState state,byte[] data)
    {
        if(ReferenceEquals(source.Content,data))return;
        const int limit=36*1024*1024;
        var memory=GC.GetGCMemoryInfo();
        if(data.Length>limit || (memory.MemoryLoadBytes>0 &&
            memory.TotalAvailableMemoryBytes-memory.MemoryLoadBytes<1024L*1024*1024))
        {
            _recentContent.Clear();return;
        }
        _recentContent.RemoveAll(entry=>!ReferenceEquals(entry.Source,source) || !entry.Key.TryGetTarget(out var key)
            || key.SamePageContent(state) || ReferenceEquals(entry.Data,data));
        _recentContent.Insert(0,new(source,new(state),data));
        int budget=limit;
        for(int i=0;i<_recentContent.Count;i++)
            if(i>=3 || (budget-=_recentContent[i].Data.Length)<0)
            {
                _recentContent.RemoveRange(i,_recentContent.Count-i);break;
            }
    }

    private byte[]? ReusableContent(PdfEngineDocument source,PdfStudioState state)
    {
        foreach(var item in _recentContent)
            if(ReferenceEquals(item.Source,source) && item.Key.TryGetTarget(out var key) && key.SamePageContent(state))
            {
                ContentReuseCount++;
                return item.Data;
            }
        return null;
    }
}
