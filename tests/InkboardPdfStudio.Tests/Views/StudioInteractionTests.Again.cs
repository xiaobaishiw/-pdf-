using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseAgain(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        vm.OpenDocument(path);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        const string one = "复习卡一 · 指令寄存器保存什么？";
        const string two = "复习卡二 · 解释数据冒险。";
        const string other = "复习卡三 · 区分延迟和吞吐量。";
        StudioReviewItemsTests.AddComment(vm, one);
        TestAssert.True(vm.AddCommentAnnotation(new Point(173 * vm.PageScale, 419 * vm.PageScale), other) != null);
        vm.CreateTextComment();
        vm.CloseCommentEditor();
        vm.SelectPage(2);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        StudioReviewItemsTests.AddComment(vm, two);
        TestAssert.True(await vm.SaveDocumentAsync());
        vm.SelectPage(1);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        var before = File.ReadAllBytes(path);
        var job = vm.ActiveRecognition;
        var study = layout.Study;
        async Task Open()
        {
            await InvokeButton(layout, "查看重点");
            await study.ActiveNotes;
            await Settle();
        }
        async Task Filter()
        {
            ((IToggleProvider)new CheckBoxAutomationPeer(study.OnlyAgain)).Toggle();
            await Settle();
        }
        ReviewItem[] Rows() => study.Notes.Items.Cast<ReviewItem>().ToArray();
        int Count() => study.ReviewFlags!.Count;
        async Task Flag(string text, bool wasSelected = false)
        {
            var index = Array.FindIndex(Rows(), row => row.Text == text);
            TestAssert.True(index >= 0);
            study.Notes.ScrollIntoView(study.Notes.Items[index]);
            await Settle();
            var container = (ListBoxItem)study.Notes.ItemContainerGenerator.ContainerFromIndex(index);
            await InvokeButton(container, wasSelected ? "移出再看清单" : "加入再看清单");
        }
        await Open();
        TestAssert.True(study.AgainBar.IsVisible && Count() == 0 && !study.OnlyAgain.IsEnabled);
        study.NoteQuery.Text = "复习卡";
        TestAssert.Equal(3, Rows().Length);
        await Flag(one);
        await Flag(two);
        TestAssert.True(Count() == 2 && study.OnlyAgain.IsEnabled && vm.CurrentPageNumber == 1);
        Capture(layout, "again-list");
        await Filter();
        TestAssert.True(study.OnlyAgain.IsChecked == true && Rows().Select(x => x.Text).SequenceEqual([one, two]));
        study.Notes.SelectedIndex = 1;
        await Settle();
        await Flag(one, true);
        TestAssert.True(study.Notes.SelectedIndex == 0 && ((ReviewItem)study.Notes.SelectedItem).Text == two && vm.CurrentPageNumber == 2);
        await Filter();
        await Flag(one);
        await Filter();
        study.NoteQuery.Text = "冒险";
        TestAssert.True(Rows().Single().Text == two && Count() == 2);
        study.NoteQuery.Clear();
        study.Ink.IsChecked = true;
        study.Ink.RaiseEvent(new RoutedEventArgs(RadioButton.ClickEvent));
        TestAssert.True(Rows().Length == 0 && Count() == 2 && !study.ReviewActions.IsEnabled);
        study.AllNotes.IsChecked = true;
        study.AllNotes.RaiseEvent(new RoutedEventArgs(RadioButton.ClickEvent));
        TestAssert.True(Rows().Length == 2);
        await InvokeButton(study, "清空");
        TestAssert.True(Count() == 0 && Rows().Length == 0 && study.OnlyAgain.IsEnabled && study.ReviewHint.Text.Contains("已空"));
        await InvokeButton(study, "恢复清单");
        TestAssert.True(Count() == 2 && Rows().Length == 2 && !vm.HasUnsavedChanges);
        var extract = Path.ChangeExtension(path,"md");
        vm.ShowExportDialog = d => { d.FileName = extract; return true; };
        await InvokeButton(study, "导出摘录");
        TestAssert.True(await study.ActiveReviewExport);
        var markdown = File.ReadAllText(extract);
        TestAssert.True(markdown.Contains("当前筛选") && markdown.Contains("指令寄存器") && markdown.Contains("数据冒险") &&
            !markdown.Contains("吞吐量"));
        await InvokeButton(study, "开始复习");
        await InvokeButton(study, "记住了");
        TestAssert.True(study.RoundQuote.Text == two && vm.CurrentPageNumber == 2);
        StudioReviewItemsTests.AddInk(vm, y: 380);
        await study.ActiveNotes;
        await Settle();
        TestAssert.True(study.RoundBody.IsVisible && study.RoundIndex.Text == "2 / 2" && study.RoundQuote.Text == two);
        await InvokeButton(study, "复习上一步");
        TestAssert.True(study.RoundQuote.Text == one);
        await InvokeButton(study, "再看");
        await InvokeButton(study, "记住了");
        await InvokeButton(study, "返回列表");
        TestAssert.True(Count() == 1 && Rows().Single().Text == one);
        TestAssert.True(vm.Undo());
        await study.ActiveNotes;
        await Settle();
        TestAssert.True(!vm.HasUnsavedChanges && Count() == 1 && Rows().Single().Text == one);
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        window.Width = 908;
        window.Height = 625;
        await Settle();
        Capture(layout, "again-filter-night");
        await InvokeButton(study, "导出复习讲义");
        TestAssert.True(study.HandoutPages.Text.Contains("1 页") && !study.HandoutPages.Text.Contains('2'));
        await InvokeButton(study, "收起讲义选项");
        await Flag(one, true);
        TestAssert.True(Count() == 0 && Rows().Length == 0);
        await Filter();
        var focus = Array.FindIndex(Rows(), row => row.Text == two);
        study.Notes.SelectedIndex = focus;
        await Settle();
        var evt = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(study)!, 0, Key.Space)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        study.Notes.RaiseEvent(evt);
        TestAssert.True(evt.Handled && Count() == 1 && study.Notes.SelectedIndex == focus);
        study.Close();
        await Open();
        TestAssert.True(Count() == 1 && study.OnlyAgain.IsChecked == false);
        await Filter();
        TestAssert.True(Rows().Single().Text == two && vm.ActiveRecognition == job);
        study.Close();
        TestAssert.True(FileContent.Matches(path, before) && !vm.HasUnsavedChanges);
        vm.OpenDocument(path);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Open();
        TestAssert.True(Count() == 0 && !study.OnlyAgain.IsEnabled && FileContent.Matches(path, before));
        Console.WriteLine("PASS AGAIN WPF menu and bookmark controls, space, scoped filters, Markdown, handout pages, clear/restore, back, ink, sidebar reopen, document reset, no OCR or PDF write");
    }
}
