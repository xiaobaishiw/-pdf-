using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseReview(Window window, EditorLayout layout, string path, string home)
    {
        var ocr = new StudioAreaSelectionTests.CountingOcr { Confidence=.65, Glyph=new Rect(51,216,23.5,26) };
        var vm = StudioReopenTests.Create(ocr);
        AppContext.SetData("Inkboard.VersionsPath",Path.Combine(home,"checkpoints"));
        layout.DataContext=vm;
        vm.OpenDocument(path);
        vm.SelectTool(EditorToolKind.Select);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        var proof = layout.Proof;
        async Task Review()
        {
            var split = Find<RecognitionOptions>(layout).Single(c=>c.IsVisible);
            await InvokeButton(split,"识别范围和导出");
            var menu = Find<Button>(split).Single().ContextMenu!;
            var entry = menu.Items.OfType<MenuItem>().Single(i=>Equals(i.Tag,"review"));
            TestAssert.True(menu.IsVisible && entry.IsEnabled);
            entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,entry));
            menu.IsOpen=false;
            await proof.ActiveReview;
            await Settle();
        }
        async Task Done()
        {
            await proof.ActiveReview;
            await Settle();
            await vm.ActiveOcrCache;
        }
        await InvokeButton(layout,"识别文字");
        await vm.ActiveRecognition;
        TestAssert.True(ocr.Calls==1 && vm.RememberedPageCount==1);
        TestAssert.True(await vm.SetRememberOcrAsync(true));
        TestAssert.True(await vm.SetLocalVersionsAsync(true));
        await vm.CopyPageTransactionalAsync(1,1);
        TestAssert.True(vm.CurrentPageNumber==2 && vm.RememberOcrResults && vm.RememberedPageCount==2,
            "copy should preserve both caches");
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        var saved = File.ReadAllBytes(path);
        await Review();
        TestAssert.True(proof.IsVisible && vm.CurrentPageNumber==2 && proof.Magnifier.Source!=null &&
            proof.Cues.Data!=null && proof.ValueField.Text=="离线识别中文" && ocr.Calls==1, "review did not start on current page");
        Capture(layout,"review-next");
        await InvokeButton(proof,"排除误识别");
        await Done();
        TestAssert.True(proof.IsVisible && vm.CurrentPageNumber == 1 && !vm.HasAdditionalText(2));
        await InvokeButton(proof,"跳过此行");
        await Done();
        TestAssert.True(!proof.IsVisible && vm.RecognitionMessage.Contains("排除 1 行") && vm.RecognitionMessage.Contains("跳过 1 行"));
        TestAssert.True(vm.Undo() && vm.HasAdditionalText(2));
        TestAssert.True(vm.Redo() && !vm.HasAdditionalText(2));
        TestAssert.True(vm.Undo() && vm.HasAdditionalText(2));
        vm.SelectPage(2);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Review();
        TestAssert.True(proof.IsVisible && proof.ValueField.Text == "离线识别中文");
        await InvokeButton(proof,"跳过此行");
        await Done();
        TestAssert.True(proof.IsVisible && vm.CurrentPageNumber==1 && vm.ReadHistory()!.Position==0);
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        await Settle();
        Capture(layout,"review-night");
        proof.ValueField.Text="离线识别汉字";
        await InvokeButton(proof,"确认并继续");
        await Done();
        TestAssert.True(!proof.IsVisible && !vm.HasUnsavedChanges && vm.ReadHistory()!.Position==1);
        TestAssert.True(vm.Undo());await vm.ActiveOcrCache;
        TestAssert.True((await vm.ReadTextPageAsync(1))!.Lines.Any(l=>l.Text=="离线识别中文"));
        TestAssert.True(vm.Redo());await vm.ActiveOcrCache;
        TestAssert.True((await vm.ReadTextPageAsync(1))!.Lines.Any(l=>l.Text=="离线识别汉字"));
        TestAssert.True((await vm.ReadTextPageAsync(2))!.Lines.Any(l=>l.Text=="离线识别中文"));
        await Review();
        TestAssert.True(proof.IsVisible && vm.CurrentPageNumber==2 && proof.Cues.Data!=null);
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(proof)!, 0, Key.Escape)
            { RoutedEvent=Keyboard.PreviewKeyDownEvent };
        proof.RaiseEvent(key);
        await Settle();
        TestAssert.True(!proof.IsVisible && vm.ReadHistory()!.Position==1);
        await Review();
        await InvokeButton(proof,"确认并继续");
        await Done();
        TestAssert.True(!proof.IsVisible && vm.ReadHistory()!.Position==2);
        TestAssert.True(saved.SequenceEqual(File.ReadAllBytes(path)) && ocr.Calls==1 && !vm.HasUnsavedChanges);
        await Review();
        TestAssert.True(!proof.IsVisible && vm.RecognitionMessage.Contains("没有需要"));
        await vm.MovePageTransactionalAsync(2,1);
        await vm.AddWhiteMarginAsync(43,"left",System.Windows.Media.Colors.White,true);
        vm.OpenDocument(path);
        await vm.ActiveOcrCache; await vm.ActiveVersions;
        var index=(await vm.ReadTextPageAsync(2))!;
        TestAssert.True(vm.RememberOcrResults && vm.RememberedPageCount==2 &&
            index.Lines.Any(l=>l.Text=="离线识别汉字" && Math.Abs(l.Bounds.X-94)<.6 && l.Atoms.All(a=>a.Corrected)),
            "annotations moved but OCR did not");
        vm.StartRecognition([1,2]);await vm.ActiveRecognition;
        TestAssert.True(ocr.Calls==1 && !vm.IsOcrBusy);
        var folder = (string)AppContext.GetData("Inkboard.OcrCachePath")!;
        var prefix = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())));
        string[] Archives() => Directory.GetFiles(folder,prefix+".*.ivocr");
        var primary = Path.Combine(folder,prefix+".ibocr");
        var latest = File.ReadAllBytes(primary);
        TestAssert.Equal(3,Archives().Length);
        foreach(var encrypted in Archives())
            TestAssert.True(File.ReadAllBytes(encrypted).AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes("离线识别"))<0);
        async Task SavedPoint(bool undo,int page,double x)
        {
            TestAssert.True(undo ? vm.Undo() : vm.Redo());
            TestAssert.True(await vm.ActiveVersionSwitch,vm.RecognitionMessage);
            await vm.ActiveOcrCache;
            var text = await vm.ReadTextPageAsync(page);
            TestAssert.True(vm.RememberOcrResults && vm.RememberedPageCount==2 &&
                text!.Lines.Any(l=>l.Text=="离线识别汉字" && Math.Abs(l.Bounds.X-x)<.6 && l.Atoms.All(a=>a.Corrected)),
                $"missing historical OCR for page {page} at {x}, count {vm.RememberedPageCount}");
            TestAssert.True(ocr.Calls==1 && latest.SequenceEqual(File.ReadAllBytes(primary)));
        }
        await SavedPoint(true,2,51);
        await SavedPoint(true,1,51);
        await SavedPoint(false,2,51);
        await SavedPoint(false,2,94);
        TestAssert.True(await vm.SetLocalVersionsAsync(false));
        TestAssert.True(Archives().Length==0 && vm.RememberOcrResults && latest.SequenceEqual(File.ReadAllBytes(primary)));
        TestAssert.True(await vm.SetLocalVersionsAsync(true));
        await vm.AddWhiteMarginAsync(12,"left",System.Windows.Media.Colors.White,true);
        TestAssert.True(Archives().Length==1 && vm.RememberOcrResults);
        TestAssert.True(vm.Undo() && await vm.ActiveVersionSwitch);
        TestAssert.True(vm.RememberedPageCount==2);
        vm.ClearRecognition();
        await vm.ActiveOcrCache;
        TestAssert.True(Archives().Length==0 && !File.Exists(primary) && !vm.RememberOcrResults);
        TestAssert.True(vm.Redo() && await vm.ActiveVersionSwitch);
        TestAssert.True(vm.RememberedPageCount==0 && !vm.RememberOcrResults && ocr.Calls==1);
        Console.WriteLine("REVIEW saved points matched corrected words and geometry on two undo and two redo steps. Clearing history preserved active OCR. Clearing recognition removed archived and live results.");
        ThemeManager.Shared.SetMode(AppThemeMode.Light);
        await Settle();
        Console.WriteLine("REVIEW WPF counted OCR calls=1. Cloned page, skipped item, corrected text, undo/redo, Esc, confirm unchanged, cold recognition after reorder & margin, no rescans");
    }
}
