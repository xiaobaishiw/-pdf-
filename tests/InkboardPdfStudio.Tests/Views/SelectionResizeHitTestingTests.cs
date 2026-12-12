using System.IO;

namespace InkboardPdfStudio.Tests.Views;

/// <summary>
/// 选框缩放命中回归：命中必须“精准到线/手柄上”——
/// 角部只认可见角手柄方块，边部只认边线细带（±3px）；
/// 旧实现的 24×24 隐形盒（hitRadius=12）会让线内/线外的拖动误触发单向缩放。
/// </summary>
public static class SelectionResizeHitTestingTests
{
    public static void Run()
    {
        foreach (var workspace in new[]
                 {
                     "PdfWorkspace.xaml.cs",
                     "ContinuousPageSurface.xaml.cs",
                     "WhiteboardWorkspace.xaml.cs",
                 })
        {
            var path = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "src", "InkboardPdfStudio", "Views", "Controls", workspace));
            var source = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);

            TestAssert.True(
                source.Contains("const double handleHalf = 8;", StringComparison.Ordinal) &&
                source.Contains("const double edgeBand = 3;", StringComparison.Ordinal),
                $"{workspace}: 选框命中必须是“角手柄方块 + 边线细带”两档精确几何。");
            TestAssert.True(
                !source.Contains("hitRadius = 12", StringComparison.Ordinal) &&
                !source.Contains("hitRadius * 2", StringComparison.Ordinal),
                $"{workspace}: 旧的 24×24 隐形命中盒不得回潮（线内拖动会误触发缩放）。");
            TestAssert.True(
                source.Contains("spanX = Math.Max(0, visualBounds.Width - (handleHalf * 2))", StringComparison.Ordinal) &&
                source.Contains("spanY = Math.Max(0, visualBounds.Height - (handleHalf * 2))", StringComparison.Ordinal),
                $"{workspace}: 边线细带必须在角区让位，避免边界歧义。");
        }
    }
}
