using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

/// <summary>
/// The workspace scrolls a Grid containing both reading modes. A stock
/// VirtualizingStackPanel under that Grid receives infinite height and has no
/// ScrollOwner. Use the PDF's known page sizes for the full pixel extent and
/// ask WPF's recycling generator for only the rows near the viewport.
/// </summary>
public sealed class PageVirtualizingStackPanel : VirtualizingPanel
{
    // Includes the 1 DIP paper border and the margins in PdfWorkspace.xaml.
    private const double HorizontalChrome = 18;
    private const double VerticalChrome = 22;
    private double[] _offsets = [0];
    private (int First, int Last) _range = (0, -1);
    private PdfWorkspace? _workspace;
    private double _previousOffset = double.NaN;
    private readonly DispatcherTimer _resumeOverscan = new(DispatcherPriority.ContextIdle)
    {
        Interval = TimeSpan.FromMilliseconds(150)
    };

    public PageVirtualizingStackPanel()
    {
        _resumeOverscan.Tick += (_, _) =>
        {
            _resumeOverscan.Stop();
            if (IsVisible && _range != GetRange()) InvalidateMeasure();
        };
        Loaded += (_, _) =>
        {
            _workspace = FindWorkspace();
            if (_workspace is not null)
            {
                _workspace.PageStack = this;
                UpdateViewport();
            }
        };
        Unloaded += (_, _) =>
        {
            if (_workspace?.PageStack == this) _workspace.PageStack = null;
            _workspace = null;
            _previousOffset = double.NaN;
            _resumeOverscan.Stop();
        };
    }

    private PdfWorkspace? FindWorkspace()
    {
        for (DependencyObject? parent = this; parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is PdfWorkspace workspace) return workspace;
        }
        return null;
    }

    internal void UpdateViewport()
    {
        if (!IsVisible || _workspace is not { } workspace) return;
        var viewport = workspace.PageScrollViewer;
        if (!workspace.IsApplyingPageZoom && _previousOffset != viewport.VerticalOffset)
        {
            // During a sequence of distant jumps, create the visible sheets
            // immediately. Prepare the off-screen controls once navigation settles.
            if (viewport.ViewportHeight > 0 &&
                Math.Abs(viewport.VerticalOffset - _previousOffset) > viewport.ViewportHeight)
            {
                _resumeOverscan.Stop();
                _resumeOverscan.Start();
            }
            _previousOffset = viewport.VerticalOffset;
        }
        if (_range != GetRange()) InvalidateMeasure();
        if (!workspace.IsApplyingPageZoom && workspace.DataContext is EditorViewModel editor)
        {
            int first = PageAt(viewport.VerticalOffset);
            int last = PageAt(viewport.VerticalOffset + Math.Max(0, viewport.ViewportHeight - 1));
            editor.SetContinuousViewport(first, last);
        }
    }

    internal double? GetPageOffset(int pageNumber)
        => pageNumber > 0 && pageNumber < _offsets.Length ? _offsets[pageNumber - 1] : null;

    // Top margin (8 DIPs) and paper stroke (1 DIP) precede page coordinates.
    internal double? GetPaperOffset(int pageNumber) => GetPageOffset(pageNumber) + 9;

    internal int PageAt(double offset)
    {
        if (_offsets.Length <= 1) return 0;
        int index = Array.BinarySearch(_offsets, offset);
        return Math.Clamp(index >= 0 ? index + 1 : ~index, 1, _offsets.Length - 1);
    }

    private (int First, int Last) GetRange()
    {
        int count = _offsets.Length - 1;
        if (count == 0) return (0, -1);

        // Never recycle the paper under a pointer between scaling and the
        // compensating scroll. The workspace updates the range after both.
        if (_workspace?.IsApplyingPageZoom == true && _range.Last >= 0 && _range.Last < count)
        {
            return _range;
        }

        var viewport = _workspace?.PageScrollViewer;
        double y = viewport?.VerticalOffset ?? 0;
        double height = Math.Max(1, viewport?.ViewportHeight ?? 0);
        if (_resumeOverscan.IsEnabled)
        {
            // The previous row's 12 DIP bottom margin is still at the top
            // after a page jump. Keep a safety margin on both sides of the paper.
            int first = PageAt(y + Math.Min(8, height - 1)) - 1;
            int last = PageAt(y + Math.Max(0, height - 4)) - 1;
            return (first, Math.Max(first, last));
        }
        double buffer = Math.Clamp(height * .25, 48, 240);
        return (PageAt(y - buffer) - 1, PageAt(y + height + buffer) - 1);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _workspace ??= FindWorkspace();
        var items = ItemsControl.GetItemsOwner(this).Items;
        int count = items.Count;
        if (_offsets.Length != count + 1) _offsets = new double[count + 1];
        double width = 0;
        for (int i = 0; i < count; i++)
        {
            var page = (ContinuousPageItemViewModel)items[i];
            _offsets[i + 1] = _offsets[i] + page.DisplayHeight + VerticalChrome;
            width = Math.Max(width, page.DisplayWidth + HorizontalChrome);
        }

        _range = GetRange();
        var children = InternalChildren;
        var generator = (IRecyclingItemContainerGenerator)ItemContainerGenerator;
        for (int i = children.Count - 1; i >= 0; i--)
        {
            var position = new GeneratorPosition(i, 0);
            int row = generator.IndexFromGeneratorPosition(position);
            if (row >= _range.First && row <= _range.Last) continue;
            var child = children[i];
            // A captured page can be dragged out of view. Keep it alive through
            // pointer-up so a pen stroke or pan cannot migrate to a reused row.
            if (child.IsMouseCaptureWithin || child.IsStylusCaptureWithin || child.AreAnyTouchesCapturedWithin) continue;
            generator.Recycle(position, 1);
            RemoveInternalChildRange(i, 1);
        }

        if (_range.Last >= _range.First)
        {
            var start = generator.GeneratorPositionFromIndex(_range.First);
            int slot = start.Offset == 0 ? start.Index : start.Index + 1;
            using (generator.StartAt(start, GeneratorDirection.Forward, true))
            {
                for (int row = _range.First; row <= _range.Last; row++, slot++)
                {
                    var child = (UIElement)generator.GenerateNext(out bool newlyRealized);
                    // GenerateNext reports false for an existing container even
                    // when it just came out of the recycling pool.
                    if (newlyRealized || slot >= children.Count || !ReferenceEquals(children[slot], child))
                    {
                        if (slot == children.Count) AddInternalChild(child);
                        else InsertInternalChild(slot, child);
                        generator.PrepareItemContainer(child);
                    }
                    // The page already has an explicit display size. Measuring against the
                    // previous row bounds caps DesiredSize when zooming in, so WPF never
                    // tells the panel that its offsets and scroll extent need to grow.
                    child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                }
            }
        }
        return new Size(width, _offsets[count]);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var row = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (row < 0 || row + 1 >= _offsets.Length) continue;
            InternalChildren[i].Arrange(new Rect(0, _offsets[row], finalSize.Width, _offsets[row + 1] - _offsets[row]));
        }
        return finalSize;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        base.OnItemsChanged(sender, args);
        if (args.Action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace or NotifyCollectionChangedAction.Move
            && args.ItemUICount > 0)
        {
            var index = args.Action == NotifyCollectionChangedAction.Move ? args.OldPosition.Index : args.Position.Index;
            RemoveInternalChildRange(index, args.ItemUICount);
        }
        _range = (0, -1);
        _previousOffset = double.NaN;
        _resumeOverscan.Stop();
        InvalidateMeasure();
    }
}
