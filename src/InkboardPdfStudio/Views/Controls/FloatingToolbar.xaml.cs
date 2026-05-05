using System;
using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;

namespace InkboardPdfStudio.Views.Controls;

public partial class FloatingToolbar : UserControl
{
    private const double FloatingEdgeMargin = 10;
    private const double CompactHeightThreshold = 840;
    private const double CompactWidthThreshold = 1280;
    private const double NormalContentChromeHeight = 44;
    private const double CompactContentChromeHeight = 36;
    private static readonly Thickness ZeroThickness = new(0);

    public static readonly DependencyProperty OrientationProperty =
        DependencyProperty.Register(
            nameof(Orientation),
            typeof(ToolbarOrientation),
            typeof(FloatingToolbar),
            new FrameworkPropertyMetadata(ToolbarOrientation.Vertical, OnLayoutPropertyChanged));

    public static readonly DependencyProperty SelectedToolProperty =
        DependencyProperty.Register(
            nameof(SelectedTool),
            typeof(EditorToolKind),
            typeof(FloatingToolbar),
            new FrameworkPropertyMetadata(EditorToolKind.Select));

    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(
            nameof(ItemsSource),
            typeof(IEnumerable),
            typeof(FloatingToolbar),
            new PropertyMetadata(null));

    public static readonly DependencyProperty DockStateProperty =
        DependencyProperty.Register(
            nameof(DockState),
            typeof(ToolbarDockState),
            typeof(FloatingToolbar),
            new FrameworkPropertyMetadata(new ToolbarDockState(ToolbarDockEdge.Right, 96), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnLayoutPropertyChanged));

    public static readonly DependencyProperty IsSettingsOpenProperty =
        DependencyProperty.Register(
            nameof(IsSettingsOpen),
            typeof(bool),
            typeof(FloatingToolbar),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty OnSelectToolProperty =
        DependencyProperty.Register(
            nameof(OnSelectTool),
            typeof(ICommand),
            typeof(FloatingToolbar),
            new PropertyMetadata(null));

    public static readonly DependencyProperty OnOpenSettingsProperty =
        DependencyProperty.Register(
            nameof(OnOpenSettings),
            typeof(ICommand),
            typeof(FloatingToolbar),
            new PropertyMetadata(null));

    public static readonly DependencyProperty IsCompactDensityProperty =
        DependencyProperty.Register(
            nameof(IsCompactDensity),
            typeof(bool),
            typeof(FloatingToolbar),
            new PropertyMetadata(false));

    public static readonly DependencyProperty ToolbarMaxContentHeightProperty =
        DependencyProperty.Register(
            nameof(ToolbarMaxContentHeight),
            typeof(double),
            typeof(FloatingToolbar),
            new PropertyMetadata(double.PositiveInfinity));

    public static readonly DependencyProperty ToolbarMaxContentWidthProperty =
        DependencyProperty.Register(
            nameof(ToolbarMaxContentWidth),
            typeof(double),
            typeof(FloatingToolbar),
            new PropertyMetadata(double.PositiveInfinity));

    private FrameworkElement? _layoutHost;
    private bool _isUpdatingDockState;
    private readonly TranslateTransform _dockTransform = new();

    public FloatingToolbar()
    {
        InitializeComponent();
        RenderTransform = _dockTransform;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += (_, _) => UpdateDockPlacement();
    }

    public ToolbarOrientation Orientation
    {
        get => (ToolbarOrientation)GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    public EditorToolKind SelectedTool
    {
        get => (EditorToolKind)GetValue(SelectedToolProperty);
        set => SetValue(SelectedToolProperty, value);
    }

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public ToolbarDockState DockState
    {
        get => (ToolbarDockState)GetValue(DockStateProperty);
        set => SetValue(DockStateProperty, value);
    }

    public bool IsSettingsOpen
    {
        get => (bool)GetValue(IsSettingsOpenProperty);
        set => SetValue(IsSettingsOpenProperty, value);
    }

    public ICommand? OnSelectTool
    {
        get => (ICommand?)GetValue(OnSelectToolProperty);
        set => SetValue(OnSelectToolProperty, value);
    }

    public ICommand? OnOpenSettings
    {
        get => (ICommand?)GetValue(OnOpenSettingsProperty);
        set => SetValue(OnOpenSettingsProperty, value);
    }

    public bool IsCompactDensity
    {
        get => (bool)GetValue(IsCompactDensityProperty);
        private set => SetValue(IsCompactDensityProperty, value);
    }

    public double ToolbarMaxContentHeight
    {
        get => (double)GetValue(ToolbarMaxContentHeightProperty);
        private set => SetValue(ToolbarMaxContentHeightProperty, value);
    }

    public double ToolbarMaxContentWidth
    {
        get => (double)GetValue(ToolbarMaxContentWidthProperty);
        private set => SetValue(ToolbarMaxContentWidthProperty, value);
    }

    private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (FloatingToolbar)d;
        control.UpdateDockPlacement();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        HookLayoutHost();
        UpdateDockPlacement();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_layoutHost is not null)
        {
            _layoutHost.SizeChanged -= LayoutHost_OnSizeChanged;
            _layoutHost = null;
        }
    }

