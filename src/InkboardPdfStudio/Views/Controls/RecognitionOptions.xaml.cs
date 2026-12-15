using System.IO;
using System.Windows;
using System.Windows.Controls;
using InkboardPdfStudio.ViewModels;
using Microsoft.Win32;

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
        foreach (var item in Options.Items.OfType<MenuItem>().Where(m => m.Tag is not null || m == Orientation))
            item.IsEnabled = vm.HasDocument && !vm.IsOcrBusy && (!vm.IsPdfEditing || item.Tag as string == "clear");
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
            case "export":
                var dialog = new SaveFileDialog
                {
                    Title = "识别所有页面并导出可搜索副本",
                    OverwritePrompt = true,
                    FileName = Path.GetFileNameWithoutExtension(vm.DocumentPath) + " - 可搜索.pdf",
                    Filter = "PDF 文档 (*.pdf)|*.pdf",
                    DefaultExt = ".pdf"
                };
                if (dialog.ShowDialog(Window.GetWindow(this)) == true)
                    await vm.ExportSearchableAsync(dialog.FileName);
                break;
        }
    }
}
