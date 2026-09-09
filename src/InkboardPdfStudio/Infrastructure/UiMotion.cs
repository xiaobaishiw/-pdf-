using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace InkboardPdfStudio.Infrastructure;

public static class UiMotion
{
    private static readonly DependencyProperty ScaleTransformProperty = DependencyProperty.RegisterAttached(
        "ScaleTransform",
        typeof(ScaleTransform),
        typeof(UiMotion));

    private static readonly DependencyProperty TranslateTransformProperty = DependencyProperty.RegisterAttached(
        "TranslateTransform",
        typeof(TranslateTransform),
        typeof(UiMotion));

    private static bool _isInitialized;

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled",
        typeof(bool),
        typeof(UiMotion),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.Inherits));

    public static readonly DependencyProperty AnimateOnLoadProperty = DependencyProperty.RegisterAttached(
        "AnimateOnLoad",
        typeof(bool),
        typeof(UiMotion),
        new PropertyMetadata(false, OnAnimateOnLoadChanged));

    public static readonly DependencyProperty AnimateWhenVisibleProperty = DependencyProperty.RegisterAttached(
        "AnimateWhenVisible",
        typeof(bool),
        typeof(UiMotion),
        new PropertyMetadata(false, OnAnimateWhenVisibleChanged));

    public static readonly DependencyProperty AnimateContentChangesProperty = DependencyProperty.RegisterAttached(
        "AnimateContentChanges",
        typeof(bool),
        typeof(UiMotion),
        new PropertyMetadata(false, OnAnimateContentChangesChanged));

    public static readonly DependencyProperty AnimateOnHoverProperty = DependencyProperty.RegisterAttached(
        "AnimateOnHover",
        typeof(bool),
        typeof(UiMotion),
        new PropertyMetadata(false));

    public static readonly DependencyProperty AnimateChildrenOnLoadProperty = DependencyProperty.RegisterAttached(
        "AnimateChildrenOnLoad",
        typeof(bool),
        typeof(UiMotion),
        new PropertyMetadata(false, OnAnimateChildrenOnLoadChanged));

    public static readonly DependencyProperty ChildrenStaggerMillisecondsProperty = DependencyProperty.RegisterAttached(
        "ChildrenStaggerMilliseconds",
        typeof(double),
        typeof(UiMotion),
        new PropertyMetadata(26d));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    public static bool GetAnimateOnLoad(DependencyObject element) => (bool)element.GetValue(AnimateOnLoadProperty);

    public static void SetAnimateOnLoad(DependencyObject element, bool value) => element.SetValue(AnimateOnLoadProperty, value);

    public static bool GetAnimateWhenVisible(DependencyObject element) => (bool)element.GetValue(AnimateWhenVisibleProperty);

    public static void SetAnimateWhenVisible(DependencyObject element, bool value) => element.SetValue(AnimateWhenVisibleProperty, value);

    public static bool GetAnimateContentChanges(DependencyObject element) => (bool)element.GetValue(AnimateContentChangesProperty);

    public static void SetAnimateContentChanges(DependencyObject element, bool value) => element.SetValue(AnimateContentChangesProperty, value);

    public static bool GetAnimateOnHover(DependencyObject element) => (bool)element.GetValue(AnimateOnHoverProperty);

    public static void SetAnimateOnHover(DependencyObject element, bool value) => element.SetValue(AnimateOnHoverProperty, value);

    public static bool GetAnimateChildrenOnLoad(DependencyObject element) => (bool)element.GetValue(AnimateChildrenOnLoadProperty);

    public static void SetAnimateChildrenOnLoad(DependencyObject element, bool value) => element.SetValue(AnimateChildrenOnLoadProperty, value);

    public static double GetChildrenStaggerMilliseconds(DependencyObject element)
        => (double)element.GetValue(ChildrenStaggerMillisecondsProperty);

    public static void SetChildrenStaggerMilliseconds(DependencyObject element, double value)
        => element.SetValue(ChildrenStaggerMillisecondsProperty, value);

    public static void Initialize()
    {
        if (_isInitialized)
        {
            return;
        }

        _isInitialized = true;
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.MouseEnterEvent, new MouseEventHandler(OnButtonMouseEnter), true);
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.MouseLeaveEvent, new MouseEventHandler(OnButtonMouseLeave), true);
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnButtonMouseDown), true);
        EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnButtonMouseUp), true);
        EventManager.RegisterClassHandler(typeof(FrameworkElement), UIElement.MouseEnterEvent, new MouseEventHandler(OnElementMouseEnter), true);
        EventManager.RegisterClassHandler(typeof(FrameworkElement), UIElement.MouseLeaveEvent, new MouseEventHandler(OnElementMouseLeave), true);
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnWindowLoaded), true);
    }

    private static void OnAnimateOnLoadChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not FrameworkElement element)
        {
            return;
        }

        if ((bool)args.NewValue)
        {
            element.Loaded += AnimateOnLoad;
        }
        else
        {
            element.Loaded -= AnimateOnLoad;
        }
    }

    private static void OnAnimateWhenVisibleChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not FrameworkElement element)
        {
            return;
        }

        if ((bool)args.NewValue)
        {
            element.IsVisibleChanged += AnimateWhenVisible;
        }
        else
        {
            element.IsVisibleChanged -= AnimateWhenVisible;
        }
    }

    private static void OnAnimateContentChangesChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not ContentControl contentControl)
        {
            return;
        }

        if ((bool)args.NewValue)
        {
            contentControl.TargetUpdated += AnimateContentChange;
        }
        else
        {
            contentControl.TargetUpdated -= AnimateContentChange;
        }
    }

    private static void OnAnimateChildrenOnLoadChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not Panel panel)
        {
            return;
        }

        if ((bool)args.NewValue)
        {
            panel.Loaded += AnimateChildrenOnLoaded;
        }
        else
        {
            panel.Loaded -= AnimateChildrenOnLoaded;
        }
    }

    private static void OnWindowLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is Window window)
        {
            AnimateWindow(window);
        }
    }

    private static void AnimateOnLoad(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement element)
        {
            AnimateEntrance(element);
        }
    }

    private static void AnimateWhenVisible(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.NewValue is true && sender is FrameworkElement element)
        {
            AnimateEntrance(element);
        }
    }

    private static void AnimateContentChange(object? sender, DataTransferEventArgs args)
    {
        if (sender is ContentControl contentControl && args.Property == ContentControl.ContentProperty)
        {
            AnimateEntrance(contentControl, 14, TimeSpan.FromMilliseconds(220));
        }
    }

    private static void AnimateChildrenOnLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is not Panel panel)
        {
            return;
        }

        panel.Dispatcher.BeginInvoke(
            DispatcherPriority.Loaded,
            new Action(() =>
            {
                if (!ShouldAnimate(panel))
                {
                    return;
                }

                var stagger = TimeSpan.FromMilliseconds(Math.Max(0, GetChildrenStaggerMilliseconds(panel)));
                for (var index = 0; index < panel.Children.Count; index++)
                {
                    if (panel.Children[index] is FrameworkElement child)
                    {
                        AnimateEntrance(child, 12, TimeSpan.FromMilliseconds(240), TimeSpan.FromTicks(stagger.Ticks * index));
                    }
                }
            }));
    }

    private static void OnElementMouseEnter(object sender, MouseEventArgs args)
    {
        if (sender is FrameworkElement element && GetAnimateOnHover(element) && ShouldAnimate(element))
        {
            AnimateHover(element, 1.008);
        }
    }

    private static void OnElementMouseLeave(object sender, MouseEventArgs args)
    {
        if (sender is FrameworkElement element && GetAnimateOnHover(element) && ShouldAnimate(element))
        {
            AnimateHover(element, 1);
        }
    }

    private static void OnButtonMouseEnter(object sender, MouseEventArgs args)
    {
        if (sender is ButtonBase button && ShouldAnimate(button))
        {
            AnimateButton(button, 1.016, 1, TimeSpan.FromMilliseconds(120));
        }
    }

    private static void OnButtonMouseLeave(object sender, MouseEventArgs args)
    {
        if (sender is ButtonBase button && ShouldAnimate(button))
        {
            AnimateButton(button, 1, 1, TimeSpan.FromMilliseconds(150));
        }
    }

    private static void OnButtonMouseDown(object sender, MouseButtonEventArgs args)
    {
        if (sender is ButtonBase button && ShouldAnimate(button))
        {
            AnimateButton(button, 0.972, 0.94, TimeSpan.FromMilliseconds(70));
        }
    }

    private static void OnButtonMouseUp(object sender, MouseButtonEventArgs args)
    {
        if (sender is ButtonBase button && ShouldAnimate(button))
        {
            AnimateButton(button, button.IsMouseOver ? 1.016 : 1, 1, TimeSpan.FromMilliseconds(120));
        }
    }

    private static bool ShouldAnimate(UIElement element)
        => element.IsEnabled && GetIsEnabled(element) && SystemParameters.ClientAreaAnimation;

    private static void AnimateWindow(Window window)
    {
        if (!ShouldAnimate(window))
        {
            return;
        }

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };
        window.BeginAnimation(UIElement.OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private static void AnimateEntrance(
        FrameworkElement element,
        double offset = 10,
        TimeSpan? duration = null,
        TimeSpan? beginTime = null)
    {
        if (!ShouldAnimate(element) || element is Window)
        {
            return;
        }

        var translate = GetOrCreateTranslateTransform(element);
        if (translate is null)
        {
            return;
        }

        var animationDuration = duration ?? TimeSpan.FromMilliseconds(200);
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        element.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, animationDuration)
            {
                BeginTime = beginTime,
                EasingFunction = easing,
            },
            HandoffBehavior.SnapshotAndReplace);
        translate.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(offset, 0, animationDuration)
            {
                BeginTime = beginTime,
                EasingFunction = easing,
            },
            HandoffBehavior.SnapshotAndReplace);
    }

    private static void AnimateHover(FrameworkElement element, double scale)
    {
        var transform = GetOrCreateScaleTransform(element);
        if (transform is null)
        {
            return;
        }

        var easing = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(150);
        transform.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(scale, duration) { EasingFunction = easing }, HandoffBehavior.SnapshotAndReplace);
        transform.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(scale, duration) { EasingFunction = easing }, HandoffBehavior.SnapshotAndReplace);
    }

    private static void AnimateButton(ButtonBase button, double scale, double opacity, TimeSpan duration)
    {
        var transform = GetOrCreateScaleTransform(button);
        if (transform is null)
        {
            return;
        }

        var easing = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        transform.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(scale, duration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);
        transform.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(scale, duration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);
        button.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(opacity, duration) { EasingFunction = easing },
            HandoffBehavior.SnapshotAndReplace);
    }

    private static ScaleTransform? GetOrCreateScaleTransform(UIElement element)
    {
        if (element.GetValue(ScaleTransformProperty) is ScaleTransform transform)
        {
            return transform;
        }

        if (BindingOperations.IsDataBound(element, UIElement.RenderTransformProperty))
        {
            return null;
        }

        var group = CreateTransformGroup(element);
        transform = new ScaleTransform(1, 1);
        group.Children.Add(transform);
        element.RenderTransform = group;
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.SetValue(ScaleTransformProperty, transform);
        return transform;
    }

    private static TranslateTransform? GetOrCreateTranslateTransform(UIElement element)
    {
        if (element.GetValue(TranslateTransformProperty) is TranslateTransform transform)
        {
            return transform;
        }

        if (BindingOperations.IsDataBound(element, UIElement.RenderTransformProperty))
        {
            return null;
        }

        var group = CreateTransformGroup(element);
        transform = new TranslateTransform();
        group.Children.Add(transform);
        element.RenderTransform = group;
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.SetValue(TranslateTransformProperty, transform);
        return transform;
    }

    private static TransformGroup CreateTransformGroup(UIElement element)
    {
        var group = new TransformGroup();
        if (element.RenderTransform is { } currentTransform && !currentTransform.Value.IsIdentity)
        {
            group.Children.Add(currentTransform.CloneCurrentValue());
        }

        return group;
    }
}
