using System.Windows;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Ocr;

namespace InkboardPdfStudio.Services.Text;

/// <summary>Project the same OCR rows and picture stack for selection and handout export.</summary>
internal static class PageTextOverlays
{
    internal readonly record struct Picture(string Id, Rect Box, double Angle)
    {
        internal TextQuad Quad => TextQuad.FromRect(new Rect(0, 0, 1, 1))
            .Map(PdfTextMark.ImageTransform(Box, Angle).Transform);
    }

    internal static PageTextIndex Merge(PageTextIndex native, RecognizedPage? recognized, Picture[] inserted)
    {
        if (recognized == null && inserted.Length == 0) return native;
        var pictures = inserted.Select(image => image.Quad).ToArray();
        IEnumerable<TextLine> Visible(IEnumerable<TextLine> lines, int above)
        {
            foreach (var line in lines)
            {
                if (line.Excluded) continue;
                if (pictures.Length == 0 && native.Space.Bounds.Contains(line.Bounds)) { yield return line; continue; }
                var atoms = new List<TextAtom>();
                foreach (var a in line.Atoms)
                {
                    var p = a.Quad.Center;
                    if (native.Space.Bounds.Contains(p) && !pictures.Skip(above).Any(q => q.Contains(p))) atoms.Add(a);
                    else if (atoms.Count > 0)
                    {
                        if (atoms.Any(g => !g.IsSpace)) yield return new TextLine(atoms);
                        atoms = [];
                    }
                }
                if (atoms.Any(g => !g.IsSpace)) yield return new TextLine(atoms);
            }
        }
        var imageLines = inserted.SelectMany((img, i) => Visible(recognized?.Inserted.FirstOrDefault(x => x.Id == img.Id)?
            .Project(img.Box, img.Angle) ?? [], i + 1));
        return new(native.Space, PageTextIndex.MergeRecognized(Visible(native.Lines, 0),
            Visible(recognized?.Lines ?? [], 0).Concat(imageLines)));
    }
}
