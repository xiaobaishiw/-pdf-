using System.Windows.Controls;
using System.Windows.Input;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class CommentEditorOverlay : UserControl
{
    public CommentEditorOverlay()
    {
        InitializeComponent();
    }

    private void CommentEditorCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void CommentTextBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (DataContext is EditorViewModel editor)
        {
            editor.BeginHistoryTransaction();
        }
    }

    private void CommentTextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (DataContext is EditorViewModel editor)
        {
            editor.EndHistoryTransaction();
        }
    }
}
