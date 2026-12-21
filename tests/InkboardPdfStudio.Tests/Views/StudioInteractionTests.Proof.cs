using System.IO;
using System.Windows;
using System.Windows.Controls;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Tests.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseProof(Window window, EditorLayout layout, EditorViewModel vm, string path)
    {
        var pdf = StudioScanFixtures.Market(true, true).Pdf;
        File.WriteAllBytes(path,pdf);
        vm.OpenDocument(path);
        vm.SelectTool(EditorToolKind.Select);
        vm.SetPageDisplayMode(PageDisplayMode.SinglePage);
        window.Show();
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await vm.ActiveOcrCache;
        await Settle();
        await InvokeButton(layout,"识别文字");
        await vm.ActiveRecognition;
        var first = vm.ActiveRecognition;
        var panel = layout.Proof;
        var page = (await vm.ReadTextPageAsync(1))!;
        var source = page.Lines.Single(l=>l.Text==StudioScanFixtures.Heading);
        async Task Select(TextLine line)
        {
            await vm.SelectTextAsync(1,line.Atoms[0].Quad.Center,line.Atoms[^1].Quad.Center,page.Space.Size);
            await Settle();
            TestAssert.Equal(line.Text,vm.SelectedText);
        }
        TextActionBar Bar()=>Find<TextActionBar>(layout).Single(b=>b.IsVisible);
        await Select(source);
        await InvokeButton(Bar(),"校对");
        await panel.Pending;
        await Settle();
        TestAssert.True(panel.IsVisible && panel.Magnifier.Source!=null, panel.Loading.Text);
        TestAssert.Equal(source.Text,panel.ValueField.Text);
        Capture(layout,"proof-light");
        await InvokeButton(panel,"分离预览");
        await panel.Inspection;
        await Settle();
        TestAssert.True(panel.PaperButton.IsVisible && panel.Layer.Source!=null,panel.Status.Text);
        TestAssert.True(!vm.CanUndo && !vm.HasUnsavedChanges && vm.SelectedText==source.Text);
        Capture(layout,"separate-light");
        await InvokeButton(panel,"查看底图");
        Capture(layout,"separate-paper");
        await InvokeButton(panel,"返回原图");
        TestAssert.True(panel.Layer.Source==null && !panel.PaperButton.IsVisible);
        await InvokeButton(panel,"重读小字");
        await panel.Pending;
        TestAssert.True(panel.Recommendation.IsVisible,panel.Status.Text);
        TestAssert.True(panel.Suggestion.Text.Contains(source.Text),panel.Suggestion.Text);
        await InvokeButton(panel,"加宽");
        await InvokeButton(panel,"+1°");
        await InvokeButton(panel,"还原");
        ThemeManager.Shared.SetMode(AppThemeMode.Dark);
        await Settle();
        Capture(layout,"proof-dark");
        await InvokeButton(panel,"分离预览");
        await panel.Inspection;
        await Settle();
        Capture(layout,"separate-dark");
        panel.ValueField.Text="edited";
        TestAssert.True(panel.Layer.Source==null && !panel.PaperButton.IsVisible);
        panel.ValueField.Text=source.Text;
        await InvokeButton(panel,"取消");
        TestAssert.True(!panel.IsVisible && !vm.CanUndo);
        await InvokeButton(Bar(),"校对");
        await panel.Pending;
        await InvokeButton(panel,"排除误识别");
        await Settle();
        TestAssert.True(!panel.IsVisible && vm.CanUndo && !vm.HasTextRange && !vm.HasUnsavedChanges);
        TestAssert.True(!(await vm.ReadTextPageAsync(1))!.Lines.Any(l => l.Text == source.Text));
        TestAssert.True(vm.Undo() && (await vm.ReadTextPageAsync(1))!.Lines.Any(l => l.Text == source.Text));
        await Select(source);
        await InvokeButton(Bar(),"校对");
        await panel.Pending;
        await InvokeButton(panel,"确认识别无误");
        var after=(await vm.ReadTextPageAsync(1))!;
        var row=after.Lines.Single(l=>l.Text==source.Text);
        TestAssert.True(row.Atoms.All(a=>a.Corrected && a.Confidence==1) && source.Bounds==row.Bounds);
        TestAssert.True(vm.CanUndo && vm.HasTextRange && vm.SelectedText==row.Text);
        TestAssert.True(vm.Undo());
        TestAssert.True((await vm.ReadTextPageAsync(1))!.Lines.Single(l=>l.Text==source.Text).Atoms.All(a=>!a.Corrected));
        TestAssert.True(vm.Redo());
        await Select(row);
        await InvokeButton(Bar(),"校对");
        await panel.Pending;
        await InvokeButton(panel,"确认并编辑");
        await vm.ActiveEditLoad;
        await Settle();
        TestAssert.True(!panel.IsVisible && vm.BoxDraft?.Text==row.Text && vm.IsScanDraft, vm.RecognitionMessage);
        TestAssert.Same(first,vm.ActiveRecognition);
        TestAssert.True(File.ReadAllBytes(path).SequenceEqual(pdf));
        Console.WriteLine("PASS PROOF local crop, re-read, handles, light/dark, cancel, confirm, undo/redo and resume draft");
    }
}
