using System.IO;
using System.Text;
using System.Windows;
using InkboardPdfStudio.Services.PdfEngine;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Services.Ocr;

internal sealed partial class OcrResultCache
{
    private const int FormatVersion = 1;
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

    // Bound decompressed data as well as file size. Reject the whole snapshot on
    // truncation, impossible counts or bad geometry; never restore a partial page.
    private sealed class Budget
    {
        private int _items = 1_000_000;
        private int _bytes = 8 * 1024 * 1024;

        public int Items(int count, int limit)
        {
            if (count < 0 || count > limit || count > _items) throw new InvalidDataException();
            _items -= count;
            return count;
        }

        public int Bytes(int count)
        {
            if (count is < 1 or > 16384 || count > _bytes) throw new InvalidDataException();
            _bytes -= count;
            return count;
        }
    }

    private static int Direction(int value) => value is -1 or 0 or 180 ? value : throw new InvalidDataException();

    private static void Encode(BinaryWriter writer, OcrCacheSnapshot snapshot)
    {
        var budget = new Budget();
        void Text(string value)
        {
            var data = Utf8.GetBytes(value);
            writer.Write((ushort)budget.Bytes(data.Length));
            writer.Write(data);
        }

        void Position(Point point)
        {
            writer.Write(point.X);
            writer.Write(point.Y);
        }

        void Lines(IReadOnlyList<TextLine> lines)
        {
            writer.Write(budget.Items(lines.Count, 100000));
            foreach (var line in lines)
            {
                writer.Write(budget.Items(line.Atoms.Count, 100000));
                foreach (var atom in line.Atoms)
                {
                    if (!atom.IsOcr) throw new InvalidDataException();
                    Text(atom.Value);
                    writer.Write(atom.Confidence);
                    writer.Write(atom.Corrected);
                    Position(atom.Quad.TopLeft);
                    Position(atom.Quad.TopRight);
                    Position(atom.Quad.BottomLeft);
                    Position(atom.Quad.BottomRight);
                }
            }
        }

        writer.Write(FormatVersion);
        writer.Write(Direction(snapshot.Orientation));
        writer.Write(budget.Items(snapshot.Pages.Count, 10000));
        foreach (var (number, page) in snapshot.Pages)
        {
            writer.Write(number);
            writer.Write(Direction(page.Orientation));
            writer.Write(page.IsWholePage);
            writer.Write(budget.Items(page.CoveredAreas.Count, 10000));
            foreach (var area in page.CoveredAreas)
            {
                Position(area.TopLeft);
                Position(area.BottomRight);
            }
            Lines(page.Lines);
            writer.Write(budget.Items(page.Inserted.Count, 10000));
            foreach (var image in page.Inserted)
            {
                Text(image.Id);
                Lines(image.LocalLines);
            }
        }
    }

    private static OcrCacheSnapshot Decode(BinaryReader reader, PdfEngineDocument document)
    {
        var budget = new Budget();
        string Text()
        {
            var length = budget.Bytes(reader.ReadUInt16());
            var bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();
            return Utf8.GetString(bytes);
        }

        Point Position(Rect limits)
        {
            var point = new Point(reader.ReadDouble(), reader.ReadDouble());
            if (!limits.Contains(point)) throw new InvalidDataException();
            return point;
        }

        TextLine[] Lines(Rect frame, string? id = null)
        {
            var limits = Rect.Inflate(frame, frame.Width * .25, frame.Height * .25);
            var lines = new TextLine[budget.Items(reader.ReadInt32(), 100000)];
            for (var i = 0; i < lines.Length; i++)
            {
                var atoms = new TextAtom[budget.Items(reader.ReadInt32(), 100000)];
                if (atoms.Length == 0) throw new InvalidDataException();
                for (var j = 0; j < atoms.Length; j++)
                {
                    var text = Text();
                    var confidence = reader.ReadDouble();
                    var corrected = reader.ReadBoolean();
                    var quad = new TextQuad(Position(limits), Position(limits), Position(limits), Position(limits));
                    if (confidence is not (>= 0 and <= 1) || quad.Width <= 0 || quad.Height <= 0)
                        throw new InvalidDataException();
                    atoms[j] = new TextAtom(text, quad, id == null ? TextOrigin.Recognized : TextOrigin.InsertedImage,
                        confidence, ObjectId: id) { Corrected = corrected };
                }
                lines[i] = new(atoms);
            }
            return lines;
        }

        if (reader.ReadInt32() != FormatVersion) throw new InvalidDataException();
        var direction = Direction(reader.ReadInt32());
        var count = budget.Items(reader.ReadInt32(), Math.Min(10000, document.PageCount));
        var pages = new Dictionary<int, RecognizedPage>();
        for (var i = 0; i < count; i++)
        {
            var number = reader.ReadInt32();
            if (number < 1 || number > document.PageCount || pages.ContainsKey(number)) throw new InvalidDataException();
            var space = document.PageLayouts[number - 1].Coordinates;
            var orientation = Direction(reader.ReadInt32());
            var whole = reader.ReadBoolean();
            var areas = new Rect[budget.Items(reader.ReadInt32(), 10000)];
            var limits = Rect.Inflate(space.Bounds, .05, .05);
            for (var a = 0; a < areas.Length; a++)
            {
                areas[a] = new Rect(Position(limits), Position(limits));
                if (areas[a].Width <= 0 || areas[a].Height <= 0) throw new InvalidDataException();
            }
            var lines = Lines(space.Bounds);
            var images = new RecognizedImage[budget.Items(reader.ReadInt32(), 10000)];
            for (var j = 0; j < images.Length; j++)
            {
                var id = Text();
                images[j] = new(id, Lines(new Rect(0, 0, 1, 1), id));
            }
            pages.Add(number, new RecognizedPage(space, lines, images, whole, orientation) { CoveredAreas = areas });
        }
        return new(direction, pages);
    }
}
