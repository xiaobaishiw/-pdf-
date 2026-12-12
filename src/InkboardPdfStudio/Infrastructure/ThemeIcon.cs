using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace InkboardPdfStudio.Infrastructure;

/// <summary>
/// 优先显示高分辨率的主题矢量图标，其他资源沿用原始 PNG 和深色反相逻辑。
/// </summary>
public static class ThemeIcon
{
    private static readonly Dictionary<(string Asset, bool Dark), ImageSource> Cache = new();
    private static readonly List<WeakReference<Image>> ActiveIcons = new();
    private static bool _themeHooked;

    public static readonly DependencyProperty AssetProperty =
        DependencyProperty.RegisterAttached(
            "Asset",
            typeof(string),
            typeof(ThemeIcon),
            new PropertyMetadata(null, OnAssetChanged));

    public static void SetAsset(DependencyObject element, string? value)
        => element.SetValue(AssetProperty, value);

    public static string? GetAsset(DependencyObject element)
        => (string?)element.GetValue(AssetProperty);

    private static void OnAssetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image)
        {
            return;
        }

        image.Loaded -= OnIconLoaded;
        image.Loaded += OnIconLoaded;
        image.Unloaded -= OnIconUnloaded;
        image.Unloaded += OnIconUnloaded;
        Apply(image);
    }

    private static void OnIconLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Image image)
        {
            return;
        }

        EnsureThemeHook();
        Register(image);
        Apply(image);
    }

    private static void OnIconUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is Image image)
        {
            Unregister(image);
        }
    }

    private static void EnsureThemeHook()
    {
        if (_themeHooked)
        {
            return;
        }

        ThemeManager.Shared.ThemeChanged += OnThemeChanged;
        _themeHooked = true;
    }

    private static void Register(Image image)
    {
        foreach (var reference in ActiveIcons)
        {
            if (reference.TryGetTarget(out var target) && ReferenceEquals(target, image))
            {
                return;
            }
        }

        ActiveIcons.Add(new WeakReference<Image>(image));
    }

    private static void Unregister(Image image)
        => ActiveIcons.RemoveAll(reference => !reference.TryGetTarget(out var target) || ReferenceEquals(target, image));

    private static void OnThemeChanged(object? sender, EventArgs e)
    {
        for (var index = ActiveIcons.Count - 1; index >= 0; index--)
        {
            if (!ActiveIcons[index].TryGetTarget(out var image))
            {
                ActiveIcons.RemoveAt(index);
                continue;
            }

            Apply(image);
        }
    }

    private static void Apply(Image image)
    {
        var asset = GetAsset(image);
        if (string.IsNullOrWhiteSpace(asset))
        {
            return;
        }

        image.Source = Resolve(asset!, ThemeManager.Shared.IsDark);
    }

    /// <summary>解析并缓存冻结的图标。主题变化时按明暗分别命中缓存。</summary>
    public static ImageSource Resolve(string asset, bool isDark)
    {
        if (Cache.TryGetValue((asset, isDark), out var cached))
        {
            return cached;
        }

        var ink = ThemeManager.Shared.IsDark == isDark
            ? Application.Current?.TryFindResource("AppTextBrush") as SolidColorBrush
            : null;
        ImageSource? result = RibbonGlyph.Create(asset, ink ?? (isDark ? Brushes.WhiteSmoke : Brushes.MidnightBlue));
        if (result is null)
        {
            var original = new BitmapImage(new Uri($"pack://application:,,,/assets/{asset}", UriKind.Absolute));
            result = isDark ? InvertRgb(original) : original;
        }

        if (result.CanFreeze)
        {
            result.Freeze();
        }

        Cache[(asset, isDark)] = result;
        return result;
    }

    private static ImageSource InvertRgb(BitmapSource source)
    {
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var width = bgra.PixelWidth;
        var height = bgra.PixelHeight;
        var pixels = new byte[width * height * 4];
        bgra.CopyPixels(pixels, width * 4, 0);

        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index] = (byte)(255 - pixels[index]);         // B
            pixels[index + 1] = (byte)(255 - pixels[index + 1]); // G
            pixels[index + 2] = (byte)(255 - pixels[index + 2]); // R
            // alpha 原样保留
        }

        var inverted = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        inverted.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
        return inverted;
    }
}
