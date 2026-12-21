using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Views.Controls;

public partial class SaveStatusToast : UserControl
{
    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status), typeof(SaveFeedbackState), typeof(SaveStatusToast),
        new PropertyMetadata(SaveFeedbackState.None, (d, _) => ((SaveStatusToast)d).UpdateStatus()));

    private readonly DispatcherTimer _dismiss = new();
    private readonly DispatcherTimer _progress = new(DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(200) };
    private const double ShortWidth = 138;
    private const double DetailedWidth = 212;
    private bool _expanded;

    public SaveStatusToast()
    {
        InitializeComponent();
        _dismiss.Tick += (_, _) => Dismiss();
        _progress.Tick += (_, _) =>
        {
            if (!IsLoaded || Status != SaveFeedbackState.Saving || DataContext is not EditorViewModel editor) return;
            var (step, duration) = editor.SaveProgress;
            UpdateDetails(step, duration);
        };
        Loaded += (_, _) => UpdateStatus();
        Unloaded += (_, _) => Reset();
    }

    public SaveFeedbackState Status
    {
        get => (SaveFeedbackState)GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    // Rotation conveys live progress. Keep it and the crossfade when Windows disables window motion.
    private bool Animate => UiMotion.GetIsEnabled(this);
    private static double HiddenOffset => SystemParameters.ClientAreaAnimation ? -7 : 0;

    private void UpdateStatus()
    {
        if (!IsLoaded) return;
        if (Status == SaveFeedbackState.None)
        {
            Reset();
            return;
        }

        _dismiss.Stop();
        var saving = Status == SaveFeedbackState.Saving;
        var pending = Status == SaveFeedbackState.NewChanges;
        var entering = Visibility != Visibility.Visible;
        if (entering) Slide.Y = HiddenOffset;
        Visibility = Visibility.Visible;
        _progress.Stop();
        if (saving)
        {
            ResetDetails();
            _progress.Start();
        }
        else
        {
            // Let the old busy label fade before returning to the compact card.
            if (_expanded) FitWidth(ShortWidth, Animate, delay: 85);
            Check.Visibility = pending ? Visibility.Collapsed : Visibility.Visible;
            Pending.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
            ResultLabel.Text = pending ? "新修改未保存" : "已保存";
            _dismiss.Interval = TimeSpan.FromMilliseconds(pending ? 2300 : 1050);
            _dismiss.Start();
        }

        // Replace any running exit, including when Ctrl+S is pressed again during the fade.
        var motion = Animate;
        Spin.BeginAnimation(RotateTransform.AngleProperty, saving && motion
            ? new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(840)) { RepeatBehavior = RepeatBehavior.Forever }
            : null);
        // If a quick write finished before the card was visible, go straight to its result.
        var transition = motion && !entering && Card.Opacity >= 0.35;
        Fade(Busy, saving, transition);
        Fade(Result, !saving, transition);
        if (motion)
        {
            Card.BeginAnimation(OpacityProperty, Tween(1, 160));
            Slide.BeginAnimation(TranslateTransform.YProperty, Tween(0, 210));
        }
        else
        {
            Card.BeginAnimation(OpacityProperty, null);
            Slide.BeginAnimation(TranslateTransform.YProperty, null);
            Card.Opacity = 1;
            Slide.Y = 0;
        }

        Announce(saving ? BusyLabel.Text : ResultLabel.Text);
    }

    private void Announce(string text)
    {
        AutomationProperties.SetName(this, text);
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    internal void UpdateDetails(DocumentSaveStep step, TimeSpan elapsed)
    {
        if (Status != SaveFeedbackState.Saving || elapsed.TotalSeconds < 1.5) return;
        if (!_expanded)
        {
            _expanded = true;
            FitWidth(DetailedWidth, Animate);
            if (Animate) return;
        }
        if (Card.Width < DetailedWidth - 1) return;
        var label = step switch
        {
            DocumentSaveStep.Versions => "记录本机版本…",
            DocumentSaveStep.Verifying => "校验 PDF…",
            DocumentSaveStep.ApplyingText => "应用文字修改…",
            _ => "正在保存…"
        };
        if (BusyLabel.Text != label)
        {
            BusyLabel.Text = label;
            Announce(label);
        }
        Duration.Text = elapsed.TotalHours < 1
            ? $"{elapsed.Minutes:00}:{elapsed.Seconds:00}"
            : $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        if (TimePanel.Visibility == Visibility.Visible) return;
        TimePanel.Visibility = Visibility.Visible;
        TimePanel.Opacity = Animate ? 0 : 1;
        Fade(TimePanel, true, Animate);
    }

    private void FitWidth(double target, bool motion, int delay = 0)
    {
        var current = Card.Width;
        Card.BeginAnimation(WidthProperty, null);
        Card.Width = motion ? current : target;
        if (!motion) return;
        var animation = Tween(target, 165);
        animation.BeginTime = TimeSpan.FromMilliseconds(delay);
        Card.BeginAnimation(WidthProperty, animation);
    }

    private void ResetDetails()
    {
        _expanded = false;
        Card.BeginAnimation(WidthProperty, null);
        Card.Width = ShortWidth;
        TimePanel.BeginAnimation(OpacityProperty, null);
        TimePanel.Visibility = Visibility.Collapsed;
        Duration.Text = string.Empty;
        BusyLabel.Text = "正在保存…";
    }

    private static void Fade(UIElement panel, bool show, bool animate)
    {
        // Hold the current opacity during the short lead-out so glyphs never pile up.
        var current = panel.Opacity;
        panel.BeginAnimation(OpacityProperty, null);
        panel.Opacity = animate ? current : show ? 1 : 0;
        if (!animate) return;

        var fade = Tween(show ? 1 : 0, show ? 135 : 80);
        if (show) fade.BeginTime = TimeSpan.FromMilliseconds(55);
        panel.BeginAnimation(OpacityProperty, fade);
    }

    private static DoubleAnimation Tween(double to, int milliseconds, EasingMode mode = EasingMode.EaseOut) =>
        new(to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = new CubicEase { EasingMode = mode } };

    private void Dismiss()
    {
        _dismiss.Stop();
        if (!Animate)
        {
            Reset();
            return;
        }

        var fade = Tween(0, 175, EasingMode.EaseIn);
        fade.Completed += (_, _) =>
        {
            if (Status != SaveFeedbackState.Saving && !_dismiss.IsEnabled) Reset();
        };
        Slide.BeginAnimation(TranslateTransform.YProperty, Tween(HiddenOffset, 175, EasingMode.EaseIn));
        Card.BeginAnimation(OpacityProperty, fade);
    }

    private void Reset()
    {
        _dismiss.Stop();
        _progress.Stop();
        ResetDetails();
        Visibility = Visibility.Collapsed;
        Spin.BeginAnimation(RotateTransform.AngleProperty, null);
        Slide.BeginAnimation(TranslateTransform.YProperty, null);
        Card.BeginAnimation(OpacityProperty, null);
        Busy.BeginAnimation(OpacityProperty, null);
        Result.BeginAnimation(OpacityProperty, null);
        Card.Opacity = 0;
        Slide.Y = HiddenOffset;
        AutomationProperties.SetName(this, string.Empty);
    }
}
