using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class TextActionBar : UserControl
{
    public TextActionBar() => InitializeComponent();

    private EditorViewModel? Editor => DataContext as EditorViewModel;
    private void ChooseColor(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Content: Ellipse { Fill: SolidColorBrush brush } } && Editor is { } vm)
            vm.ApplyTextMark(vm.ActiveMark?.Kind ?? PdfTextMarkKind.Highlight, brush.Color);
    }

    private void Highlight(object sender, RoutedEventArgs e) => Editor?.ApplyTextMark(PdfTextMarkKind.Highlight);
    private void Underline(object sender, RoutedEventArgs e) => Editor?.ApplyTextMark(PdfTextMarkKind.Underline);
    private void Strike(object sender, RoutedEventArgs e) => Editor?.ApplyTextMark(PdfTextMarkKind.StrikeOut);
    private void Remove(object sender, RoutedEventArgs e) => Editor?.DeleteTextMark();
    private void Dismiss(object sender, RoutedEventArgs e) => Editor?.ClearTextRange();
    private void Edit(object sender, RoutedEventArgs e) => Editor?.EditSelectedText();

    private void ConvertInPlace(object sender, RoutedEventArgs e) => Editor?.ConvertSelectedToTextBox();
    private void CopyAsBox(object sender, RoutedEventArgs e) => Editor?.CopySelectedToTextBox();

    private void Correct(object sender, RoutedEventArgs e)
    {
        if (Editor is not { ActiveTextRange: { } selected } vm) return;
        if (selected.Lines.Count != 1 || selected.Atoms.Any(a => !a.IsOcr))
        {
            vm.Notice("请在 PDF 图片中拖选一行识别文字进行校对");
            return;
        }
        var prompt = new TextPrompt(this, "校对识别文字", "用于复制和导出可搜索副本。原图保持不变，关闭文档后清除临时结果。",
            selected.Text, "应用", s => string.IsNullOrWhiteSpace(s) || s.Contains('\n') ? "请填写一行文字。" : null);
        if (prompt.ShowDialog() == true && prompt.Value != selected.Text && !vm.CorrectOcrSelection(prompt.Value))
            vm.Notice("选区已改变，请重新选择一行识别文字");
    }
}
