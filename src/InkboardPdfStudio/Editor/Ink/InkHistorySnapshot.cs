using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;

namespace InkboardPdfStudio.Editor.Ink;

/// <summary>
/// Immutable, UI-thread undo data. Reuse only unchanged, ordered runs of strokes.
/// Never keep a live Stroke, its collection, or an editor in an undo entry.
/// The document codec and clipboard still use ordinary, single-stream ISF.
/// </summary>
internal sealed class InkHistorySnapshot
{
    private const int BlockSize = 32;
    private static readonly ConditionalWeakTable<Stroke, Revision> Revisions = new();

    // Tokens rather than hash codes avoid collisions. A mutation invalidates the
    // token before the next capture, even when the collection itself did not change.
    // ISF is valuable for the pen description, custom properties and tilt,
    // but rounds positions to hundredths of a millimetre and normalizes
    // pressure. Share exact samples by stroke revision across undo entries.
    // A stamp has no reference to a live WPF stroke or input device.
    private sealed class Stamp
    {
        private readonly double[] _xy;
        private readonly float[] _pressure;
        private readonly double _width, _height;
        private readonly Color _color;
        private readonly StylusTip _tip;
        private readonly Matrix _transform;
        private readonly bool _marker, _curve, _ignorePressure;

        internal Stamp(Stroke stroke)
        {
            var points = stroke.StylusPoints;
            _xy = new double[points.Count * 2];
            _pressure = new float[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                var point = points[i];
                _xy[2 * i] = point.X;
                _xy[2 * i + 1] = point.Y;
                _pressure[i] = point.PressureFactor;
            }
            var a = stroke.DrawingAttributes;
            _width = a.Width;
            _height = a.Height;
            _color = a.Color;
            _tip = a.StylusTip;
            _transform = a.StylusTipTransform;
            _marker = a.IsHighlighter;
            _curve = a.FitToCurve;
            _ignorePressure = a.IgnorePressure;
        }

        internal void Restore(Stroke stroke)
        {
            var points = stroke.StylusPoints;
            if (points.Count != _pressure.Length) throw new InvalidDataException("Invalid ink history sample count.");
            var copy = new StylusPointCollection(points.Description, points.Count);
            for (int i = 0; i < points.Count; i++)
            {
                var point = points[i];
                point.X = _xy[2 * i];
                point.Y = _xy[2 * i + 1];
                point.PressureFactor = _pressure[i];
                copy.Add(point);
            }
            stroke.StylusPoints = copy;
            // Several strokes in one ISF block can share an attributes record.
            var a = stroke.DrawingAttributes.Clone();
            a.Width = _width;
            a.Height = _height;
            a.Color = _color;
            a.StylusTip = _tip;
            a.StylusTipTransform = _transform;
            a.IsHighlighter = _marker;
            a.FitToCurve = _curve;
            a.IgnorePressure = _ignorePressure;
            stroke.DrawingAttributes = a;
        }
    }

    private sealed class Revision
    {
        internal Stamp? Token;

        internal Revision(Stroke stroke)
        {
            stroke.Invalidated += Invalidate;
            stroke.PropertyDataChanged += Invalidate;
            stroke.DrawingAttributesChanged += Invalidate;
        }

        private void Invalidate(object? sender, EventArgs args) => Token = null;
    }

    private static Revision GetRevision(Stroke stroke) =>
        Revisions.GetValue(stroke, static s => new Revision(s));

    private sealed record Block(byte[] Isf, Stamp[] Tokens)
    {
        internal bool Matches(StrokeCollection page, int start)
        {
            if (start + Tokens.Length > page.Count) return false;
            for (int i = 0; i < Tokens.Length; i++)
            {
                if (!Revisions.TryGetValue(page[start + i], out var revision) ||
                    !ReferenceEquals(revision.Token, Tokens[i])) return false;
            }
            return true;
        }

        internal static Block Encode(StrokeCollection page, int start, int count)
        {
            var tokens = new Stamp[count];
            var batch = new StrokeCollection();
            for (int i = 0; i < count; i++)
            {
                var stroke = page[start + i];
                batch.Add(stroke);
                tokens[i] = GetRevision(stroke).Token ??= new Stamp(stroke);
            }
            using var stream = new MemoryStream();
            batch.Save(stream, compress: true);
            return new Block(stream.ToArray(), tokens);
        }
    }

    private readonly Block[] _blocks;
    private InkHistorySnapshot(Block[] blocks) => _blocks = blocks;

    // Identity and revision are sufficient to prove equality without expanding ISF.
    internal bool Matches(StrokeCollection page)
    {
        int start = 0;
        foreach (var block in _blocks)
        {
            if (!block.Matches(page, start)) return false;
            start += block.Tokens.Length;
        }
        return start == page.Count;
    }

    internal static InkHistorySnapshot Capture(StrokeCollection page, InkHistorySnapshot? previous = null)
    {
        var prior = previous?._blocks ?? [];
        var blocks = new List<Block>((page.Count + BlockSize - 1) / BlockSize);
        int cursor = 0;
        // Usual case: append to a page. Re-encode only the last partial block.
        foreach (var block in prior)
        {
            int size = block.Tokens.Length;
            if (blocks.Count == prior.Length - 1 && size < BlockSize && cursor + size < page.Count) break;
            if (!block.Matches(page, cursor)) break;
            blocks.Add(block);
            cursor += size;
        }
        if (cursor == page.Count && blocks.Count == prior.Length && previous is not null) return previous;

        // A deletion or insertion shifts all later indices. Find intact suffixes
        // by their first revision, then check *every* token before reusing a block.
        Dictionary<Stamp, Block>? suffix = null;
        if (blocks.Count + 1 < prior.Length)
        {
            suffix = new();
            for (int i = blocks.Count; i < prior.Length; i++)
                suffix.TryAdd(prior[i].Tokens[0], prior[i]);
        }
        int pending = cursor;
        while (cursor < page.Count)
        {
            if (suffix is not null && Revisions.TryGetValue(page[cursor], out var stamp) &&
                stamp.Token is { } key && suffix.TryGetValue(key, out var candidate) &&
                (candidate.Tokens.Length >= BlockSize / 2 || cursor + candidate.Tokens.Length == page.Count) &&
                candidate.Matches(page, cursor))
            {
                if (cursor > pending) blocks.Add(Block.Encode(page, pending, cursor - pending));
                blocks.Add(candidate);
                cursor += candidate.Tokens.Length;
                pending = cursor;
            }
            else if (++cursor - pending == BlockSize)
            {
                blocks.Add(Block.Encode(page, pending, BlockSize));
                pending = cursor;
            }
        }
        if (pending < cursor) blocks.Add(Block.Encode(page, pending, cursor - pending));
        return new(blocks.ToArray());
    }

    internal StrokeCollection Decode()
    {
        var page = new StrokeCollection();
        foreach (var block in _blocks)
        {
            using var stream = new MemoryStream(block.Isf, writable: false);
            var batch = new StrokeCollection(stream);
            if (batch.Count != block.Tokens.Length) throw new InvalidDataException("Invalid ink history block.");
            for (int i = 0; i < batch.Count; i++)
            {
                block.Tokens[i].Restore(batch[i]);
                GetRevision(batch[i]).Token = block.Tokens[i];
            }
            page.Add(batch);
        }
        return page;
    }
}
