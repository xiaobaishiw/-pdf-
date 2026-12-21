using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Input;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.Views;

public static partial class StudioInteractionTests
{
    private static async Task ExerciseOcrControls(EditorLayout layout, EditorViewModel vm, string path)
    {
        var split = Find<RecognitionOptions>(layout).Single(c => c.IsVisible);
        var button = Find<Button>(split).Single();
        var menu = button.ContextMenu!;
        var direction = menu.Items.OfType<MenuItem>().Single(i => i.Name == "Orientation");
        foreach (var theme in new[] { AppThemeMode.Dark, AppThemeMode.Light, AppThemeMode.Dark })
        {
            ThemeManager.Shared.SetMode(theme);
            await Settle();
            try
            {
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                TestAssert.True(menu.IsOpen && menu.IsVisible, "OCR options did not open.");
                var header = (MenuItem)menu.Items[0];
                CheckMenuSurface(menu, header);
                TestAssert.Equal(ThemeColor("AppMutedTextBrush"), ((SolidColorBrush)header.Foreground).Color);
                TestAssert.Equal(ThemeColor("AppTextBrush"), ((SolidColorBrush)direction.Foreground).Color);
                Capture(menu, "ocr-menu-" + theme);
                direction.IsSubmenuOpen = true;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var popup = (Popup)direction.Template.FindName("PART_Popup", direction);
                TestAssert.True(popup.IsOpen && popup.Child.IsVisible, "Direction submenu did not open.");
                var submenu = (Border)popup.Child;
                Capture(submenu, "ocr-direction-" + theme);
                Console.WriteLine($"OCRTEST WPF {theme} {menu.Background} / {direction.Foreground}, submenu {submenu.Background}");
                TestAssert.Equal(ThemeColor("AppSurfaceElevatedBrush"), ((SolidColorBrush)submenu.Background).Color);
                var selected = direction.Items.OfType<MenuItem>().Single(i => i.IsChecked);
                TestAssert.Equal(ThemeColor("AppTextBrush"), ((SolidColorBrush)selected.Foreground).Color);
                TestAssert.True(Find<System.Windows.Shapes.Path>(selected).Any(p => p.Name == "Check" && p.IsVisible));
            }
            finally
            {
                direction.IsSubmenuOpen = false;
                menu.IsOpen = false;
            }
        }

        vm.ClearTextRange();
        var remember = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Tag, "remember"));
        var clear = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Tag, "clear"));
        TestAssert.True(remember.IsCheckable && remember.IsEnabled && !remember.IsChecked, vm.OcrCacheHint);
        remember.IsChecked = true;
        remember.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, remember));
        await vm.ActiveOcrCache;
        TestAssert.True(vm.RememberOcrResults, vm.RecognitionMessage);
        vm.StartRecognition([1]);
        await vm.ActiveRecognition;
        var expected = (await vm.ReadTextPageAsync(1))!.Lines.First(l => l.Text.Contains("离线识别中文"));
        vm.OpenDocument(path);
        await vm.EnsureCurrentPagePreviewLoadedAsync();
        await Settle();
        var page = (await vm.ReadTextPageAsync(1))!;
        var line = page.Lines.Single(l => l.Text.Contains("离线识别中文"));
        TestAssert.True(expected.Atoms.SequenceEqual(line.Atoms) && vm.RememberOcrResults);
        try
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            TestAssert.True(remember.IsChecked && clear.Header.ToString()!.Contains("本机记录"));
            TestAssert.True(Find<System.Windows.Shapes.Path>(remember).Any(p => p.Name == "Check" && p.IsVisible));
            Capture(menu, "ocr-remembered");
        }
        finally { menu.IsOpen = false; }
        Console.WriteLine("PASS WPF local cache: checked menu, real neural recognition, immediate reopen, same glyph geometry");
        await vm.SelectTextAsync(1, line.Atoms[0].Quad.Center, line.Atoms[^1].Quad.Center, page.Space.Size);
        await Settle();
        var convert = Find<Button>(layout).Single(b => b.IsVisible && Equals(b.Content, "复制为新框"));
        convert.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, convert));
        await vm.ActiveEditLoad;
        TestAssert.True(vm.IsPdfEditing && vm.IsPlacingText);
        vm.PlaceText(new Point(47, 643));
        await Settle();
        var surface = Find<PdfEditSurface>(layout).Single(c => c.IsVisible);
        var input = Find<RichTextBox>(surface).Single();
        var doc = input.Document;
        TestAssert.Equal("离线识别中文", vm.BoxDraft!.Text);
        var paragraph = (Paragraph)doc.Blocks.FirstBlock!;
        var run = (Run)paragraph.Inlines.FirstInline!;
        // Keep the editor active past the transient OCR notice, then simulate the
        // mouse-up that caused the reported FlowDocument / Visual3D exception.
        await Task.Delay(TimeSpan.FromSeconds(6));
        var observed = new HashSet<object>();
        MouseButtonEventHandler observe = (_, e) => observed.Add(e.OriginalSource);
        layout.AddHandler(Mouse.PreviewMouseUpEvent, observe, true);
        foreach (var source in new ContentElement[] { doc, paragraph, run })
        {
            foreach (var routed in new[] { Mouse.PreviewMouseUpEvent, Mouse.PreviewMouseDownEvent, Mouse.PreviewMouseUpEvent })
            {
                source.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                {
                    RoutedEvent = routed,
                    Source = source
                });
            }
        }
        layout.RemoveHandler(Mouse.PreviewMouseUpEvent, observe);
        TestAssert.True(observed.Contains(doc) && observed.Contains(paragraph) && observed.Contains(run),
            "PreviewMouseUp did not reach the layout from all three document sources.");
        Capture(layout, "ocr-convert");
        input.SelectAll();
        input.Selection.Text = "转换后的文本框";
        await Settle();
        TestAssert.True(await vm.ApplyEditAsync(), vm.RecognitionMessage);
        await vm.ContentPreview;
        vm.FinishEditing();
        TestAssert.Equal(3, vm.Studio.Boxes.Count);
        TestAssert.True(vm.Undo());
        await vm.ContentPreview;
        TestAssert.Equal(2, vm.Studio.Boxes.Count);
        TestAssert.True(vm.Redo());
        await vm.ContentPreview;
        TestAssert.Equal(3, vm.Studio.Boxes.Count);
        await vm.SaveDocumentAsync();
        vm.OpenDocument(path);
        await vm.ActiveOcrCache;
        TestAssert.True(vm.Studio.Boxes.Any(b => b.Text == "转换后的文本框"));
        TestAssert.Equal(1, vm.Studio.Marks.Count);
        TestAssert.True(vm.HasPageRecognition(1) && vm.RememberOcrResults, vm.RecognitionMessage);
        clear.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, clear));
        await vm.ActiveOcrCache;
        TestAssert.True(!vm.HasPageRecognition(1) && !vm.RememberOcrResults);
        Console.WriteLine("OCRTEST WPF converted OCR, handled mouse events, edited, undid, redid and reopened PDF");
    }

    private static Color ThemeColor(string key) =>
        ((SolidColorBrush)Application.Current.FindResource(key)).Color;

    private static void CheckMenuSurface(ContextMenu menu, MenuItem header)
    {
        // A correct Background property alone does not prevent the Windows template
        // from painting a white surface and a separate gray stripe over that brush.
        var bitmap = new RenderTargetBitmap((int)menu.ActualWidth, (int)menu.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(menu);
        var row = (int)header.TranslatePoint(new Point(0, 3), menu).Y;
        var pixels = new byte[bitmap.PixelWidth * 4];
        bitmap.CopyPixels(new Int32Rect(0, row, bitmap.PixelWidth, 1), pixels, pixels.Length, 0);
        var expected = ThemeColor("AppSurfaceElevatedBrush");
        for (var x = 8; x < bitmap.PixelWidth - 8; x++)
        {
            var i = x * 4;
            var color = Color.FromArgb(pixels[i + 3], pixels[i + 2], pixels[i + 1], pixels[i]);
            TestAssert.Equal(expected, color, $"Unexpected menu background at x={x}: {color} (expected {expected}).");
        }
    }
}
