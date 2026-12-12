using System.Windows;
using System.Windows.Media;
using InkboardPdfStudio.Editor.Core;
using InkboardPdfStudio.Infrastructure;
using InkboardPdfStudio.ViewModels;

namespace InkboardPdfStudio.Tests.ViewModels;

public static class CommentAnnotationViewModelTests
{
    public static void Run()
    {
        Bubble_ShouldScaleWithThePageAndStayOnItsAnchor();
        WhiteboardBubble_ShouldBeDocumentSizedInsteadOfScreenSized();
        HoverCardMetrics_ShouldKeepScreenSized();
        MoveAndScale_ShouldKeepTheAnchorInsideThePage();
        ResizeMarker_ShouldScaleUniformlyAndMoveTheAnchor();
        BoundaryRadius_ShouldClampPerComment();
        ApplySettings_ShouldCopyEveryCommentSetting();
        CommentBrushes_ShouldAdaptToDarkMode();
    }

    private static void Bubble_ShouldScaleWithThePageAndStayOnItsAnchor()
    {
        // The bubble belongs to the document: it grows with the page scale and stays
        // centered on the anchored page point.
        var comment = CommentAnnotationViewModel.Create(1, new Point(300, 420), 2.0);
        comment.UpdateDisplayPosition(2.0);

        AssertClose(CommentAnnotationViewModel.DefaultMarkerSize * 2, comment.DisplayMarkerSize, "The bubble should follow the page scale.");
        AssertClose(300, comment.X + (comment.DisplayMarkerSize / 2), "Bubble center should stay on the anchored page point.");
        AssertClose(420, comment.Y + (comment.DisplayMarkerSize / 2), "Bubble center should stay on the anchored page point.");

        comment.UpdateDisplayPosition(0.5);

        AssertClose(CommentAnnotationViewModel.DefaultMarkerSize * 0.5, comment.DisplayMarkerSize, "Zooming out should shrink the bubble with the page.");
        AssertClose(75, comment.X + (comment.DisplayMarkerSize / 2), "Zooming out should not drift the anchor.");
    }

    private static void WhiteboardBubble_ShouldBeDocumentSizedInsteadOfScreenSized()
    {
        // The whiteboard renders bubbles inside a LayoutTransform, so a world sized bubble
        // grows on screen exactly like the handwriting does.
        var comment = CommentAnnotationViewModel.Create(1, new Point(100, 200), 1.0);
        comment.UpdateDisplayPosition(1.0);

        AssertClose(CommentAnnotationViewModel.DefaultMarkerSize, comment.DisplayMarkerSize, "Whiteboard bubbles use document units.");
        AssertClose(100, comment.X + (comment.DisplayMarkerSize / 2), "Whiteboard anchor should stay fixed.");
        AssertClose(200, comment.Y + (comment.DisplayMarkerSize / 2), "Whiteboard anchor should stay fixed.");

        // The whiteboard zoom is applied by the workspace transform, so the world size stays
        // constant while the on screen size becomes MarkerSize x zoom.
        AssertClose(
            CommentAnnotationViewModel.DefaultMarkerSize * 2,
            comment.DisplayMarkerSize * 2,
            "Zooming in must scale the bubble on screen.");

        comment.MarkerSize = 48;

        AssertClose(48, comment.DisplayMarkerSize, "A custom bubble size is a document size too.");
        AssertClose(100, comment.X + (comment.DisplayMarkerSize / 2), "Resizing must keep the anchor centered.");
    }

    private static void HoverCardMetrics_ShouldKeepScreenSized()
    {
        // Hover cards live in a ToolTip (popup) window and stay readable at any zoom.
        var comment = new CommentAnnotationViewModel(1, 50, 50, "note")
        {
            CardWidth = 400,
            CardMinHeight = 160,
            CardPadding = 18,
            CardCornerRadius = 12,
            FontSize = 15,
        };

        comment.UpdateDisplayPosition(3.0);

        AssertClose(400, comment.DisplayCardWidth, "Hover card width should stay in screen units.");
        AssertClose(160, comment.DisplayCardMinHeight, "Hover card height should stay in screen units.");
        AssertClose(18, comment.DisplayCardPadding, "Hover card padding should stay in screen units.");
        AssertClose(12, comment.DisplayCardCornerRadius, "Hover card corner radius should stay in screen units.");
        AssertClose(15, comment.DisplayFontSize, "Hover card font size should stay in screen units.");
        AssertClose(CommentAnnotationViewModel.DefaultMarkerSize * 3, comment.DisplayMarkerSize, "The bubble itself follows the document scale.");
    }

