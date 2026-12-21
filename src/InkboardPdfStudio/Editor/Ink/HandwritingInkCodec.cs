using System.IO;
using System.Windows.Ink;

namespace InkboardPdfStudio.Editor.Ink;

public static class HandwritingInkCodec
{
    public static string? Encode(StrokeCollection strokes)
    {
        if (strokes.Count == 0)
        {
            return null;
        }

        using var stream = new MemoryStream();
        strokes.Save(stream, compress: true);
        return Convert.ToBase64String(stream.GetBuffer(), 0, checked((int)stream.Length));
    }

    public static bool TryDecode(string? encoded, out StrokeCollection strokes)
    {
        strokes = new StrokeCollection();
        if (string.IsNullOrWhiteSpace(encoded))
        {
            return false;
        }

        try
        {
            var bytes = Convert.FromBase64String(encoded);
            using var stream = new MemoryStream(bytes, writable: false);
            strokes = new StrokeCollection(stream);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (InvalidDataException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
