using System.Windows;
using System.Windows.Controls;

namespace InkboardPdfStudio.Views;

public partial class EditorLayout : UserControl
{
    public static readonly DependencyProperty IsCompactLayoutProperty =
        DependencyProperty.Register(
            nameof(IsCompactLayout),
            typeof(bool),
            typeof(EditorLayout),
            new PropertyMetadata(false));

    public static readonly DependencyProperty IsDenseLayoutProperty =
        DependencyProperty.Register(
            nameof(IsDenseLayout),
            typeof(bool),
            typeof(EditorLayout),
            new PropertyMetadata(false));

    public EditorLayout()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateResponsiveState();
        SizeChanged += (_, _) => UpdateResponsiveState();
    }

    public bool IsCompactLayout
    {
        get => (bool)GetValue(IsCompactLayoutProperty);
        private set => SetValue(IsCompactLayoutProperty, value);
    }

    public bool IsDenseLayout
    {
        get => (bool)GetValue(IsDenseLayoutProperty);
        private set => SetValue(IsDenseLayoutProperty, value);
    }

    private void UpdateResponsiveState()
    {
        var width = ActualWidth;
        var height = ActualHeight;
        var isCompact = width > 0 && width < 1320;
        var isDense = !isCompact && width > 0 && (width < 1520 || (height > 0 && height < 940));

        if (IsCompactLayout != isCompact)
        {
            IsCompactLayout = isCompact;
        }

        if (IsDenseLayout != isDense)
        {
            IsDenseLayout = isDense;
        }
    }
}
