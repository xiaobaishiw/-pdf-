using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Xobject;

namespace InkboardPdfStudio.Services.Text;

// Resolve one placement of a plain, direct Form XObject. Each placement has
// its own transform, clipping context and text addresses. Never edit the
// shared form stream, its resources or its other uses on this or any page.
internal sealed partial class PdfContentProgram
{
    private sealed record FormText(int Placement, int Local, PdfContentProgram Program, PdfStream Source);
    private readonly Dictionary<int, FormText> _formText = [];
    private readonly Dictionary<string, PdfStream> _forms = new(StringComparer.Ordinal);

    private PdfStream? Form(string name)
    {
        var value = _page.GetResources().GetResourceObject(PdfName.XObject, new PdfName(name));
        if (value is not PdfStream stream || !PdfName.Form.Equals(stream.GetAsName(PdfName.Subtype))) return null;
        if (stream.GetAsNumber(PdfName.FormType)?.IntValue() is { } version && version != 1) return null;
        // Optional content, transparency groups, reference XObjects, structure
        // parents and custom metadata need more than copying drawing operators.
        if (stream.KeySet().Any(key => key.GetValue() is not ("Type" or "Subtype" or "FormType" or "BBox" or "Matrix"
            or "Resources" or "Name" or "Length" or "Filter" or "DecodeParms" or "DL"))) return null;
        static bool Supported(PdfObject filter) => filter is PdfName n &&
            n.GetValue() is "FlateDecode" or "ASCIIHexDecode" or "ASCII85Decode" or "LZWDecode" or "RunLengthDecode";
        if (stream.Get(PdfName.Filter) is { } filters &&
            !(filters is PdfArray list ? list.All(Supported) : Supported(filters))) return null;
        return stream;
    }

    private void HashForms(IncrementalHash hash)
    {
        // The page's Do operator alone is not a fingerprint of its contents.
        // Account for shared streams once per resource, including its bounds.
        foreach (var name in _images.Select(i => i.Name).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            _token.ThrowIfCancellationRequested();
            try
            {
                if (Form(name) is not { } stream) continue;
                var bytes = stream.GetBytes();
                var geometry = Encoding.ASCII.GetBytes($"{stream.GetAsArray(PdfName.BBox)} {stream.GetAsArray(PdfName.Matrix)}");
                hash.AppendData(BitConverter.GetBytes(bytes.Length));
                hash.AppendData(bytes);
                hash.AppendData(geometry);
                _forms.Add(name, stream);
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
            {
                // Only indexed, fingerprinted placements can be changed. A broken
                // external resource must not disable ordinary text on the page.
            }
        }
    }

    private void IndexForm(int placement, IEnumerable<TextRunInfo> runs)
    {
        if (placement < 0 || placement >= _images.Count) return;
        var op = _images[placement];
        if (op.Clip is not { IsEmpty: false } clip || op.Name == null || op.BoxId != null ||
            !_forms.TryGetValue(op.Name, out var source) ||
            source.GetAsArray(PdfName.BBox) is not { } box || box.Size() != 4) return;
        var transform = op.Transform;
        if (source.GetAsArray(PdfName.Matrix) is { } matrix)
        {
            if (matrix.Size() != 6) return;
            double N(int i) => matrix.GetAsNumber(i).DoubleValue();
            transform.Prepend(new Matrix(N(0), N(1), N(2), N(3), N(4), N(5)));
        }
        else if (source.ContainsKey(PdfName.Matrix)) return;
        if (Math.Abs(transform.M12) > 1e-7 || Math.Abs(transform.M21) > 1e-7 ||
            transform.M11 <= 0 || transform.M22 <= 0) return;
        var space = PageCoordinates.FromPage(_page);
        Point Corner(int i)
        {
            var p = transform.Transform(new Point(box.GetAsNumber(i).DoubleValue(), box.GetAsNumber(i + 1).DoubleValue()));
            return space.FromPdf(p.X, p.Y);
        }
        clip.Intersect(new Rect(Corner(0), Corner(2)));
        if (clip.IsEmpty) return;
        var child = ReadScope(_page, _token, null, source, transform, clip);
        var local = runs.ToArray();
        child.IndexRuns(local.Select(run => run with { Operator = run.FormString }));
        if (child._unmapped.Count != 0 || child._runs.Count != child._texts.Count) return;
        foreach (var run in local)
            _formText.Add(run.Operator, new(placement, run.FormString, child, source));
    }

    private (Operation, string) RewriteForm(PdfPage page, IGrouping<int, FormText> group)
    {
        var form = group.First();
        var child = form.Program;
        var selected = group.Select(f => f.Local).ToHashSet();
        if (!child.CanRemove(selected)) throw Unsafe();
        var changes = child.TextEdits(selected).OrderBy(item => item.Item1.Start);
        var replacement = PatchStream(child._streams.Single().Data, changes);
        foreach (var key in new[] { PdfName.Type, PdfName.Subtype, PdfName.FormType, PdfName.BBox, PdfName.Matrix, PdfName.Resources })
            if (form.Source.Get(key) is { } value) replacement.Put(key, value);
        replacement.MakeIndirect(page.GetDocument());
        var resource = page.GetResources().AddForm(new PdfFormXObject(replacement));
        return (_images[form.Placement], $"\n{resource} Do\n");
    }
}
