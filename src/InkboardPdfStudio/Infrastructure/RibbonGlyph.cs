using System.Windows;
using System.Windows.Media;

namespace InkboardPdfStudio.Infrastructure;

/// <summary>Ribbon artwork in a shared 24 DIP coordinate system, keyed by the existing asset IDs.</summary>
internal static class RibbonGlyph
{
    public static DrawingImage? Create(string asset, Brush foreground)
    {
        // Several original 24 px files depict unrelated commands (notably Save and Rotate).
        // Keep the public asset IDs, and draw the same shapes at any DPI or theme.
        var path = asset switch
        {
            "add-text" => "M3,7 V4 H17 V7 M10,4 V19 M6,19 H12 M15,16 H22 M18.5,12.5 V19.5",
            "icon-text.png" => "M4,7 V4 H20 V7 M12,4 V20 M8,20 H16",
            "icon-underline.png" => "M6,4 V11 A6,6 0 0 0 18,11 V4 M4,21 H20",
            "icon-picture.png" => "M5,4 H19 Q21,4 21,6 V18 Q21,20 19,20 H5 Q3,20 3,18 V6 Q3,4 5,4 Z M3,16 L8,11 13,16 16,13 21,18 M17,9 A1.5,1.5 0 1 1 14,9 A1.5,1.5 0 1 1 17,9",
            "icon-link.png" => "M10,7 L12.5,4.5 A5,5 0 0 1 19.5,11.5 L17,14 M7,10 L4.5,12.5 A5,5 0 0 0 11.5,19.5 L14,17 M8.5,15.5 L15.5,8.5",
            "icon-ocr.png" => "M3,8 V5 Q3,3 5,3 H8 M16,3 H19 Q21,3 21,5 V8 M21,16 V19 Q21,21 19,21 H16 M8,21 H5 Q3,21 3,19 V16 M8,8 H16 M12,8 V16 M10,16 H14",
            "icon-export-pdf.png" => "M11,4 H5 Q3,4 3,6 V19 Q3,21 5,21 H18 Q20,21 20,19 V13 M10,14 L21,3 M14,3 H21 V10",
            "icon-rotate.png" => "M20,9 A8.5,8.5 0 1 0 20.3,15 M20,3 V9 H14 M9,10 H14 V15 H9 Z",
            "icon-crop.png" => "M6,2 V16 Q6,18 8,18 H22 M2,6 H16 Q18,6 18,8 V22",
            "icon-split.png" => "M8,4 H4 Q3,4 3,5 V19 Q3,20 4,20 H8 M16,4 H20 Q21,4 21,5 V19 Q21,20 20,20 H16 M12,3 V6 M12,10 V14 M12,18 V21",
            "icon-merge.png" => "M5,20 V17 Q5,15 7,14 L10,12 Q12,11 12,9 V3 M19,20 V17 Q19,15 17,14 L14,12 Q12,11 12,9 M7.5,7.5 L12,3 16.5,7.5",
            "icon-delete-page.png" => "M3,6 H21 M9,6 V3 H15 V6 M5.5,6 L6.5,19 Q6.7,21 8.5,21 H15.5 Q17.3,21 17.5,19 L18.5,6 M10,10 V17 M14,10 V17",
            "icon-save.png" => "M5,3 H16 L21,8 V19 Q21,21 19,21 H5 Q3,21 3,19 V5 Q3,3 5,3 Z M7,3 V9 H16 V3 M7,21 V14 H17 V21",
            "study-notes" => "M5,21 V5 Q5,3 7,3 H17 Q19,3 19,5 V21 L12,16.5 Z M9,8 H15 M9,12 H13",
            "document-contents" => "M3,5 H5 M9,5 H21 M3,12 H5 M9,12 H18 M3,19 H5 M9,19 H21",
            "page-manager" => "M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z",
            "open" => "M3,16 V6 Q3,4 5,4 H10 L13,7 H18 Q20,7 20,9 M5,20 Q3,20 3,18 L6,11 H22 L19,19 Q18,20 17,20 Z",
            "page-add" => "M6,3 H14 L20,9 V19 Q20,21 18,21 H6 Q4,21 4,19 V5 Q4,3 6,3 Z M14,3 V9 H20 M12,11 V17 M9,14 H15",
            "page-margin" => "M4,3 H20 V21 H4 Z M8,8 H16 M8,12 H16 M8,16 H13",
            "thumbnails" => "M5,3 H19 Q21,3 21,5 V19 Q21,21 19,21 H5 Q3,21 3,19 V5 Q3,3 5,3 Z M10,3 V21 M6,8 H7 M6,12 H7 M6,16 H7",
            "layers" => "M3,8 L12,3 21,8 12,13 Z M3,12 L12,17 21,12 M3,16 L12,21 21,16",
            "page-single" => "M7,3 H17 Q19,3 19,5 V19 Q19,21 17,21 H7 Q5,21 5,19 V5 Q5,3 7,3 Z M9,8 H15 M9,12 H15 M9,16 H12",
            "page-continuous" => "M5,3 V8 Q5,10 7,10 H17 Q19,10 19,8 V3 M5,21 V16 Q5,14 7,14 H17 Q19,14 19,16 V21 M9,6 H15 M9,18 H15",
            "pen-buttons" => "M4,20 L5,15 16,4 Q18,2 20,4 Q22,6 20,8 L9,19 Z M14,6 L18,10 M10,14 L13,11 M15,20 H21 M18,17 V17.2",
            "comment-settings" => "M3,7 H6 M12,7 H21 M3,17 H12 M18,17 H21 M12,7 A3,3 0 1 1 6,7 A3,3 0 1 1 12,7 M18,17 A3,3 0 1 1 12,17 A3,3 0 1 1 18,17",
            "limit-top" => "M4,3 H20 M12,21 V7 M6.5,12.5 L12,7 17.5,12.5",
            "limit-bottom" => "M4,21 H20 M12,3 V17 M6.5,11.5 L12,17 17.5,11.5",
            "limit-left" => "M3,4 V20 M21,12 H7 M12.5,6.5 L7,12 12.5,17.5",
            "limit-right" => "M21,4 V20 M3,12 H17 M11.5,6.5 L17,12 11.5,17.5",
            "protection" => "M7,10 V8 A5,5 0 0 1 17,8 V10 M6,10 H18 Q20,10 20,12 V19 Q20,21 18,21 H6 Q4,21 4,19 V12 Q4,10 6,10 Z M12,14 V17",
            "history" => "M3,4 V10 H9 M3.2,10 A9,9 0 1 1 4.2,16.5 M12,7.5 V12 L15.5,14.2",
            "undo" => "M8,4 L3,9 8,14 M3,9 H14 Q21,9 21,16 V19",
            "redo" => "M16,4 L21,9 16,14 M21,9 H10 Q3,9 3,16 V19",
            _ => null
        };
        if (path is null)
        {
            return null;
        }

        var pen = new Pen(foreground, 1.8)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        var group = new DrawingGroup();
        using (var drawing = group.Open())
        {
            drawing.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 24, 24));
            drawing.DrawGeometry(null, pen, Geometry.Parse(path));
        }

        return new DrawingImage(group);
    }
}
