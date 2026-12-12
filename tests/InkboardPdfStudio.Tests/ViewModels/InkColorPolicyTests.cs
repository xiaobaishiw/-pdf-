using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.Services.Documents;
using InkboardPdfStudio.ViewModels;
using InkboardPdfStudio.Views.Controls;

namespace InkboardPdfStudio.Tests.ViewModels;

/// <summary>
/// 暗色模式“颜色翻转”策略：只作用于白板文档；PDF 文档永远保持文档本色
/// （白纸页上的黑色字迹若翻白会直接消失）。同时锁死持久化写“作者色”
/// 而非显示色，防止显示色被烤进文档。
/// </summary>
public static class InkColorPolicyTests
{
    public static void Run()
    {
        try
        {
            ThemeDisplayColor.IsDarkOverride = true;
            PdfDocument_ShouldNeverFlipInkOrSurface();
            WhiteboardDocument_ShouldFlipOnDarkSurface();
            Persistence_ShouldStoreAuthoredColorNotDisplayColor();
        }
        finally
        {
            ThemeDisplayColor.IsDarkOverride = null;
        }
    }

    private static void PdfDocument_ShouldNeverFlipInkOrSurface()
    {
        var viewModel = CreateLoadedPdfViewModel();
        try
        {
            TestAssert.True(!viewModel.IsWhiteboardDarkSurface,
                "PDF 文档不得判定为深色书写表面，否则黑色字迹会被翻白而在白纸上消失。");
            TestAssert.True(!viewModel.EffectiveWhiteboardBackgroundColor.Contains("000000", StringComparison.OrdinalIgnoreCase),
                "PDF 场景不得把白板背景翻成纯黑。");
            TestAssert.True(ThemeDisplayColor.MapInk(ThemeDisplayColor.DefaultInkBlack, viewModel.IsWhiteboardDarkSurface)
                == ThemeDisplayColor.DefaultInkBlack);
        }
        finally
        {
            viewModel.TryCloseDocument(new PassThroughPromptService());
        }
    }

    private static void WhiteboardDocument_ShouldFlipOnDarkSurface()
    {
        var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"inkboard-color-policy-{Guid.NewGuid():N}");
        var path = System.IO.Path.Combine(directory, "canvas.inkboard");
        try
        {
            var whiteboardService = new WhiteboardDocumentService();
            whiteboardService.Create(path);
            var viewModel = new EditorViewModel(
                new PdfDocumentService(), new PdfFileDialogService(), new PdfThumbnailService(),
                new PdfPageImageService(), new PdfTextSelectionService(), new WindowsOfflineOcrService(),
                new ClipboardService(), new StubPersistenceService(),
                whiteboardDocumentService: whiteboardService);
            viewModel.OpenDocument(path);
            try
            {
                // 默认浅色背景在暗色主题下翻纯黑 → 属于深色表面 → 黑色字迹翻白。
                TestAssert.True(viewModel.IsWhiteboardDarkSurface,
                    "白板文档在暗色主题（浅背景翻黑）下应启用字迹翻白。");
                TestAssert.True(viewModel.EffectiveWhiteboardBackgroundColor == "#FF000000");
                TestAssert.True(ThemeDisplayColor.MapInk(ThemeDisplayColor.DefaultInkBlack, viewModel.IsWhiteboardDarkSurface)
                    == ThemeDisplayColor.InvertedInkWhite);
            }
            finally
            {
                viewModel.TryCloseDocument(new PassThroughPromptService());
            }
        }
        finally
        {
            if (System.IO.Directory.Exists(directory))
            {
                System.IO.Directory.Delete(directory, true);
            }
        }
    }

    private static void Persistence_ShouldStoreAuthoredColorNotDisplayColor()
    {
        // 模拟暗色白板深色表面：作者色黑、显示色白。
        var stroke = CreateStroke(ThemeDisplayColor.InvertedInkWhite);
        HandwritingLayer.SetStrokeAuthoredColor(stroke, ThemeDisplayColor.DefaultInkBlack);

        var converted = HandwritingStrokeCollectionConverter.Convert(new StrokeCollection { stroke }, 1);
        TestAssert.Equal(1, converted.Count);
        TestAssert.True(converted[0].Color.R == ThemeDisplayColor.DefaultInkBlack.R
                        && converted[0].Color.G == ThemeDisplayColor.DefaultInkBlack.G
                        && converted[0].Color.B == ThemeDisplayColor.DefaultInkBlack.B,
            "持久化必须写作者色（黑），不能写显示色（白）。");

        // 无作者色登记的外部笔迹以自身颜色为准。
        var plain = CreateStroke(Color.FromRgb(0x22, 0x44, 0x66));
        var plainConverted = HandwritingStrokeCollectionConverter.Convert(new StrokeCollection { plain }, 1);
        TestAssert.True(plainConverted[0].Color.R == 0x22
                        && plainConverted[0].Color.G == 0x44
                        && plainConverted[0].Color.B == 0x66);
    }

    private static Stroke CreateStroke(Color color)
    {
        var points = new StylusPointCollection
        {
            new StylusPoint(10, 10),
            new StylusPoint(20, 20),
        };
        var stroke = new Stroke(points)
        {
            DrawingAttributes = new DrawingAttributes { Color = color, Width = 2, Height = 2 },
        };
        return stroke;
    }

    private static EditorViewModel CreateLoadedPdfViewModel()
    {
        var viewModel = new EditorViewModel(
            new PdfDocumentService(), new PdfFileDialogService(), new PdfThumbnailService(),
            new PdfPageImageService(), new PdfTextSelectionService(), new WindowsOfflineOcrService(),
            new ClipboardService(), new StubPersistenceService());
        viewModel.EnsureInitialDocumentLoadedAsync().GetAwaiter().GetResult();
        return viewModel;
    }

    private sealed class StubPersistenceService : IHandwritingPersistenceService
    {
        public HandwritingDocumentState LoadEditableState(string pdfPath)
            => new(pdfPath, Array.Empty<InkboardPdfStudio.Editor.Ink.HandwritingPageState>());

        public void SaveEditableState(string pdfPath, HandwritingDocumentState state)
        {
        }

        public void MergeIntoPdf(string pdfPath, HandwritingDocumentState state)
        {
        }
    }

    private sealed class PassThroughPromptService : IUnsavedChangesPromptService
    {
        public UnsavedChangesDecision ConfirmClose(string documentTitle) => UnsavedChangesDecision.DontSave;
    }
}