    private void LayoutHost_OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        UpdateDockPlacement();
    }

    private void HookLayoutHost()
    {
        var host = ResolveLayoutHost();
        if (ReferenceEquals(_layoutHost, host))
        {
            return;
        }

        if (_layoutHost is not null)
        {
            _layoutHost.SizeChanged -= LayoutHost_OnSizeChanged;
        }

        _layoutHost = host;

        if (_layoutHost is not null)
        {
            _layoutHost.SizeChanged += LayoutHost_OnSizeChanged;
        }
    }

    private FrameworkElement? ResolveLayoutHost()
    {
        if (Parent is FrameworkElement parent)
        {
            return parent;
        }

        DependencyObject? current = this;
        while (current is not null)
        {
            current = VisualTreeHelper.GetParent(current);
            if (current is FrameworkElement element)
            {
                return element;
            }
        }

        return Window.GetWindow(this)?.Content as FrameworkElement;
    }

    private void UpdateDockPlacement()
    {
        HookLayoutHost();

        var host = _layoutHost;
        if (host is null || host.ActualWidth <= 0 || host.ActualHeight <= 0)
        {
            return;
        }

        var compactDensity = host.ActualHeight < CompactHeightThreshold || host.ActualWidth < CompactWidthThreshold;
        if (IsCompactDensity != compactDensity)
        {
            IsCompactDensity = compactDensity;
        }

        UpdateViewportCaps(host);

        var marginInset = compactDensity ? 8 : FloatingEdgeMargin;
        var toolbarSize = GetToolbarSize(host);
        var toolbarWidth = toolbarSize.Width;
        var toolbarHeight = toolbarSize.Height;

        var verticalLimit = Math.Max(0, host.ActualHeight - (marginInset * 2) - toolbarHeight);
        var horizontalLimit = Math.Max(0, host.ActualWidth - (marginInset * 2) - toolbarWidth);
        var minX = marginInset;
        var minY = marginInset;
        var maxX = Math.Max(marginInset, host.ActualWidth - marginInset - toolbarWidth);
        var maxY = Math.Max(marginInset, host.ActualHeight - marginInset - toolbarHeight);
        var clampedOffset = DockState.Offset;
        var targetX = minX;
        var targetY = minY;

        switch (DockState.Edge)
        {
            case ToolbarDockEdge.Left:
                clampedOffset = Math.Clamp(DockState.Offset, 0, verticalLimit);
                targetX = minX;
                targetY = minY + clampedOffset;
                break;
            case ToolbarDockEdge.Right:
                clampedOffset = Math.Clamp(DockState.Offset, 0, verticalLimit);
                targetX = maxX;
                targetY = minY + clampedOffset;
                break;
            case ToolbarDockEdge.Top:
                clampedOffset = Math.Clamp(DockState.Offset, 0, horizontalLimit);
                targetX = minX + clampedOffset;
                targetY = minY;
                break;
            default:
                clampedOffset = Math.Clamp(DockState.Offset, 0, horizontalLimit);
                targetX = minX + clampedOffset;
                targetY = maxY;
                break;
        }

        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        if (!Margin.Equals(ZeroThickness))
        {
            Margin = ZeroThickness;
        }

        _dockTransform.X = Math.Clamp(targetX, minX, maxX);
        _dockTransform.Y = Math.Clamp(targetY, minY, maxY);

        if (!_isUpdatingDockState && Math.Abs(clampedOffset - DockState.Offset) > 0.5)
        {
            _isUpdatingDockState = true;
            DockState = DockState with { Offset = clampedOffset };
            _isUpdatingDockState = false;
        }

        if (SettingsPopup is not null)
        {
            SettingsPopup.Placement = DockState.Edge switch
            {
                ToolbarDockEdge.Left => PlacementMode.Right,
                ToolbarDockEdge.Right => PlacementMode.Left,
                ToolbarDockEdge.Top => PlacementMode.Bottom,
                _ => PlacementMode.Top,
            };
            SettingsPopup.HorizontalOffset = DockState.Edge is ToolbarDockEdge.Left ? 10 : DockState.Edge is ToolbarDockEdge.Right ? -10 : 0;
            SettingsPopup.VerticalOffset = DockState.Edge is ToolbarDockEdge.Top ? 10 : DockState.Edge is ToolbarDockEdge.Bottom ? -10 : 0;
        }

    }

    private void UpdateViewportCaps(FrameworkElement host)
    {
        var marginInset = IsCompactDensity ? 8 : FloatingEdgeMargin;
        var compactChromeHeight = IsCompactDensity ? CompactContentChromeHeight : NormalContentChromeHeight;

        if (Orientation == ToolbarOrientation.Vertical)
        {
            ToolbarMaxContentHeight = Math.Max(84, host.ActualHeight - (marginInset * 2) - compactChromeHeight);
            ToolbarMaxContentWidth = double.PositiveInfinity;
        }
        else
        {
            ToolbarMaxContentHeight = double.PositiveInfinity;
            ToolbarMaxContentWidth = Math.Max(180, host.ActualWidth - (marginInset * 2) - 24);
        }
    }

    private void DragThumb_OnDragDelta(object sender, DragDeltaEventArgs e)
    {
        var host = _layoutHost ?? ResolveLayoutHost();
        if (host is null)
        {
            return;
        }

        var pointer = Mouse.GetPosition(host);
        DockState = ToolbarDockMath.Move(DockState, new Size(host.ActualWidth, host.ActualHeight), pointer, GetToolbarSize(host));
    }

    private Size GetToolbarSize(FrameworkElement host)
    {
        if (ActualWidth > 0 && ActualHeight > 0)
        {
            return new Size(ActualWidth, ActualHeight);
        }

        Measure(new Size(host.ActualWidth, host.ActualHeight));
        return new Size(
            DesiredSize.Width > 0 ? DesiredSize.Width : 0,
            DesiredSize.Height > 0 ? DesiredSize.Height : 0);
    }
}
