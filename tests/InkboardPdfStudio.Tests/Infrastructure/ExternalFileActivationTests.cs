using InkboardPdfStudio.Infrastructure;

namespace InkboardPdfStudio.Tests.Infrastructure;

/// <summary>
/// 外部文件激活路径过滤：文件关联/拖拽只接受 .pdf 与 .inkboard（大小写不敏感），
/// 其余参数原样丢弃且保持输入顺序。
/// </summary>
public static class ExternalFileActivationTests
{
    public static void Run()
    {
        SupportedExtensions_ShouldBeAccepted();
        UnsupportedArguments_ShouldBeFiltered();
        NullOrEmptyArguments_ShouldReturnEmpty();
    }

    private static void SupportedExtensions_ShouldBeAccepted()
    {
        var paths = SingleInstanceActivation.GetSupportedDocumentPaths(
        [
            @"C:\docs\report.pdf",
            @"C:\docs\whiteboard.inkboard",
            @"C:\docs\UPPER.PDF",
            @"C:\docs\mixed.InkBoard",
        ]);

        TestAssert.Equal(4, paths.Count);
        TestAssert.Equal(@"C:\docs\report.pdf", paths[0]);
        TestAssert.Equal(@"C:\docs\whiteboard.inkboard", paths[1]);
        TestAssert.Equal(@"C:\docs\UPPER.PDF", paths[2]);
        TestAssert.Equal(@"C:\docs\mixed.InkBoard", paths[3]);
    }

    private static void UnsupportedArguments_ShouldBeFiltered()
    {
        var paths = SingleInstanceActivation.GetSupportedDocumentPaths(
        [
            @"C:\docs\notes.txt",
            @"C:\docs\image.png",
            @"/regserver",
            @"",
            @"   ",
            @"C:\docs\report.pdf",
        ]);

        TestAssert.Equal(1, paths.Count);
        TestAssert.Equal(@"C:\docs\report.pdf", paths[0]);
    }

    private static void NullOrEmptyArguments_ShouldReturnEmpty()
    {
        TestAssert.Equal(0, SingleInstanceActivation.GetSupportedDocumentPaths(null).Count);
        TestAssert.Equal(0, SingleInstanceActivation.GetSupportedDocumentPaths(Array.Empty<string>()).Count);
    }
}
