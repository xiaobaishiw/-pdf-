using System.Diagnostics;
using System.IO;
using System.Windows;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseSpeed(EditorLayout layout,EditorViewModel vm,string folder)
    {
        var path=Path.Combine(folder,"save-working.pdf");
        StudioObjectTests.Make(path);
        vm.OpenDocument(path);vm.SelectTool(EditorToolKind.Select);await vm.EnsureCurrentPagePreviewLoadedAsync();
        vm.EnterPdfEditing();await vm.ActiveEditLoad;await Settle();
        var item=vm.EditBlocks.Single(b=>b.TextBox?.Text=="Original A");
        TestAssert.True(vm.SelectEditBlock(item));await Settle();
        var style=vm.BoxDraft!.Style;
        for(int i=0;i<8;i++)vm.UpdateDraft("Stage "+i,style);
        await WaitUntil(()=>vm.ChecksStarted>0,"debounced preflight");
        var first=await vm.CompareEditAsync(default);
        TestAssert.True(vm.ChecksStarted==1,"Preflight did not coalesce typing");
        vm.UpdateDraft("Latest",style);
        TestAssert.True(!first.Apply());
        var timer=Stopwatch.StartNew();
        var save=vm.SaveDocumentAsync();
        long blocked=timer.ElapsedMilliseconds;
        TestAssert.True(!save.IsCompleted && vm.IsSaving,"UI did not yield during draft save");
        TestAssert.True(await save && vm.ChecksStarted==2 && !vm.IsSaving && !vm.HasUnsavedChanges);
        await vm.ContentPreview;await vm.ActiveEditLoad;await Settle();
        Capture(layout,"speed-save");
        TestAssert.True(vm.Undo());await vm.ContentPreview;await vm.ActiveEditLoad;await Settle();
        TestAssert.True(vm.Redo());await vm.ContentPreview;await vm.ActiveEditLoad;await Settle();
        TestAssert.True(!vm.HasUnsavedChanges);
        vm.FinishEditing();vm.OpenDocument(path);
        TestAssert.True(vm.Studio.Boxes.Single().Text=="Latest");
        Console.WriteLine($"SPEED WPF first UI yield={blocked}ms coalesced=8 stale preview rejected; saved live draft undo/redo and reopen OK");
    }
}
