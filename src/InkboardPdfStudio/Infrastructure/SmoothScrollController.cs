using System.Windows.Controls;
using System.Windows.Media;

namespace InkboardPdfStudio.Infrastructure;

/// <summary>
/// 鼠标滚轮平滑滚动：把每格 ±120 的离散滚轮步进换成逐帧指数趋近的滚动动画，
/// 消除 WPF 默认“每格一跳”的生硬感。触控/触控笔平移走 ScrollViewer 自带惯性，
/// 不经过本控制器；恢复、扩容补偿、缩放锚定等程序化滚动由调用方先 Stop()。
/// 动画帧一律以“当前真实偏移”为基准计算步长——不能从构造时缓存的目标偏移起算：
/// 偏移在控制器之外被移动后缓存即过期，届时每帧都会把自己上一帧的步进误判成
/// 外部移动并清零目标，滚轮步进整段被吞掉（白板滚轮不生效的根因）。
/// </summary>
public sealed class SmoothScrollController
{
    private const double EasePerFrame = 0.28;
    private const double SnapEpsilon = 0.5;

    private readonly ScrollViewer _scrollViewer;
    private double _targetHorizontalOffset;
    private double _targetVerticalOffset;
    private bool _animating;

    /// <summary>
    /// 动画开始/结束通知：宿主可在滚动动画期间启用平移渲染缓存
    /// （矢量笔迹光栅化一次，动画帧只做位图位移）。
    /// </summary>
    public event EventHandler? AnimationStateChanged;

    public bool IsAnimating => _animating;

    public SmoothScrollController(ScrollViewer scrollViewer)
    {
        _scrollViewer = scrollViewer;
        _targetHorizontalOffset = scrollViewer.HorizontalOffset;
        _targetVerticalOffset = scrollViewer.VerticalOffset;
    }

    /// <summary>按像素增量滚动（正方向向下/向右）。</summary>
    public void ScrollBy(double deltaX, double deltaY)
    {
        if (deltaX == 0 && deltaY == 0)
        {
            return;
        }

        if (!_animating)
        {
            // 从真实偏移起算：偏移可能被视口恢复/扩容补偿/缩放锚定等外部路径移动过。
            _targetHorizontalOffset = _scrollViewer.HorizontalOffset;
            _targetVerticalOffset = _scrollViewer.VerticalOffset;
        }

        _targetHorizontalOffset += deltaX;
        _targetVerticalOffset += deltaY;
        ClampTargets();
        StartAnimation();
    }

    /// <summary>立即停止动画并把目标吸附到当前偏移：落笔或开始程序化滚动前冻结视口。</summary>
    public void Stop()
    {
        _targetHorizontalOffset = _scrollViewer.HorizontalOffset;
        _targetVerticalOffset = _scrollViewer.VerticalOffset;
        if (_animating)
        {
            CompositionTarget.Rendering -= OnRendering;
            _animating = false;
            AnimationStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>笔画进行中的滚动：直接落偏移、不启动动画（动画帧会在笔下持续移动页面）。</summary>
    public void ScrollByNow(double deltaX, double deltaY)
    {
        if (deltaX == 0 && deltaY == 0)
        {
            return;
        }

        _targetHorizontalOffset = _scrollViewer.HorizontalOffset + deltaX;
        _targetVerticalOffset = _scrollViewer.VerticalOffset + deltaY;
        ClampTargets();
        Apply(_targetHorizontalOffset, _targetVerticalOffset);
    }

    private void ClampTargets()
    {
        var maxX = Math.Max(0, _scrollViewer.ExtentWidth - _scrollViewer.ViewportWidth);
        var maxY = Math.Max(0, _scrollViewer.ExtentHeight - _scrollViewer.ViewportHeight);
        _targetHorizontalOffset = Math.Clamp(_targetHorizontalOffset, 0, maxX);
        _targetVerticalOffset = Math.Clamp(_targetVerticalOffset, 0, maxY);
    }

    private void StartAnimation()
    {
        if (_animating)
        {
            return;
        }

        _animating = true;
        CompositionTarget.Rendering += OnRendering;
        AnimationStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        ClampTargets();

        var currentX = _scrollViewer.HorizontalOffset;
        var currentY = _scrollViewer.VerticalOffset;
        var deltaX = _targetHorizontalOffset - currentX;
        var deltaY = _targetVerticalOffset - currentY;

        if (Math.Abs(deltaX) <= SnapEpsilon && Math.Abs(deltaY) <= SnapEpsilon)
        {
            if (Math.Abs(deltaX) > 0.01 || Math.Abs(deltaY) > 0.01)
            {
                Apply(currentX + deltaX, currentY + deltaY);
            }

            CompositionTarget.Rendering -= OnRendering;
            _animating = false;
            AnimationStateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        Apply(currentX + (deltaX * EasePerFrame), currentY + (deltaY * EasePerFrame));
    }

    private void Apply(double x, double y)
    {
        _scrollViewer.ScrollToHorizontalOffset(x);
        _scrollViewer.ScrollToVerticalOffset(y);
    }

    public void Dispose()
    {
        if (_animating)
        {
            CompositionTarget.Rendering -= OnRendering;
            _animating = false;
            AnimationStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
