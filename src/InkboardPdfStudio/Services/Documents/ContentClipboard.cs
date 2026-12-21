using System.Windows;
using System.Windows.Media.Imaging;
using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>
/// 应用内容剪贴板：承载字迹、图片、整页三类内容，供跨文件、跨图层复制粘贴使用。
/// 与系统图像剪贴板互补：粘贴时优先本剪贴板，为空再回退系统剪贴板图片。
/// </summary>
public abstract record ClipboardContent;

public sealed record ClipboardInkContent(byte[] Strokes) : ClipboardContent;

public sealed record ClipboardImagePayload(
    byte[] ImagePng,
    double DisplayWidth,
    double DisplayHeight,
    double Rotation);

public sealed record ClipboardImageContent(IReadOnlyList<ClipboardImagePayload> Images) : ClipboardContent;

public sealed record ClipboardPageContent(
    int SourcePageWidth,
    int SourcePageHeight,
    byte[]? BackgroundPng,
    byte[] InkStrokes,
    IReadOnlyList<ClipboardImagePayload> Images) : ClipboardContent;

public static class ContentClipboard
{
    /// <summary>
    /// 系统剪贴板专用格式：内容同时写入系统剪贴板（软件内优先读内部缓存），
    /// 便于跨重启保留、且不被普通图像剪贴板内容挤掉判定。
    /// </summary>
    private const string SystemClipboardFormat = "InkboardStudio.ContentClipboard";

    private static ClipboardContent? _current;

    // An isolated host can use its own WPF data object without touching
    // another application's clipboard. The desktop uses the system by default.
    internal static System.Windows.IDataObject? LocalDataStore { get; set; }

    public static ClipboardContent? Current
    {
        get => _current;
        set => _current = value;
    }

    public static T? Get<T>()
        where T : ClipboardContent
        => _current as T;

    public static void Clear()
        => _current = null;

    /// <summary>写入内部剪贴板，并尽力同步到系统剪贴板专用格式。</summary>
    public static void Set(ClipboardContent content)
    {
        _current = content;
        TryWriteSystemClipboard(content);
    }

    /// <summary>读取：内部剪贴板优先，为空时回退系统剪贴板专用格式。</summary>
    public static ClipboardContent? GetCurrentOrSystem()
        => _current ?? TryReadSystemClipboard();

    private static void TryWriteSystemClipboard(ClipboardContent content)
    {
        try
        {
            var kind = content switch
            {
                ClipboardInkContent => "ink",
                ClipboardImageContent => "images",
                ClipboardPageContent => "page",
                _ => null,
            };
            if (kind is null)
            {
                return;
            }

            var json = System.Text.Json.JsonSerializer.Serialize(content, content.GetType());
            var value = kind + "\n" + json;
            if (LocalDataStore is { } local) local.SetData(SystemClipboardFormat, value);
            else System.Windows.Clipboard.SetData(SystemClipboardFormat, value);
        }
        catch (Exception ex)
        {
            // 系统剪贴板不可写不影响软件内粘贴（内部缓存仍然有效）。
            DebugLog.WriteException("Content clipboard system write failed", ex);
        }
    }

    private static ClipboardContent? TryReadSystemClipboard()
    {
        try
        {
            var value = LocalDataStore is { } local
                ? local.GetData(SystemClipboardFormat) : System.Windows.Clipboard.GetData(SystemClipboardFormat);
            if (value is string text)
            {
                var separator = text.IndexOf('\n');
                if (separator > 0)
                {
                    var kind = text[..separator];
                    var json = text[(separator + 1)..];
                    return kind switch
                    {
                        "ink" => System.Text.Json.JsonSerializer.Deserialize<ClipboardInkContent>(json),
                        "images" => System.Text.Json.JsonSerializer.Deserialize<ClipboardImageContent>(json),
                        "page" => System.Text.Json.JsonSerializer.Deserialize<ClipboardPageContent>(json),
                        _ => null,
                    };
                }
            }
        }
        catch (Exception ex)
        {
            DebugLog.WriteException("Content clipboard system read failed", ex);
        }

        return null;
    }
}

/// <summary>图片批注在剪贴板中的可移植快照（PNG 字节 + 显示尺寸 + 旋转角）。</summary>
public static class ClipboardImagePayloadFactory
{
    public static ClipboardImagePayload? FromBitmapSource(
        BitmapSource? image,
        double displayWidth,
        double displayHeight,
        double rotation)
    {
        if (image is null)
        {
            return null;
        }

        var png = ImageDecodeService.EncodeToPngBytes(image);
        return png is null
            ? null
            : new ClipboardImagePayload(png, displayWidth, displayHeight, rotation);
    }

    public static BitmapSource? ToBitmapSource(ClipboardImagePayload payload)
        => ImageDecodeService.LoadFromBytes(payload.ImagePng, "clipboard-image.png");
}
