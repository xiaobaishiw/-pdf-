using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Services.Text;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class PdfEditBar : UserControl
{
    public static readonly DependencyProperty SurfaceProperty = DependencyProperty.Register(nameof(Surface),
        typeof(PdfEditSurface), typeof(PdfEditBar), new PropertyMetadata(null, SurfaceChanged));
    public PdfEditSurface? Surface { get => (PdfEditSurface?)GetValue(SurfaceProperty); set => SetValue(SurfaceProperty, value); }
    private bool _sync;
    private EditorViewModel? Editor => DataContext as EditorViewModel;

    public static readonly RoutedUICommand CompareCommand = new("修改对照", nameof(CompareCommand), typeof(PdfEditBar));

    public PdfEditBar()
    {
        InitializeComponent();
        SizeChanged += (_, _) => UpdateWidth();
        ObjectsBar.IsVisibleChanged+=(_,_)=>UpdateWidth();
        ImageBar.IsVisibleChanged+=(_,_)=>{if(!ImageBar.IsVisible)CropPopup.IsOpen=false; UpdateWidth();};
        FormatControls.IsVisibleChanged += (_, _) =>
        {
            if (!FormatControls.IsVisible) ParagraphPopup.IsOpen = false;
            UpdateWidth();
        };
        DataContextChanged += (_, _) => ParagraphPopup.IsOpen = false;
        Family.ItemsSource = PdfEditFonts.Available;
        SizeField.ItemsSource = new double[] { 6, 8, 9, 10, 10.5, 11, 12, 14, 16, 18, 20, 22, 24, 28, 32, 36, 42, 48, 56, 64, 72, 96 };
    }

    private void ShowHistory(object sender, RoutedEventArgs e) => EditHistoryPanel.Show(sender);

    private void OpenParagraph(object sender, RoutedEventArgs e)
    {
        if (Editor?.BoxDraft != null) ParagraphPopup.IsOpen = true;
    }

    private void ParagraphOpened(object sender, EventArgs e)
    {
        ParagraphScroll.ScrollToTop();
        LeftOption.Focus();
        _ = UpdateParagraphInfoAsync();
    }

    internal async Task UpdateParagraphInfoAsync()
    {
        if (Editor is not { BoxDraft: { } box } editor) return;
        static void SelectOption(Button option, bool current)
        {
            option.FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal;
            option.SetResourceReference(ForegroundProperty, current ? "AppLinkBrush" : "AppTextBrush");
            if (current) option.SetResourceReference(BackgroundProperty, "AppSoftBlueBrush");
            else option.ClearValue(BackgroundProperty);
        }
        var paragraph=box.ParagraphStyle;
        foreach (Button option in AlignmentOptions.Children)
            SelectOption(option, (string)option.Tag == paragraph.Alignment.ToString());
        foreach (Button option in MinimumOptions.Children)
            SelectOption(option, (string)option.Tag == _minimumType.ToString(CultureInfo.InvariantCulture));
        IndentOption.Content = $"首行 {paragraph.FirstLineEm:0.#} 字";
        BeforeOption.Content = $"段前 {paragraph.Before:0.#} 磅";
        AfterOption.Content = $"段后 {paragraph.After:0.#} 磅";
        SplitOption.Content = box.SplitAt>0 ? "取消拆分" : "拆分文本框";
        var initial = editor.EditTarget?.TextBox?.TrackingEm ?? 0;
        foreach (Button option in TrackingOptions.Children)
        {
            var current = option.Tag is string value ? box.TrackingEm != initial &&
                box.TrackingEm == double.Parse(value,CultureInfo.InvariantCulture) : box.TrackingEm == initial;
            SelectOption(option, current);
        }
        TrackingInfo.Text = box.Tracking == 0 ? "整框字距 · 标准" :
            $"整框字距 · {box.Tracking * box.Style.Size * box.WidthScale:+0.##;-0.##;0} 磅";
        var original = editor.EditTarget?.TextBox?.LineSpacing;
        foreach (Button option in SpacingOptions.Children)
        {
            var current = option.Tag is string value ? box.LineSpacing != original &&
                box.LineSpacing == Math.Round(box.Style.Size * double.Parse(value, CultureInfo.InvariantCulture), 2)
                : box.LineSpacing == original;
            SelectOption(option, current);
        }
        FlowHint.Text = editor.CanFlowParagraph
            ? "跨行选中只重排选区，单击段内重排整段。"
            : box.Text.Contains('\n') ? "代码和带制表符的文字保留换行与缩进，可手动调整行宽。"
            : "正文会随框宽自动换行。拖动两侧边框可调整行宽。";
        SpacingInfo.Text = box.LineSpacing is double pitch ? $"最小行距 · {pitch:0.##} 磅" : "行距 · 自动";
        ParagraphInfo.Text = "正在测量排版…";
        var measured = await editor.MeasureParagraphAsync();
        if (Editor == editor && editor.BoxDraft == box)
            ParagraphInfo.Text = measured ?? "输入文字后可查看预计行数和占高。";
    }

    private void ParagraphKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        ParagraphPopup.IsOpen = false;
        Surface?.ReturnToText();
    }

    private double _minimumType = 8;
    private void ChooseMinimum(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string value })
            _minimumType = double.Parse(value,CultureInfo.InvariantCulture);
        _ = UpdateParagraphInfoAsync();
    }

    private void Arrangement(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string action }) return;
        var keepOpen = action is "indent" or "before" or "after";
        if (!keepOpen) ParagraphPopup.IsOpen = false;
        if (Editor?.ArrangeParagraph(action) == true && keepOpen)
            _ = UpdateParagraphInfoAsync();
        else
        {
            ParagraphPopup.IsOpen = false;
            Surface?.ReturnToText();
        }
    }

    private void Tracking(object sender, RoutedEventArgs e)
    {
        ParagraphPopup.IsOpen = false;
        Editor?.SetCharacterSpacing(sender is Button { Tag: string value } ?
            double.Parse(value,CultureInfo.InvariantCulture) : null);
        Surface?.ReturnToText();
    }

    private void Spacing(object sender, RoutedEventArgs e)
    {
        ParagraphPopup.IsOpen = false;
        Editor?.SetParagraphSpacing(sender is Button { Tag: string value } ?
            double.Parse(value, CultureInfo.InvariantCulture) : null);
        Surface?.ReturnToText();
    }

    private void FlowText(object sender, RoutedEventArgs e)
    {
        ParagraphPopup.IsOpen = false;
        Editor?.FlowParagraph();
        Surface?.ReturnToText();
    }

    private async void FitBox(object sender, RoutedEventArgs e)
    {
        ParagraphPopup.IsOpen = false;
        if (Editor is { } editor && await editor.FitParagraphAsync(_minimumType) && Editor == editor)
            Surface?.ReturnToText();
    }

    private async void ReadImages(object sender, RoutedEventArgs e)
    {
        if (Editor != null) await Editor.ReadEditPageAsync();
    }

    private async void FitWidth(object sender, RoutedEventArgs e)
    {
        if (Editor is { } editor) await editor.FitOriginalWidthAsync(_minimumType);
    }

    private void UpdateWidth()
    {
        var formatting = FormatControls.IsVisible;
        Hint.Visibility = (formatting || ObjectsBar.IsVisible || ImageBar.IsVisible) && ActualWidth < 1340 ? Visibility.Collapsed : Visibility.Visible;
        AddButton.Visibility = AddSeparator.Visibility = ObjectsBar.IsVisible || ImageBar.IsVisible || formatting && ActualWidth < 1180
            ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void SurfaceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var bar = (PdfEditBar)d;
        if (e.OldValue is PdfEditSurface old) old.StyleChanged -= bar.DisplayStyle;
        if (e.NewValue is PdfEditSurface surface)
        {
            surface.StyleChanged += bar.DisplayStyle;
            bar.DisplayStyle(null, EventArgs.Empty);
        }
    }

    private void DisplayStyle(object? sender, EventArgs e)
    {
        if (Surface == null || _sync) return;
        _sync = true;
        var style = Surface.CaretStyle;
        Family.SelectedItem = style.Family;
        if (!SizeField.IsKeyboardFocusWithin) SizeField.Text = style.Size.ToString("0.##", CultureInfo.CurrentCulture);
        Ink.Background = new SolidColorBrush(style.Foreground);
        Paper.Background = new SolidColorBrush(style.Background);
        if (style.Background.A == 0) PaperLabel.SetResourceReference(ForegroundProperty, "AppTextBrush");
        else PaperLabel.Foreground = Brushes.Black;
        var active = TryFindResource("AppSoftBlueBrush") as Brush;
        Bold.Background = style.Bold ? active : Brushes.Transparent;
        Italic.Background = style.Italic ? active : Brushes.Transparent;
        Underline.Background = style.Underline ? active : Brushes.Transparent;
        Strike.Background = style.Strike ? active : Brushes.Transparent;
        _sync = false;
    }

    private void FamilyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_sync && Family.SelectedItem is string name)
            Surface?.Format(TextElement.FontFamilyProperty, new FontFamily(name));
    }

    private void SizeChangedByUser(object sender, SelectionChangedEventArgs e)
    {
        if (!_sync && SizeField.IsDropDownOpen && SizeField.SelectedItem is double number)
            Surface?.Format(TextElement.FontSizeProperty, number);
    }

    private void CommitSize(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!_sync && !SizeField.IsKeyboardFocusWithin && !SizeField.IsDropDownOpen) ReadSize();
    }

    private void SizeKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        ReadSize();
    }

    private void ReadSize()
    {
        if (Surface is not { } target || Editor?.HasTextDraft != true) return;
        if (double.TryParse(SizeField.Text, out var value) && value is >= 1 and <= 512)
        {
            if (Math.Abs(target.CaretStyle.Size - value) > .001)
                target.Format(TextElement.FontSizeProperty, value);
        }
        else
        {
            SizeField.Text = target.CaretStyle.Size.ToString("0.##", CultureInfo.CurrentCulture);
            Editor.Notice("请输入 1 到 512 之间的字号");
        }
    }

    private void Toggle(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && Enum.TryParse<Key>(b.Tag as string, out var key)) Surface?.Toggle(key);
    }

    private PdfTextStyle? _savedStyle;
    private void OpenStyle(object sender, RoutedEventArgs e)
    {
        PasteStyle.IsEnabled=_savedStyle!=null;
        StylePopup.IsOpen=true;
    }
    private void UseStyle(object sender, RoutedEventArgs e)
    {
        StylePopup.IsOpen=false;
        if(sender is not Button { Tag:string command } || Surface==null)return;
        switch(command)
        {
            case "copy":
                _savedStyle=Surface.CaretStyle;
                PasteStyle.IsEnabled=true;
                Editor?.Notice("已复制文字格式。选中另一段文字后点「格式」中的「套用格式」。",4200);
                break;
            case "apply" when _savedStyle!=null: Surface.PaintFormat(_savedStyle); break;
            case "clear": Surface.PaintFormat(null); break;
        }
        Surface.ReturnToText();
    }

    private void OpenColor(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var paper = button.Tag as string == "paper";
        var property = paper ? TextElement.BackgroundProperty : TextElement.ForegroundProperty;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Top };
        string[] names = paper ? ["无背景", "黄色", "绿色", "蓝色", "粉色", "紫色", "浅灰"] :
            ["黑色", "深灰", "蓝色", "绿色", "红色", "紫色", "白色"];
        string[] colors = paper ? ["#00FFFFFF", "#FFF0A1", "#BDF1D4", "#C3E4FF", "#FFD3DF", "#E1D3FF", "#E8EBEF"] :
            ["#000000", "#374151", "#205DCC", "#077856", "#CC3636", "#7644BA", "#FFFFFF"];
        for (var i = 0; i < names.Length; i++)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
            var action = new MenuItem
            {
                Header = names[i],
                Icon = new Border
                {
                    Width = 14,
                    Height = 14,
                    CornerRadius = new CornerRadius(3),
                    Background = brush,
                    BorderBrush = Brushes.Silver,
                    BorderThickness = new Thickness(.7)
                }
            };
            action.Click += (_, _) => Surface?.Format(property, brush);
            menu.Items.Add(action);
        }
        menu.IsOpen = true;
    }

    private void OpenCrop(object sender,RoutedEventArgs e)
    {
        CropLeft.Value=CropRight.Value=CropTop.Value=CropBottom.Value=0;
        ConfirmCrop.IsEnabled=false;
        CropPopup.IsOpen=true;
    }
    private Rect CropArea()=>new(CropLeft.Value/100,CropTop.Value/100,
        (100-CropLeft.Value-CropRight.Value)/100,(100-CropTop.Value-CropBottom.Value)/100);

    private void CropChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(ConfirmCrop==null || sender is not Slider slider)return;
        var other=slider==CropLeft?CropRight:slider==CropRight?CropLeft:slider==CropTop?CropBottom:CropTop;
        if(slider.Value+other.Value>99){slider.Value=99-other.Value;return;}
        var area=CropArea();
        ConfirmCrop.IsEnabled=area.Width<1 || area.Height<1;
        Surface?.PreviewCrop(ConfirmCrop.IsEnabled ? area:null);
    }
    private void CloseCrop(object sender,RoutedEventArgs e)=> CropPopup.IsOpen=false;
    private void CropClosed(object sender,EventArgs e)=>Surface?.PreviewCrop(null);

    private async void PictureCommand(object sender,RoutedEventArgs e)
    {
        if(sender is not Button {Tag:string command} || Editor is not {PictureDraft:true} vm)return;
        string? file=null;
        if(command=="replace")
        {
            var dialog=new Microsoft.Win32.OpenFileDialog
            {
                Title="替换当前图片",Filter="图片文件|*.png;*.jpg;*.jpeg",Multiselect=false,CheckFileExists=true
            };
            if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
            file=dialog.FileName;
        }
        Rect? crop=command=="crop"?CropArea():null;
        CropPopup.IsOpen=false;
        Surface?.PreviewCrop(null);
        await vm.ChangePictureAsync(command,crop,file);
        if(Editor==vm)Surface?.Focus();
    }

    private void ToggleObjects(object sender, RoutedEventArgs e)
    {
        if (Editor?.ToggleObjects()==true)Surface?.Focus();
    }
    private void ChooseArrangement(object sender,RoutedEventArgs e) => ArrangePopup.IsOpen=true;
    private async void ObjectCommand(object sender,RoutedEventArgs e)
    {
        ArrangePopup.IsOpen=false;
        if(sender is Button { Tag:string command } && Editor is { } editor)
        {
            await editor.ArrangeObjectsAsync(command);
            if (Editor==editor)Surface?.Focus();
        }
    }

    private void Add(object sender, RoutedEventArgs e) => Editor?.BeginAddText();
    private void Cancel(object sender, RoutedEventArgs e) => Editor?.CancelEditStep();
    private async void Apply(object sender, RoutedEventArgs e) { if (Editor is { } vm) await vm.ApplyEditAsync(); }
    private async void Delete(object sender, RoutedEventArgs e) { if (Editor is { } vm) await vm.DeleteEditAsync(); }
    private async void Finish(object sender, RoutedEventArgs e)
    {
        if (Editor is { } vm && (!vm.HasDraftChanges || await vm.ApplyEditAsync())) vm.FinishEditing();
    }
}
