namespace InkboardPdfStudio.Models;

public enum NewDocumentKind
{
    Pdf,
    Whiteboard,
}

public enum WhiteboardBackgroundPattern
{
    Blank,
    Dots,
    Grid,
    NarrowRuled,
    WideRuled,
}

public sealed record PdfCreationOptions(double Width, double Height, string BackgroundColor, double Margin);

public sealed record WhiteboardCreationOptions(string BackgroundColor, WhiteboardBackgroundPattern Pattern);

public sealed record WhiteboardAppearance(string BackgroundColor, WhiteboardBackgroundPattern Pattern)
{
    public static WhiteboardAppearance Default { get; } = new("#F9FAFC", WhiteboardBackgroundPattern.Dots);
}
