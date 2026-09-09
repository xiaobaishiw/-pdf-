using System.Windows.Controls;
using System.Windows.Input;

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
}