    private static void MoveAndScale_ShouldKeepTheAnchorInsideThePage()
    {
        var comment = CommentAnnotationViewModel.Create(1, new Point(60, 60), 1.0);
        comment.UpdateDisplayPosition(1.0);
        var pageSize = new Size(200, 200);
        var markerSize = new Size(comment.DisplayMarkerSize, comment.DisplayMarkerSize);

        comment.MoveByDisplayDelta(new Vector(1000, 1000), 1.0, pageSize, markerSize);

        AssertClose(200 - (markerSize.Width / 2), comment.BaseX, "Moving should clamp by the bubble center.");
        AssertClose(200 - (markerSize.Height / 2), comment.BaseY, "Moving should clamp by the bubble center.");

        comment.ScaleAroundDisplayPoint(4, 4, new Point(0, 0), 1.0, pageSize, markerSize);

        AssertClose(200 - (markerSize.Width / 2), comment.BaseX, "Scaling should still clamp the bubble inside the page.");
        AssertClose(200 - (markerSize.Height / 2), comment.BaseY, "Scaling should still clamp the bubble inside the page.");
    }

    private static void ResizeMarker_ShouldScaleUniformlyAndMoveTheAnchor()
    {
        var comment = new CommentAnnotationViewModel(1, 200, 200, "hello");
        comment.MarkerSize = 28;
        var pageSize = new Size(1000, 800);

        // 以 (0,0) 为缩放基点放大 1.5 倍：方形图标等比缩放，锚点随基点按同比例位移。
        comment.ResizeMarker(1.5, new Point(0, 0), 1.0, pageSize);
        AssertClose(42, comment.MarkerSize, "The marker should scale by the uniform factor.");
        AssertClose(300, comment.BaseX, "The anchor should move away from the pivot by the same factor.");
        AssertClose(300, comment.BaseY, "The anchor should move away from the pivot by the same factor.");

        // 基点落在锚点上：只改尺寸、不位移。
        comment.ResizeMarker(2, new Point(300, 300), 1.0, pageSize);
        AssertClose(84, comment.MarkerSize, "A pivot on the anchor should only change the size.");
        AssertClose(300, comment.BaseX, "A pivot on the anchor should not move the anchor.");
        AssertClose(300, comment.BaseY, "A pivot on the anchor should not move the anchor.");

        // 尺寸钳制在 4..128。
        comment.ResizeMarker(100, new Point(300, 300), 1.0, pageSize);
        AssertClose(128, comment.MarkerSize, "Marker size should clamp to the maximum.");
        comment.ResizeMarker(0.0001, new Point(300, 300), 1.0, pageSize);
        AssertClose(4, comment.MarkerSize, "Marker size should clamp to the minimum.");

        // 非 1 页面缩放：displayPivot 先换算到文档坐标，再按因子位移。
        var zoomed = new CommentAnnotationViewModel(1, 200, 200, "hello") { MarkerSize = 20 };
        zoomed.ResizeMarker(2, new Point(100, 100), 2.0, pageSize);
        AssertClose(40, zoomed.MarkerSize, "The marker should scale at any page zoom.");
        AssertClose(350, zoomed.BaseX, "The pivot should convert to document coordinates before the anchor moves.");
        AssertClose(350, zoomed.BaseY, "The pivot should convert to document coordinates before the anchor moves.");

        // 锚点位移后仍钳制在页面内。
        var edge = new CommentAnnotationViewModel(1, 10, 10, "hello") { MarkerSize = 28 };
        edge.ResizeMarker(4, new Point(0, 0), 1.0, pageSize);
        AssertClose(112, edge.MarkerSize, "The marker should grow before the anchor clamp is applied.");
        AssertClose(78, edge.BaseX, "The anchor must stay inside the page after resizing.");
        AssertClose(78, edge.BaseY, "The anchor must stay inside the page after resizing.");
    }

    private static void BoundaryRadius_ShouldClampPerComment()
    {
        var comment = new CommentAnnotationViewModel(1, 0, 0, "hello");
        AssertClose(
            CommentAnnotationViewModel.DefaultBoundaryRadius,
            comment.BoundaryRadius,
            "New comments should start with the default boundary radius.");

        comment.BoundaryRadius = 500;
        AssertClose(250, comment.BoundaryRadius, "Boundary radius should clamp to the maximum.");
        comment.BoundaryRadius = -10;
        AssertClose(0, comment.BoundaryRadius, "Boundary radius should clamp to the minimum.");

        var restored = new CommentAnnotationViewModel(1, 0, 0, "hello", boundaryRadius: 130);
        AssertClose(130, restored.BoundaryRadius, "Boundary radius should be restorable per comment.");

        var legacy = new CommentAnnotationViewModel(1, 0, 0, "hello", boundaryRadius: null);
        AssertClose(
            CommentAnnotationViewModel.DefaultBoundaryRadius,
            legacy.BoundaryRadius,
            "Legacy documents without a stored radius should fall back to the default.");
    }

