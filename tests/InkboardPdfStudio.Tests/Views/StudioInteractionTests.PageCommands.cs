using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExercisePageCommands(EditorLayout layout,EditorViewModel vm,string folder)
    {
        AppContext.SetData("Inkboard.VersionsPath",Path.Combine(folder,"history-disabled"));
        var path=Path.Combine(folder,"page-grid.pdf");
        StudioPageRevisionTests.WithNotes(path);
        vm.OpenDocument(path);
        await vm.ActiveOcrCache;
        await vm.ActiveVersions;
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        vm.SetPageDisplayMode(PageDisplayMode.SinglePage);
        vm.SelectedRibbonTab=EditorRibbonTab.Page;
        await Settle();
        var operations=0;
        var locked=0;
        vm.PropertyChanged+=(_,e)=>
        {
            if(e.PropertyName!=nameof(vm.IsPageOperationInProgress) || !vm.IsPageOperationInProgress) return;
            operations++;
            if(!vm.CanUndo && !vm.CanRedo && !vm.Undo() && !vm.Redo()) locked++;
        };
        async Task Ready(int pages,int page)
        {
            await WaitUntil(()=>!vm.IsPageOperationInProgress && vm.TotalPages==pages && vm.CurrentPageNumber==page,"finish page mutation");
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await Settle();
            TestAssert.True(vm.CanUndo && !vm.HasUnsavedChanges && !vm.HasLocalVersions);
        }
        async Task History(bool undo, int pages)
        {
            vm.SelectedRibbonTab=EditorRibbonTab.Start;
            await Settle();
            await InvokeButton(layout,undo?"撤回":"重做");
            TestAssert.True(await vm.ActiveVersionSwitch,vm.RecognitionMessage);
            await Settle();
            TestAssert.Equal(pages,vm.TotalPages);
        }
        var width=vm.PageSpace(1)!.Value.Size.Width;
        await InvokeButton(layout,"新增页面");
        var add=Find<AddPageOverlay>(layout).Single(o=>o.IsVisible);
        await InvokeButton(add,"当前页");
        await Ready(3,2);
        TestAssert.True(vm.CurrentPageInkStrokes.Count==1 && vm.CurrentPageImageAnnotations.Count==1);
        await InvokeButton(layout,"加入白边");
        var margin=Find<WhiteMarginOverlay>(layout).Single(m=>m.IsVisible);
        margin.ScopeAll.IsChecked=true;
        margin.DirLeft.IsChecked=true;
        margin.MarginSizeBox.Text="36";
        await Settle();
        Capture(layout,"page-margin");
        await InvokeButton(margin,"应用白边");
        await Ready(3,2);
        TestAssert.True(Math.Abs(vm.PageSpace(2)!.Value.Size.Width-width-36)<.03);
        await InvokeButton(layout,"页面调整");
        var manager=Find<PageManagerOverlay>(layout).Single(m=>m.IsVisible);
        void Action(int page,string name)
        {
            var card=Find<Border>(manager).Single(c=>c.Name=="ThumbCard" &&
                c.DataContext is PageManagerItemViewModel item && item.PageNumber==page);
            var menu=card.ContextMenu!;
            menu.PlacementTarget=card;
            var entry=menu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,name));
            entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,entry));
        }
        Action(1,"复制");
        TestAssert.True(vm.CopiedPageNumber==1);
        Action(3,"粘贴");
        await Ready(4,4);
        TestAssert.True(vm.CurrentPageInkStrokes.Count==1 && vm.PageManagerItems.Count==4);
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        await Settle();
        Capture(layout,"page-grid");
        Action(2,"删除");
        await Ready(3,2);
        TestAssert.True(vm.PageManagerItems.Count==3 && vm.CurrentPageInkStrokes.Count==0);
        vm.CloseAllPopups();
        var after=File.ReadAllBytes(path);
        await History(true,4);
        TestAssert.True(vm.HasUnsavedChanges && vm.CopiedPageNumber==0);
        await History(true,3);
        await History(true,3);
        TestAssert.True(Math.Abs(vm.PageSpace(1)!.Value.Size.Width-width)<.03);
        await History(true,2);
        TestAssert.True(!vm.CanUndo && vm.CanRedo && after.SequenceEqual(File.ReadAllBytes(path)));
        await History(false,3);
        await History(false,3);
        await History(false,4);
        await History(false,3);
        TestAssert.True(!vm.HasUnsavedChanges && !vm.CanRedo && after.SequenceEqual(File.ReadAllBytes(path)));
        vm.SelectedRibbonTab=EditorRibbonTab.Page;
        await Settle();
        await InvokeButton(layout,"新增页面");
        await InvokeButton(add,"窄行纸");
        await Ready(4,3);
        TestAssert.True(locked==5 && operations==5 && !vm.HasLocalVersions && !vm.HasStoredOcr);
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        Console.WriteLine("PAGE WPF copy, margin, grid paste, delete, four undo and redo steps, ruled paper and command lock passed without local history");
    }
}
