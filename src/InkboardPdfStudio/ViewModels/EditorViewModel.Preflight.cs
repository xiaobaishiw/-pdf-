using System.Threading;
using System.Windows.Media;
using System.Windows.Threading;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.ViewModels;

public sealed partial class EditorViewModel
{
    // No page, path or PDF identity alone is a sufficient cache key. A result
    // may only be reused while all the original immutable inputs are current.
    private sealed class PendingWork(PendingEdit key)
    {
        internal PendingEdit Key { get; }=key;
        internal CancellationTokenSource Stop { get; }=new();
        internal Task<PreparedEdit>? Check { get; set; }
        internal TaskCompletionSource Requested { get; }=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal WeakReference<ImageSource>? Before {get;set;}
        internal WeakReference<ImageSource>? After {get;set;}
    }

    private PendingWork? _pendingWork;
    private readonly SemaphoreSlim _checkSlot=new(1,1);
    internal int ChecksStarted {get;private set;}

    private void DropPendingWork()
    {
        if(_pendingWork is not { } old)return;
        _pendingWork=null;
        old.Stop.Cancel();
        if(old.Check is not {IsCompleted:false} task)old.Stop.Dispose();
        else _=task.ContinueWith(_=>old.Stop.Dispose(),TaskScheduler.Default);
    }

    private void PrepareWhenIdle()
    {
        DropPendingWork();
        if(!_draftChanged || _transformStart!=null || !IsPdfEditing || IsApplyingEdit || IsSaving ||
            !_blocksReady.IsCompletedSuccessfully || _editTarget==null ||
            _editSource?.EngineDocument is not {Content.Length:<=32*1024*1024} ||
            _boxDraft is { } box && (box.Text.Length>8000 || string.IsNullOrWhiteSpace(box.Text)) ||
            SynchronizationContext.Current is not DispatcherSynchronizationContext)return;
        var memory=GC.GetGCMemoryInfo();
        if(memory.MemoryLoadBytes>0 && memory.TotalAvailableMemoryBytes-memory.MemoryLoadBytes<768L*1024*1024)return;
        StartCheck(CaptureEdit(_editTarget),true);
    }

    private PendingWork StartCheck(PendingEdit pending,bool defer)
    {
        if(_pendingWork is { } active && StillEditing(active.Key))
        {
            if(!defer)active.Requested.TrySetResult();
            return active;
        }
        DropPendingWork();
        var job=new PendingWork(pending);
        _pendingWork=job;
        job.Check=ComputeAsync(pending,false,_editBlocks,job.Stop.Token,defer?job:null);
        // An idle forecast can fail harmlessly. Display the same failure only
        // if the user actually asks to compare or commit that exact draft.
        _=job.Check.ContinueWith(t=>{_=t.Exception;},CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        return job;
    }

    private async Task<PreparedEdit> ComputeAsync(PendingEdit pending,bool deleting,
        IReadOnlyList<PdfEditBlock> blocks,CancellationToken token,PendingWork? delay=null)
    {
        if(delay!=null)
        {
            await Task.WhenAny(delay.Requested.Task,Task.Delay(420,token));
            token.ThrowIfCancellationRequested();
        }
        await _checkSlot.WaitAsync(token);
        try
        {
            ChecksStarted++;
            return await Task.Run(()=>PrepareEdit(pending.Source.EngineDocument!,pending.State,pending.Target,
                pending.Draft,pending.Bounds,deleting,blocks,pending.Previous,token),token).ConfigureAwait(false);
        }
        finally{_checkSlot.Release();}
    }

    private PreparedEdit? ReadyResult() =>
        _pendingWork is {Check.IsCompletedSuccessfully:true} active && StillEditing(active.Key)
            ? active.Check.Result:null;
}
