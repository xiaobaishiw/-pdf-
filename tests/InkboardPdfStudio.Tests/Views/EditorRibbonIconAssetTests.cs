using System.Drawing;
using System.IO;

namespace InkboardPdfStudio.Tests.Views;

public static class EditorRibbonIconAssetTests
{
    public static void Run()
    {
        GeneratedEditorRibbonIcons_ShouldBeTransparentAtTheEdges();
        GeneratedEditorRibbonIcons_ShouldBeCenteredInTheirCanvas();
    }

    private static void GeneratedEditorRibbonIcons_ShouldBeTransparentAtTheEdges()
    {
        foreach (var iconPath in GetGeneratedIconPaths())
        {
            using var bitmap = new Bitmap(iconPath);
            var width = bitmap.Width;
            var height = bitmap.Height;

            for (var x = 0; x < width; x++)
            {
                TestAssert.Equal(0, bitmap.GetPixel(x, 0).A, $"Top edge should be transparent for {Path.GetFileName(iconPath)}.");
                TestAssert.Equal(0, bitmap.GetPixel(x, height - 1).A, $"Bottom edge should be transparent for {Path.GetFileName(iconPath)}.");
            }

            for (var y = 0; y < height; y++)
            {
                TestAssert.Equal(0, bitmap.GetPixel(0, y).A, $"Left edge should be transparent for {Path.GetFileName(iconPath)}.");
                TestAssert.Equal(0, bitmap.GetPixel(width - 1, y).A, $"Right edge should be transparent for {Path.GetFileName(iconPath)}.");
            }
        }
    }

    private static void GeneratedEditorRibbonIcons_ShouldBeCenteredInTheirCanvas()
    {
        foreach (var iconPath in GetGeneratedIconPaths())
        {
            using var bitmap = new Bitmap(iconPath);
            var bounds = GetOpaqueBounds(bitmap);

            var centerX = (bounds.Left + bounds.Right) / 2.0;
            var centerY = (bounds.Top + bounds.Bottom) / 2.0;
            var canvasCenterX = (bitmap.Width - 1) / 2.0;
            var canvasCenterY = (bitmap.Height - 1) / 2.0;

            TestAssert.True(
                Math.Abs(centerX - canvasCenterX) <= 1.5,
                $"{Path.GetFileName(iconPath)} should be horizontally centered.");

            TestAssert.True(
                Math.Abs(centerY - canvasCenterY) <= 1.5,
                $"{Path.GetFileName(iconPath)} should be vertically centered.");
        }
    }

    private static Rectangle GetOpaqueBounds(Bitmap bitmap)
    {
        var minX = bitmap.Width;
        var minY = bitmap.Height;
        var maxX = -1;
        var maxY = -1;

        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).A == 0)
                {
                    continue;
                }

                if (x < minX)
                {
                    minX = x;
                }

                if (y < minY)
                {
                    minY = y;
                }

                if (x > maxX)
                {
                    maxX = x;
                }

                if (y > maxY)
                {
                    maxY = y;
                }
            }
        }

        TestAssert.True(maxX >= 0, $"Expected {bitmap} to contain opaque pixels.");
        return Rectangle.FromLTRB(minX, minY, maxX, maxY);
    }

    private static IEnumerable<string> GetGeneratedIconPaths()
    {
        var baseDir = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "..",
            "src",
            "assets"));

        return new[]
        {
            "icon-select.png",
            "icon-pen.png",
            "icon-highlighter.png",
            "icon-eraser.png",
            "icon-shape.png",
            "icon-lasso.png",
            "icon-comment.png",
            "icon-signatur.png",
            "icon-more.png",
            "icon-text.png",
            "icon-underline.png",
            "icon-picture.png",
            "icon-link.png",
            "icon-ocr.png",
            "icon-export-pdf.png",
            "icon-rotate.png",
            "icon-crop.png",
            "icon-split.png",
            "icon-merge.png",
            "icon-delete-page.png",
            "icon-save.png",
        }.Select(name => Path.Combine(baseDir, name));
    }
}