    private static void ApplySettings_ShouldCopyEveryCommentSetting()
    {
        var settings = new EditorToolSettingsViewModel(EditorToolKind.Comment, Color.FromRgb(1, 2, 3), 1, 1, false);
        settings.CommentBorderColor = Color.FromRgb(10, 20, 30);
        settings.CommentFillColor = Color.FromRgb(40, 50, 60);
        settings.CommentTextColor = Color.FromRgb(70, 80, 90);
        settings.CommentBorderThickness = 2.5;
        settings.CommentCardWidth = 420;
        settings.CommentCardMinHeight = 160;
        settings.CommentCardPadding = 18;
        settings.CommentCardCornerRadius = 10;
        settings.CommentFontSize = 15;
        settings.CommentShowHoverPreview = false;
        settings.CommentMarkerSize = 64;
        settings.CommentMarkerCornerRadius = 9;
        settings.CommentMarkerPadding = 5;
        settings.CommentBoundaryRadius = 120;

        var comment = new CommentAnnotationViewModel(1, 0, 0, "hello");
        comment.ApplySettings(settings);

        TestAssert.Equal(settings.Color, comment.MarkerColor);
        TestAssert.Equal(settings.CommentBorderColor, comment.BorderColor);
        TestAssert.Equal(settings.CommentFillColor, comment.FillColor);
        TestAssert.Equal(settings.CommentTextColor, comment.TextColor);
        AssertClose(2.5, comment.BorderThickness, "ApplySettings should copy the border thickness.");
        AssertClose(420, comment.CardWidth, "ApplySettings should copy the card width.");
        AssertClose(160, comment.CardMinHeight, "ApplySettings should copy the card min height.");
        AssertClose(18, comment.CardPadding, "ApplySettings should copy the card padding.");
        AssertClose(10, comment.CardCornerRadius, "ApplySettings should copy the card corner radius.");
        AssertClose(15, comment.FontSize, "ApplySettings should copy the font size.");
        TestAssert.True(!comment.ShowHoverPreview, "ApplySettings should copy the hover preview flag.");
        AssertClose(64, comment.MarkerSize, "ApplySettings should copy the marker size.");
        AssertClose(9, comment.MarkerCornerRadius, "ApplySettings should copy the marker corner radius.");
        AssertClose(5, comment.MarkerPadding, "ApplySettings should copy the marker padding.");
        AssertClose(120, comment.BoundaryRadius, "ApplySettings should copy the boundary radius.");
    }

    private static void CommentBrushes_ShouldAdaptToDarkMode()
    {
        var comment = new CommentAnnotationViewModel(1, 0, 0, "hello");
        comment.FillColor = Color.FromRgb(0xFF, 0xFD, 0xF4);
        comment.TextColor = Color.FromRgb(0x25, 0x31, 0x42);
        comment.MarkerColor = ThemeDisplayColor.DefaultInkBlack;
        comment.IsOnDarkDocumentSurface = true;

        try
        {
            ThemeDisplayColor.IsDarkOverride = true;
            TestAssert.Equal(ThemeDisplayColor.DarkFill, comment.FillBrush.Color, "暗色下浅色卡片填充应变深。");
            TestAssert.Equal(ThemeDisplayColor.DarkThemeText, comment.TextBrush.Color, "暗色下深色卡片文字应变白。");
            TestAssert.Equal(ThemeDisplayColor.InvertedInkWhite, comment.MarkerBrush.Color, "深色表面（白板翻黑）上的黑色图标应翻白。");

            comment.IsOnDarkDocumentSurface = false;
            TestAssert.Equal(ThemeDisplayColor.DefaultInkBlack, comment.MarkerBrush.Color, "PDF 页保持浅色，图标不翻转。");

            ThemeDisplayColor.IsDarkOverride = false;
            TestAssert.Equal(Color.FromRgb(0xFF, 0xFD, 0xF4), comment.FillBrush.Color, "浅色主题下填充恢复原色。");
            TestAssert.Equal(Color.FromRgb(0x25, 0x31, 0x42), comment.TextBrush.Color, "浅色主题下文字恢复原色。");
            TestAssert.Equal(ThemeDisplayColor.DefaultInkBlack, comment.MarkerBrush.Color, "浅色主题下图标恢复原色。");
        }
        finally
        {
            ThemeDisplayColor.IsDarkOverride = null;
        }
    }

    private static void AssertClose(double expected, double actual, string message)
        => TestAssert.True(
            Math.Abs(expected - actual) < 0.0001,
            $"{message} Expected {expected}, got {actual}.");
}
