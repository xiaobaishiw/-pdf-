using System.Windows;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.Services.Documents;

/// <summary>
/// 跨文件/跨图层复制粘贴回归：内容剪贴板承载字迹/图片/整页三类载荷且互斥识别；
/// 显式尺寸粘贴（复制粘贴保持原尺寸）必须遵守与初始放置一致的指针落点与页面夹取。
/// </summary>
public static class ContentClipboardTests
{
    public static void Run()
    {
        Clipboard_ShouldRoundTripAllPayloadKinds();
        ExplicitImageBounds_ShouldKeepPointerPlacementAndClamping();
    }

    private static void Clipboard_ShouldRoundTripAllPayloadKinds()
    {
        var ink = new ClipboardInkContent(new byte[] { 1, 2, 3 });
        ContentClipboard.Set(ink);
        TestAssert.Equal(ink, ContentClipboard.Get<ClipboardInkContent>());
        TestAssert.True(ContentClipboard.Get<ClipboardImageContent>() is null, "载荷类型必须互斥识别。");
        TestAssert.Equal(ink, ContentClipboard.GetCurrentOrSystem(), "读取必须命中内部缓存。");

        var image = new ClipboardImageContent(new[]
        {
            new ClipboardImagePayload(new byte[] { 4, 5 }, 100, 60, 15),
        });
        ContentClipboard.Set(image);
        TestAssert.Equal(image, ContentClipboard.Get<ClipboardImageContent>());
        TestAssert.True(ContentClipboard.Get<ClipboardInkContent>() is null);

        var page = new ClipboardPageContent(1600, 1000, new byte[] { 6 }, new byte[] { 7 }, Array.Empty<ClipboardImagePayload>());
        ContentClipboard.Set(page);
        TestAssert.Equal(page, ContentClipboard.Get<ClipboardPageContent>());

        // 系统剪贴板持久化用的序列化往返（跨重启恢复依赖它）。
        var json = System.Text.Json.JsonSerializer.Serialize(page, page.GetType());
        var restored = System.Text.Json.JsonSerializer.Deserialize<ClipboardPageContent>(json);
        TestAssert.True(restored is not null, "页面载荷必须可序列化往返。");
        TestAssert.Equal(page.SourcePageWidth, restored!.SourcePageWidth);
        TestAssert.True(restored.BackgroundPng is { Length: 1 }, "底图字节不得在序列化中丢失。");

        ContentClipboard.Clear();
        TestAssert.True(ContentClipboard.Current is null, "清空后必须无载荷。");
        TestAssert.True(ContentClipboard.LocalDataStore is not null &&
            ContentClipboard.GetCurrentOrSystem() is ClipboardPageContent { SourcePageWidth: 1600, BackgroundPng.Length: 1 },
            "隔离的 WPF 数据对象应能在重置缓存后恢复页面。");
        ContentClipboard.LocalDataStore = new System.Windows.DataObject();
    }

    private static void ExplicitImageBounds_ShouldKeepPointerPlacementAndClamping()
    {
        // 复制粘贴保持原尺寸：以指针为中心，PDF 夹回页面、白板不夹。
        var atPointer = EditorViewModel.ComputeExplicitImageBounds(
            1000, 800, 200, 100, new Point(300, 250), clampToPage: true);
        TestAssert.True(
            Math.Abs(atPointer.X - 200) < 0.001 && Math.Abs(atPointer.Y - 200) < 0.001,
            "显式尺寸粘贴必须以指针为中心。");

        var clamped = EditorViewModel.ComputeExplicitImageBounds(
            1000, 800, 200, 100, new Point(990, 790), clampToPage: true);
        TestAssert.True(
            Math.Abs(clamped.X - 800) < 0.001 && Math.Abs(clamped.Y - 700) < 0.001,
            "PDF 粘贴仍须夹回页面边界。");

        var unclamped = EditorViewModel.ComputeExplicitImageBounds(
            1000, 800, 200, 100, new Point(990, 790), clampToPage: false);
        TestAssert.True(
            Math.Abs(unclamped.X - 890) < 0.001 && Math.Abs(unclamped.Y - 740) < 0.001,
            "白板粘贴必须原位放置，不夹回画布原点。");
    }
}
