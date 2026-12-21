using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseAgainCache(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        var study = layout.Study;
        var store = Path.Combine(Path.GetDirectoryName(path)!, "again-record");
        AppContext.SetData("Inkboard.ReviewAgainPath", store);
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        const string question = "复习清单 · 取指后下一步是什么？";
        StudioReviewItemsTests.AddComment(vm, question);
        await InvokeButton(layout, "查看重点");
        await study.ActiveNotes;
        await Settle();
        TestAssert.True(study.KeepAgain.IsVisible && study.KeepAgain.IsEnabled && study.KeepAgain.IsChecked == false);
        async Task Opt()
        {
            ((IToggleProvider)new CheckBoxAutomationPeer(study.KeepAgain)).Toggle();
            TestAssert.True(await vm.ActiveAgainWrite, vm.AgainStatus);
            await Settle();
        }
        async Task Reopen(string pdf)
        {
            study.Close();
            vm.OpenDocument(pdf);
            await vm.EnsureCurrentPagePreviewLoadedAsync();
            await vm.ActiveOcrCache;
            await InvokeButton(layout, "查看重点");
            await study.ActiveNotes;
            await Settle();
        }
        study.NoteQuery.Text = "复习清单";
        await InvokeButton(study, "加入再看清单");
        TestAssert.True(!Directory.Exists(store));
        await Opt();
        TestAssert.True(study.KeepAgain.IsChecked == true && study.AgainHint.Text.Contains("保存文档") &&
            vm.HasUnsavedChanges && !Directory.Exists(store));
        Capture(layout,"again-before-save");
        TestAssert.True(await vm.SaveDocumentAsync() && await vm.ActiveAgainWrite, vm.AgainStatus);
        await Settle();
        TestAssert.True(!vm.HasUnsavedChanges && !study.AgainHint.IsVisible &&
            Directory.GetFiles(store,"*.ibagain").Length == 1);
        var bytes = File.ReadAllBytes(path);
        await Reopen(path);
        TestAssert.True(study.KeepAgain.IsChecked == true && study.ReviewFlags?.Count == 1 && study.OnlyAgain.IsEnabled);
        ((IToggleProvider)new CheckBoxAutomationPeer(study.OnlyAgain)).Toggle();
        await Settle();
        TestAssert.True(study.Notes.Items.Cast<ReviewItem>().Single().Text == question);
        window.Width = 908;
        window.Height = 625;
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        await Settle();
        Capture(layout,"again-reopened-night");
        await InvokeButton(study, "开始复习");
        await InvokeButton(study, "记住了");
        await InvokeButton(study, "复习上一步");
        await InvokeButton(study, "再看");
        await InvokeButton(study, "返回列表");
        await Reopen(path);
        TestAssert.True(study.KeepAgain.IsChecked == true && study.ReviewFlags?.Count == 1);
        await Opt();
        TestAssert.True(study.KeepAgain.IsChecked == false && study.ReviewFlags?.Count == 1 &&
            Directory.GetFiles(store,"*.ibagain").Length == 0);
        await Reopen(path);
        TestAssert.True(study.KeepAgain.IsChecked == false && study.ReviewFlags?.Count == 0);
        await Opt();
        var file = Directory.GetFiles(store,"*.ibagain").Single();
        study.Close();
        File.WriteAllBytes(file, [1, 2, 3]);
        await Reopen(path);
        TestAssert.True(study.KeepAgain.IsChecked == false && study.ForgetOldAgain.IsVisible &&
            study.AgainHint.Text.Contains("无法") && !vm.HasUnsavedChanges);
        Capture(layout,"again-invalid-night");
        await InvokeButton(study, "删除旧记录");
        TestAssert.True(await vm.ActiveAgainWrite && !File.Exists(file) && !study.ForgetOldAgain.IsVisible);
        TestAssert.True(!vm.HasUnsavedChanges && FileContent.Matches(path,bytes));
        Console.WriteLine("PASS AGAIN CACHE WPF opt in, save pending, close, reopen, filter, rating back, immediate reopen, opt out, invalid record removal, PDF unchanged");
    }
}
