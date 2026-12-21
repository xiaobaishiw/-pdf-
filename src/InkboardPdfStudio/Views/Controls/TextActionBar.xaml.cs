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
    private void Edit(object sender, RoutedEventArgs e) => Request(false);
    private void ConvertInPlace(object sender, RoutedEventArgs e) => Request(true);
    private void Request(bool convert)
    {
        if (Editor is not { } vm) return;
        if (vm is { CanRequestScanEdit: true, HasUncertainText: true, ActiveTextRange.Lines.Count: 1 } && vm.HasOcrSelection &&
            vm.ActiveTextRange.Atoms.Average(a => a.Confidence) < .82)
            OcrProofPanel.Review.Execute(convert, this);
        else if (convert) vm.ConvertSelectedToTextBox();
        else vm.EditSelectedText();
    }
    private void CopyAsBox(object sender, RoutedEventArgs e) => Editor?.CopySelectedToTextBox();
    private void Correct(object sender, RoutedEventArgs e) => OcrProofPanel.Review.Execute(false, this);
}
