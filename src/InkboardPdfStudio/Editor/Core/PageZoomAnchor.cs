using System.Windows;

namespace InkboardPdfStudio.Editor.Core;

/// <summary>Keep the point on the paper proportional and the gap outside it in fixed DIPs.</summary>
public readonly record struct PageZoomAnchor(Point Fraction, Vector Gap)
{
    public static PageZoomAnchor Capture(Point local, Size size)
    {
        var paper = new Point(Math.Clamp(local.X, 0, size.Width), Math.Clamp(local.Y, 0, size.Height));
        return new PageZoomAnchor(
            new Point(size.Width > 0 ? paper.X / size.Width : 0, size.Height > 0 ? paper.Y / size.Height : 0),
            local - paper);
    }

    public Point Resolve(Size size) => new Point(Fraction.X * size.Width, Fraction.Y * size.Height) + Gap;
}
