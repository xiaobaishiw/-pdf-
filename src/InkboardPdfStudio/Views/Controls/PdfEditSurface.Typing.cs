using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Views.Controls;

public sealed partial class PdfEditSurface
{
    private RichTextBox? _input;
    private bool _formatting;
    public event EventHandler? StyleChanged;
    public PdfTextStyle CaretStyle { get; private set; } = PdfTextStyle.Default;

    private void RemoveInput()
    {
        if (_input == null) return;
        _input.TextChanged -= TextChanged;
        _input.SelectionChanged -= SelectionChanged;
        _input.PreviewKeyDown -= InputKeyDown;
        _input.PreviewTextInput -= ReplaceSelection;
        DataObject.RemovePastingHandler(_input, PlainPaste);
        Children.Remove(_input);
        _input = null;
        _spacing = null;
    }

    private static FlowDocument MakeDocument(PdfTextBox draft)
    {
        var document = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = new FontFamily(draft.Style.Family),
            FontSize = draft.Style.Size,
            Foreground = new SolidColorBrush(draft.Style.Foreground),
            TextAlignment = draft.ParagraphStyle.Alignment switch
            {
                PdfParagraphAlignment.Center => TextAlignment.Center,
                PdfParagraphAlignment.Right => TextAlignment.Right,
                PdfParagraphAlignment.Justify => TextAlignment.Justify,
                _ => TextAlignment.Left
            },
            IsHyphenationEnabled = false
        };
        // Keep the source baseline pitch when it exceeds the font's natural
        // line height. Larger type can still expand without being clipped.
        if (draft.LineSpacing is > 0 and <= 160000)
        {
            document.LineStackingStrategy = LineStackingStrategy.MaxHeight;
            document.LineHeight = draft.LineSpacing.Value;
        }
        var offset = 0;
        foreach (var line in draft.Text.Split('\n'))
        {
            var options = draft.ParagraphStyle;
            var paragraph = new Paragraph
            {
                Margin = new Thickness(0),
                Padding = new Thickness(0,options.Before,0,options.After),
                TextIndent = Math.Min(999999,options.FirstLineEm * draft.Style.Size / draft.WidthScale)
            };
            document.Blocks.Add(paragraph);
            var limit = offset + line.Length;
            do
            {
                var style = draft.StyleAt(offset);
                var stop = offset;
                while (stop < limit && draft.StyleAt(stop) == style) stop++;
                var run = new Run(draft.Text[offset..stop])
                {
                    FontFamily = new FontFamily(style.Family),
                    FontSize = style.Size,
                    FontWeight = style.Bold ? FontWeights.Bold : FontWeights.Normal,
                    FontStyle = style.Italic ? FontStyles.Italic : FontStyles.Normal,
                    Foreground = new SolidColorBrush(style.Foreground),
                    Background = new SolidColorBrush(style.Background),
                    TextDecorations = Decorations(style)
                };
                paragraph.Inlines.Add(run);
                offset = stop;
            } while (offset < limit);
            offset++;
        }
        return document;
    }

    internal void ReturnToText() => _input?.Focus();

    private void RestoreDraftText(object? sender, EventArgs args)
    {
        if (_input is not { } input || _editor?.BoxDraft is not { } draft || _active != _editor.EditTarget?.Id) return;
        _formatting = true;
        try
        {
            input.Document = MakeDocument(draft);
            input.FontFamily = new FontFamily(draft.Style.Family);
            input.FontSize = draft.Style.Size;
            input.FontStyle = draft.Style.Italic ? FontStyles.Italic : FontStyles.Normal;
            input.FontWeight = draft.Style.Bold ? FontWeights.Bold : FontWeights.Normal;
            input.Foreground = new SolidColorBrush(draft.Style.Foreground);
            var start = _editor.InitialCharacter;
            var length = _editor.InitialLength;
            input.Selection.Select(AtOffset(input.Document, start, length > 0), AtOffset(input.Document, start + length));
        }
        finally { _formatting = false; }
        RefreshCaret();
    }

    private void BindHistory(RichTextBox input, RoutedCommand command, bool undo)
    {
        // Instance bindings take priority over TextBoxBase's independent undo
        // stack. Context menu, keyboard and ribbon must see the same order.
        input.CommandBindings.Add(new CommandBinding(command, (_, e) =>
        {
            if (undo) _editor?.Undo();
            else _editor?.Redo();
            e.Handled = true;
        }, (_, e) =>
        {
            e.CanExecute = undo ? _editor?.CanUndo == true : _editor?.CanRedo == true;
            e.Handled = true;
        }));
    }

    private void CreateInput(PdfTextBox draft, int selectionStart, int selectionLength)
    {
        var document = MakeDocument(draft);
        var input = new RichTextBox(document)
        {
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            CaretBrush = Brushes.Black,
            SelectionBrush = Blue,
            SelectionOpacity = .26,
            IsInactiveSelectionHighlightEnabled = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            AcceptsTab = false,
            AcceptsReturn = true,
            AllowDrop = false,
            IsDocumentEnabled = false,
            FontFamily = new FontFamily(draft.Style.Family),
            FontSize = draft.Style.Size,
            FontStyle = draft.Style.Italic ? FontStyles.Italic : FontStyles.Normal,
            FontWeight = draft.Style.Bold ? FontWeights.Bold : FontWeights.Normal,
            Foreground = new SolidColorBrush(draft.Style.Foreground),
            Cursor = Cursors.IBeam,
            IsUndoEnabled = false
        };
        BindHistory(input, ApplicationCommands.Undo, true);
        BindHistory(input, ApplicationCommands.Redo, false);
        TextOptions.SetTextFormattingMode(input, TextFormattingMode.Ideal);
        Typography.SetKerning(input, false);
        input.SizeChanged += (_, _) => { PositionHandles(); InvalidateVisual(); };
        _input = input;
        SetZIndex(input, 2);
        Children.Add(input);
        input.TextChanged += TextChanged;
        input.SelectionChanged += SelectionChanged;
        input.PreviewKeyDown += InputKeyDown;
        input.PreviewTextInput += ReplaceSelection;
        DataObject.AddPastingHandler(input, PlainPaste);
        CaretStyle = draft.Style;
        StyleChanged?.Invoke(this, EventArgs.Empty);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (_input != input || input.Document != document) return;
            input.Focus();
            var start = AtOffset(document, selectionStart, selectionLength > 0);
            var end = AtOffset(document, selectionStart + selectionLength);
            input.Selection.Select(start, end);
            RefreshCaret();
        }));
    }

    private static TextPointer AtOffset(FlowDocument doc, int offset, bool preferNextRun = false)
    {
        var p = doc.ContentStart;
        while (p != null)
        {
            var context = p.GetPointerContext(LogicalDirection.Forward);
            if (context == TextPointerContext.Text)
            {
                var length = p.GetTextRunLength(LogicalDirection.Forward);
                // Start inside the selected run. A pointer just after the
                // previous run looks identical, but replacing text there
                // inherits the previous word's font, weight and colour.
                if (offset < length || offset == length && !preferNextRun)
                    return p.GetPositionAtOffset(Math.Max(0, offset), LogicalDirection.Forward)!;
                offset -= length;
            }
            else if (context == TextPointerContext.ElementEnd && p.Parent is Paragraph or LineBreak)
            {
                if (offset <= 0) return p;
                offset--;
            }
            p = p.GetNextContextPosition(LogicalDirection.Forward);
        }
        return doc.ContentEnd;
    }

    private void PositionEditor()
    {
        if (_input is null || _editor is not { BoxDraft: { } box } || Space is not { } page || ActualWidth < 1 || ActualHeight < 1) return;
        var sx = ActualWidth / page.Size.Width;
        var sy = ActualHeight / page.Size.Height;
        // WPF reserves a caret gutter on both sides, even when Padding is zero.
        // Keep that gutter outside the actual line width. The preview grows with the text.
        var em = box.Style.Size;
        var baseline = box.FirstBaseline is { } source && source >= em * .55 && source <= em * 1.18 ? source : em * .91;
        var baselineOffset = baseline - new FontFamily(box.Style.Family).Baseline * em;
        var horizontal = box.WidthScale * InputSpacing(box, _input);
        var anchor = page.ToView(box.PagePoint(new(-4 * horizontal, baselineOffset)), RenderSize);
        SetLeft(_input, anchor.X);
        SetTop(_input, anchor.Y);
        _input.Width = Math.Max(10, box.Width / horizontal + 12);
        _input.MaxHeight = box.Rotation == 0 ? Math.Max(1, page.Size.Height - box.Y) : page.Size.Width + page.Size.Height;
        _input.MinHeight = Math.Min(_input.MaxHeight, Math.Max(box.Style.Size * 1.24, box.Height));
        _input.Height = double.NaN;
        _input.LayoutTransform = new ScaleTransform(sx * horizontal, sy);
        var axes = box.Axes;
        _input.RenderTransform = box.Rotation == 0 ? Transform.Identity :
            new MatrixTransform(axes.C, axes.S * sy / sx, -axes.S * sx / sy, axes.C, 0, 0);
    }

    // Replacing an entire styled run in WPF can inherit the preceding run,
    // even when the selection starts inside the right word. Commit an actual
    // text input and its original style together as one local undo operation.
    private void ReplaceSelection(object sender, TextCompositionEventArgs e)
    {
        if (!e.Handled && e.Text.Length > 0 && !e.Text.Any(char.IsControl) && ReplaceStyledRun(e.Text))
            e.Handled = true;
    }

    private bool ReplaceStyledRun(string value)
    {
        if (_formatting || _input is not { IsReadOnly: false } input || input.Selection.IsEmpty ||
            _editor?.BoxDraft is not { } box || value.Length == 0) return false;
        var selected = input.Selection.Text.ReplaceLineEndings("\n");
        if (selected.Length == 0) return false;
        value = value.ReplaceLineEndings("\n");
        if (box.Formatting.Count == 0 && !selected.Contains('\n') && !value.Contains('\n')) return false;
        var start = new TextRange(input.Document.ContentStart, input.Selection.Start).Text.ReplaceLineEndings("\n").Length;
        if (start + selected.Length > box.Text.Length ||
            !box.Text.AsSpan(start, selected.Length).SequenceEqual(selected)) return false;
        // A replacement spanning several formatted runs/paragraphs inherits
        // its first selected glyph. Leave both unselected ends untouched.
        var style = box.StyleAt(start);

        _formatting = true;
        try
        {
            using (input.DeclareChangeBlock())
            {
                input.Selection.Text = value.ReplaceLineEndings("\r\n");
                var range = new TextRange(AtOffset(input.Document, start, true), AtOffset(input.Document, start + value.Length));
                range.ApplyPropertyValue(TextElement.FontFamilyProperty, new FontFamily(style.Family));
                range.ApplyPropertyValue(TextElement.FontSizeProperty, style.Size);
                range.ApplyPropertyValue(TextElement.FontWeightProperty, style.Bold ? FontWeights.Bold : FontWeights.Normal);
                range.ApplyPropertyValue(TextElement.FontStyleProperty, style.Italic ? FontStyles.Italic : FontStyles.Normal);
                range.ApplyPropertyValue(TextElement.ForegroundProperty, new SolidColorBrush(style.Foreground));
                range.ApplyPropertyValue(TextElement.BackgroundProperty, new SolidColorBrush(style.Background));
                range.ApplyPropertyValue(Inline.TextDecorationsProperty,
                    Decorations(style));
                input.CaretPosition = range.End.GetInsertionPosition(LogicalDirection.Backward);
            }
        }
        finally { _formatting = false; }
        SyncInput();
        return true;
    }

    private void PlainPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetDataPresent(DataFormats.UnicodeText, true))
        {
            e.FormatToApply = DataFormats.UnicodeText;
            if (e.DataObject.GetData(DataFormats.UnicodeText, true) is string text && ReplaceStyledRun(text))
                e.CancelCommand();
        }
        else e.CancelCommand();
    }

    private async void InputKeyDown(object sender, KeyEventArgs e)
    {
        if (_editor is not { } vm) return;
        if (e.Key == Key.Escape) { e.Handled = true; vm.CancelEditStep(); Focus(); return; }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await vm.ApplyEditAsync();
            if (!vm.HasEditTarget) Focus();
            return;
        }
        if (e.Key is Key.B or Key.I or Key.U)
        {
            e.Handled = true;
            Toggle(e.Key);
        }
    }

    private static PdfTextStyle StyleOf(TextElement element, PdfTextStyle basis)
    {
        var decorations = element.GetValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
        return new(element.FontFamily.Source, element.FontSize, element.FontWeight.ToOpenTypeWeight() >= 600,
            element.FontStyle != FontStyles.Normal, (element.Foreground as SolidColorBrush)?.Color ?? basis.Foreground,
            (element.Background as SolidColorBrush)?.Color ?? Colors.Transparent,
            decorations?.Any(t => t.Location == TextDecorationLocation.Underline) == true,
            decorations?.Any(t => t.Location == TextDecorationLocation.Strikethrough) == true);
    }

    private void TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_formatting) SyncInput(typing: true);
    }

    private static (int Start, int Length) ReadSelection(RichTextBox input)
    {
        var start = new TextRange(input.Document.ContentStart, input.Selection.Start).Text.ReplaceLineEndings("\n").Length;
        var length = input.Selection.IsEmpty ? 0 : input.Selection.Text.ReplaceLineEndings("\n").Length;
        return (start, length);
    }

    private void SelectionChanged(object sender, RoutedEventArgs e)
    {
        if (_formatting || _input == null) return;
        var (start, length) = ReadSelection(_input);
        _editor?.SetDraftSelection(start, length);
        RefreshCaret();
    }

    private void SyncInput(bool typing = false)
    {
        if (_input == null || _editor?.BoxDraft is not { } box) return;
        var text = new StringBuilder();
        var runs = new List<TextStyleSpan>();
        var first = true;
        for (var p = _input.Document.ContentStart; p != null; p = p.GetNextContextPosition(LogicalDirection.Forward))
        {
            var context = p.GetPointerContext(LogicalDirection.Forward);
            if (context == TextPointerContext.ElementStart)
            {
                if (p.GetAdjacentElement(LogicalDirection.Forward) is Paragraph)
                {
                    if (!first) text.Append('\n');
                    first = false;
                }
                else if (p.GetAdjacentElement(LogicalDirection.Forward) is LineBreak) text.Append('\n');
            }
            if (context != TextPointerContext.Text || p.Parent is not TextElement element) continue;
            var value = p.GetTextInRun(LogicalDirection.Forward);
            var style = StyleOf(element, box.Style);
            if (runs.LastOrDefault() is { } last && last.Style == style && last.Start + last.Length == text.Length)
                runs[^1] = last with { Length = last.Length + value.Length };
            else runs.Add(new(text.Length, value.Length, style));
            text.Append(value);
        }
        var basis = runs.Count == 0 ? CaretStyle : runs[0].Style;
        var (start, length) = ReadSelection(_input);
        _editor.UpdateDraft(text.ToString(), basis, runs.Where(r => r.Style != basis).ToArray(), start, length, typing);
        RefreshCaret();
    }

    private void RefreshCaret()
    {
        if (_input == null || _editor?.BoxDraft is not { } box) return;
        var start = _input.Selection.Start.GetInsertionPosition(LogicalDirection.Forward);
        CaretStyle = start.Parent is TextElement el ? StyleOf(el, box.Style) : box.Style;
        StyleChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Toggle(Key key)
    {
        switch (key)
        {
            case Key.B: Format(TextElement.FontWeightProperty, CaretStyle.Bold ? FontWeights.Normal : FontWeights.Bold); break;
            case Key.I: Format(TextElement.FontStyleProperty, CaretStyle.Italic ? FontStyles.Normal : FontStyles.Italic); break;
            case Key.U: Format(Inline.TextDecorationsProperty, Decorations(CaretStyle with {Underline=!CaretStyle.Underline})); break;
            case Key.D: Format(Inline.TextDecorationsProperty, Decorations(CaretStyle with {Strike=!CaretStyle.Strike})); break;
        }
    }

    private static TextDecorationCollection Decorations(PdfTextStyle style)
    {
        var output=new TextDecorationCollection();
        if(style.Underline)foreach(var line in TextDecorations.Underline)output.Add(line);
        if(style.Strike)foreach(var line in TextDecorations.Strikethrough)output.Add(line);
        output.Freeze();
        return output;
    }

    internal void PaintFormat(PdfTextStyle? style)
    {
        if (_input is not { } input || _editor is not {BoxDraft:{ } box, IsApplyingEdit:false})return;
        var basis=_editor.EditTarget?.TextBox?.Style??box.Style;
        style ??= basis with { Bold=false, Italic=false, Underline=false, Strike=false,
            Background=Colors.Transparent };
        _formatting=true;
        try
        {
            using var change=input.DeclareChangeBlock();
            TextRange selection=input.Selection.IsEmpty && box.Text.Length>0
                ? new TextRange(input.Document.ContentStart,input.Document.ContentEnd) : input.Selection;
            selection.ApplyPropertyValue(TextElement.FontFamilyProperty,new FontFamily(style.Family));
            selection.ApplyPropertyValue(TextElement.FontSizeProperty,style.Size);
            selection.ApplyPropertyValue(TextElement.FontWeightProperty,style.Bold?FontWeights.Bold:FontWeights.Normal);
            selection.ApplyPropertyValue(TextElement.FontStyleProperty,style.Italic?FontStyles.Italic:FontStyles.Normal);
            selection.ApplyPropertyValue(TextElement.ForegroundProperty,new SolidColorBrush(style.Foreground));
            selection.ApplyPropertyValue(TextElement.BackgroundProperty,new SolidColorBrush(style.Background));
            selection.ApplyPropertyValue(Inline.TextDecorationsProperty,Decorations(style));
            input.Focus();
        }
        finally { _formatting=false; }
        SyncInput();
    }

    public void Format(DependencyProperty property, object value)
    {
        if (_input == null || _editor?.IsApplyingEdit == true) return;
        _formatting = true;
        try
        {
            var selection = _input.Selection;
            if (selection.IsEmpty && _editor?.BoxDraft?.Text.Length > 0)
                new TextRange(_input.Document.ContentStart, _input.Document.ContentEnd).ApplyPropertyValue(property, value);
            else selection.ApplyPropertyValue(property, value);
            _input.Focus();
        }
        finally { _formatting = false; }
        SyncInput();
    }
}
