using System.IO;
using System.Windows;
using System.Windows.Controls;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseTypeset(EditorLayout layout,EditorViewModel vm,string folder)
    {
        var path=Path.Combine(folder,"work.pdf");
        using(var pdf=new iText.Kernel.Pdf.PdfDocument(new iText.Kernel.Pdf.PdfWriter(path)))
            pdf.AddNewPage(new iText.Kernel.Geom.PageSize(762,420));
        vm.OpenDocument(path);vm.SelectTool(InkboardPdfStudio.Editor.Core.EditorToolKind.Select);
        await vm.EnsureCurrentPagePreviewLoadedAsync();await Settle();
        vm.EnterPdfEditing();
        await vm.ActiveEditLoad;await Settle();
        TestAssert.True(vm.IsPdfEditing,vm.RecognitionMessage);
        vm.BeginAddText("Quick list\nReview changes");vm.PlaceText(new(352,103));
        await Settle();
        var bar=Find<PdfEditBar>(layout).Single(b=>b.IsVisible);
        var menu=(FrameworkElement)bar.ParagraphPopup.Child;
        var control=Find<RichTextBox>(Find<PdfEditSurface>(layout).Single(s=>s.IsVisible)).Single();
        async Task Choose(string value)
        {
            await bar.UpdateParagraphInfoAsync();
            menu.Measure(new Size(450,640));menu.Arrange(new Rect(menu.DesiredSize));menu.UpdateLayout();
            var button=Find<Button>(menu).Single(b=>Equals(b.Content,value));
            TestAssert.True(button.IsEnabled && button.ActualWidth>22,value);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Settle();
        }
        await Choose("居中");
        TestAssert.True(vm.BoxDraft!.ParagraphStyle.Alignment==PdfParagraphAlignment.Center);
        await Choose("首行 0 字");await Choose("段前 0 磅");
        await Choose("10 磅");
        Capture(menu,"typeset");
        control.SelectAll();await Settle();
        await Choose("编号");
        TestAssert.True(vm.BoxDraft!.Text=="1. Quick list\n2. Review changes",vm.BoxDraft.Text);
        TestAssert.True(vm.Undo() && vm.Redo());await Settle();
        Capture(layout,"typeset-inline");
        await Choose("取消列表");
        TestAssert.True(vm.BoxDraft!.Text=="Quick list\nReview changes",vm.BoxDraft.Text);
        vm.SetDraftSelection(10,0);
        await Choose("拆分文本框");
        TestAssert.True(vm.BoxDraft!.SplitAt==10 && await vm.ApplyEditAsync(),vm.RecognitionMessage);
        await vm.ContentPreview;await vm.ActiveEditLoad;await Settle();
        var item=vm.EditBlocks.Single(b=>b.TextBox?.Text=="Quick list");
        TestAssert.True(vm.SelectEditBlock(item));await Settle();
        await Choose("合并下方框");
        TestAssert.True(vm.BoxDraft!.Text=="Quick list\nReview changes" && await vm.ApplyEditAsync(),vm.RecognitionMessage);
        await vm.ContentPreview;
        TestAssert.True(vm.Studio.Boxes.Count==1 && vm.Undo() && vm.Studio.Boxes.Count==2 && vm.Redo());
        await vm.ContentPreview;
        vm.SaveDocument();vm.FinishEditing();
        vm.OpenDocument(path);
        TestAssert.True(vm.Studio.Boxes.Single().ParagraphStyle==new PdfParagraphStyle(PdfParagraphAlignment.Center,1,3));
        Console.WriteLine("TYPESET WPF inline alignment, spacing, lists, split, merge, undo, redo and reopen OK");
    }
}
