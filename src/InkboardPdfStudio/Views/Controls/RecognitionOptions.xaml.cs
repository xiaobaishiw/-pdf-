using System.Windows;
using System.Windows.Controls;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class RecognitionOptions : UserControl
{
    public RecognitionOptions()
    {
        InitializeComponent();
        Options.Opened += async (_, _) =>
        {
            if (DataContext is not EditorViewModel vm) return;
            RefreshOptions(vm);
            // Opening the menu while the encrypted record is being read used
            // to leave a stale unchecked item until the next menu opening.
            var restore = vm.OcrRestore;
            if (restore.IsCompleted) return;
            await restore;
            if (Options.IsOpen && DataContext == vm) RefreshOptions(vm);
        };
    }

    private void RefreshOptions(EditorViewModel vm)
    {
        foreach (var item in Orientation.Items.OfType<MenuItem>())
            item.IsChecked = int.TryParse(item.Tag as string, out var direction) && direction == vm.OcrOrientation;
        foreach (var item in Options.Items.OfType<MenuItem>().Where(m => m.Tag is not null || m == Orientation || m == SearchExport))
            item.IsEnabled = vm.HasDocument && !vm.IsOcrBusy && !vm.IsExporting &&
                (!vm.IsPdfEditing || item.Tag as string == "clear");
        var ready = vm.PagesWithOcrText;
        CopyScope.Header = $"保留全部 {vm.TotalPages} 页和批注";
        SearchExport.IsEnabled &= vm.IsPdfDocument;
        ExportReady.IsEnabled = vm.OcrRestore.IsCompleted && ready > 0;
        ExportReady.InputGestureText = !vm.OcrRestore.IsCompleted ? "读取中…" : ready > 0 ? $"{ready} 页" : "";
        ExportReady.ToolTip = ready == 0
            ? "先识别需要的页面或区域。也可以选择识别全部后导出。"
            : $"只写入已有的 {ready} 页识别结果，不识别其他区域。遮挡下的文字仍可能被复制，分享前请检查。插入的图片将合入页面。";
        Review.IsEnabled &= vm.CanReviewRecognized;
        Review.ToolTip = vm.RememberedPageCount == 0 ? "先识别文字，再逐行核对存疑字符。" :
            $"从当前页开始，检查已识别的 {vm.RememberedPageCount} 页，不会重新识别整页。";
        Remember.IsEnabled &= vm.CanRememberOcr;
        Remember.IsChecked = vm.RememberOcrResults;
        Remember.InputGestureText = !vm.OcrRestore.IsCompleted ? "读取中…" :
            vm.RememberOcrResults && vm.RememberedPageCount > 0 ? $"{vm.RememberedPageCount} 页" : "";
        Remember.ToolTip = vm.OcrCacheHint;
        ClearResults.Header = vm.HasStoredOcr ? "清除识别结果和本机记录" : "清除临时结果";
    }

    private void OpenOptions(object sender, RoutedEventArgs e)
    {
        Options.PlacementTarget = (Button)sender;
        Options.IsOpen = true;
    }

    private void SetOrientation(object sender, RoutedEventArgs e)
    {
        if (DataContext is EditorViewModel vm && sender is MenuItem item && int.TryParse(item.Tag as string, out var direction))
        {
            vm.OcrOrientation = direction;
            vm.Notice("已调整阅读方向，下次识别时生效");
        }
    }

    private async void Choose(object sender, RoutedEventArgs e)
    {
        if (DataContext is not EditorViewModel vm || sender is not MenuItem item) return;
        switch (item.Tag as string)
        {
            case "find": System.Windows.Input.ApplicationCommands.Find.Execute(null, this); break;
            case "review": OcrProofPanel.ReviewPages.Execute(null, this); break;
            case "current": vm.StartRecognition([vm.CurrentPageNumber]); break;
            case "retry": vm.StartRecognition([vm.CurrentPageNumber], true); break;
            case "region": vm.ChooseOcrArea(); break;
            case "retryRegion": vm.ChooseOcrArea(force: true); break;
            case "remember":
                await vm.SetRememberOcrAsync(item.IsChecked);
                if (DataContext == vm) RefreshOptions(vm);
                break;
            case "clear": vm.ClearRecognition(); break;
            case "range":
                IReadOnlyList<int> pages = [];
                var prompt = new TextPrompt(this, "指定识别页码", $"共 {vm.TotalPages} 页。用逗号分隔单页或范围，例如 1-3, 5, 8。",
                    vm.CurrentPageNumber.ToString(), "开始识别", s =>
                    {
                        try { pages = EditorViewModel.ParsePageRange(s, vm.TotalPages); return null; }
                        catch (FormatException error) { return error.Message; }
                    });
                if (prompt.ShowDialog() == true) vm.StartRecognition(pages);
                break;
            case "all": vm.StartRecognition(Enumerable.Range(1, vm.TotalPages)); break;
            case "export": vm.ChooseSearchableCopy(recognizeAll: true); break;
            case "exportAvailable": vm.ChooseSearchableCopy(recognizeAll: false); break;
        }
    }
}
