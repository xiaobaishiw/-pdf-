using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Matrix = System.Windows.Media.Matrix;
using iText.IO.Source;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser.Util;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Text;

/// <summary>
/// Decode and index real PDF operators. Offsets are always local to the immutable open snapshot.
/// Track individual string operands and retain the advance of every removed glyph.
/// </summary>
internal sealed partial class PdfContentProgram
{
    internal static readonly PdfName BoxKey = new("InkboardStudioText");
    private sealed record Operation(int Stream, int Start, int End, bool Safe, string? BoxId,
        string? Name = null, Rect? Clip = null, Matrix Transform = default);
    private sealed record Show(Operation Op, int First, PdfObject[] Parts, string Prefix);
    private readonly List<Show> _texts = [];
    private readonly List<PdfString> _encoded = [];
    private readonly HashSet<int> _needsAdvance = [];
    private readonly Dictionary<int, TextRunInfo> _runs = [];
    private readonly HashSet<int> _unmapped = [];
    private PdfPage _page = null!;
    private CancellationToken _token;
    private bool _indexed;
    private readonly List<Operation> _images = [];
    private readonly List<(byte[] Data, string? Id)> _streams = [];
    public string Fingerprint { get; private set; } = "";
    public int ShowCount => _texts.Count;
    public string? Owner(int ordinal) => ordinal >= 0 && ordinal < _texts.Count ? _texts[ordinal].Op.BoxId : null;
    internal Rect? TextClip(int ordinal) => _formText.TryGetValue(ordinal, out var form)
        ? form.Program.TextClip(form.Local) : ordinal >= 0 && ordinal < _texts.Count ? _texts[ordinal].Op.Clip : null;
    public bool CanMove(int index, string name) => index >= 0 && index < _images.Count && _images[index].Safe &&
        _images[index].Name == name && !string.IsNullOrEmpty(name);

    // Clipped image tiles can be repaired inside their visible part, but must not
    // be moved independently. Recheck the location when writing the new resource.
    public bool CanPatch(int index, string name, Rect visible)
    {
        if (index < 0 || index >= _images.Count || string.IsNullOrEmpty(name)) return false;
        var image = _images[index];
        if (image.Name != name) return false;
        if (image.Safe) return true;
        if (image.Clip is not { IsEmpty: false } clip) return false;
        clip.Inflate(.05, .05);
        return clip.Contains(visible);
    }

    private void Index(PdfPageAnalysis analysis)
    {
        IndexRuns(analysis.Runs.Where(r => r.FormPlacement < 0));
        foreach (var group in analysis.Runs.Where(r => r.FormPlacement >= 0).GroupBy(r => r.FormPlacement))
        {
            _token.ThrowIfCancellationRequested();
            try { IndexForm(group.Key, group); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // An unusable form cannot invalidate unrelated page text.
                foreach (var r in group) _formText.Remove(r.Operator);
            }
        }
    }

    private void IndexRuns(IEnumerable<TextRunInfo> runs)
    {
        foreach (var run in runs)
        {
            var id = run.Operator;
            if (id < 0) continue;
            if (id >= _encoded.Count || !_runs.TryAdd(id, run) ||
                !run.Encoded.AsSpan().SequenceEqual(_encoded[id].GetValueBytes()))
                _unmapped.Add(id);
        }
        _indexed = true;
    }

    internal string? CheckRemoval(IReadOnlySet<int> targets)
    {
        if (targets.Count == 0) return null;
        if (!_indexed) Index(PdfPageAnalysis.Read(_page, _token));
        foreach (var i in targets)
        {
            if (_formText.TryGetValue(i, out var form))
            {
                if (form.Program.CheckRemoval(new HashSet<int> { form.Local }) is { } reason) return reason;
                continue;
            }
            if (i >= _texts.Count) return "共享对象使用了复杂裁剪、透明组或条件图层";
            if (i < 0 || _unmapped.Contains(i) || !_runs.TryGetValue(i, out var run))
                return "无法核对原来的文字指令";
            var show = _texts[i];
            if (show.Op.BoxId != null) return "所选文字与其他文本框相连";
            if (!show.Op.Safe || show.Op.Clip is not { IsEmpty: false } clip)
                return "文字使用复杂裁剪、透明蒙版或条件图层";
            if (!run.IsSimple && !run.CanReplaceHidden) return run.Restriction ?? "文字无法独立分离";
            if (clip != _bounds && !run.Ink.IsEmpty)
            {
                // Some writers round the table and the glyph origins separately.
                clip.Inflate(.08, .08);
                if (!clip.Contains(run.Ink)) return "字形被裁剪边界截断";
            }
            if (_needsAdvance.Contains(i) && (!double.IsFinite(run.Advance) || Math.Abs(run.Advance) > 1e9))
                return "无法保留相邻文字的位置";
        }
        return null;
    }
    public bool CanRemove(IReadOnlySet<int> targets) => CheckRemoval(targets) == null;
    private Rect _bounds;

    internal static PdfContentProgram Read(PdfPage page, CancellationToken token = default, PdfPageAnalysis? analysis = null)
        => ReadScope(page, token, analysis, null, Matrix.Identity, PageCoordinates.FromPage(page).Bounds);

    private static PdfContentProgram ReadScope(PdfPage page, CancellationToken token, PdfPageAnalysis? analysis,
        PdfStream? form, Matrix transform, Rect clip)
    {
        var result = new PdfContentProgram { _page = page, _token = token };
        var space = PageCoordinates.FromPage(page);
        var resources = form?.GetAsDictionary(PdfName.Resources) is { } local
            ? new PdfResources(local) : page.GetResources();
        var graphics = new Stack<(bool Restricted, Matrix Transform, Rect Clip)>();
        result._bounds = space.Bounds;
        var path = new PdfClipPath();
        var restricted = false;
        var marked = new Stack<bool>();
        var protectedTag = false;
        var inText = false;
        var advances = new List<int>();
        void Boundary()
        {
            for (var j = 0; j + 1 < advances.Count; j++) result._needsAdvance.Add(advances[j]);
            advances.Clear();
        }
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var count = form == null ? page.GetContentStreamCount() : 1;
        for (var streamIndex = 0; streamIndex < count; streamIndex++)
        {
            var stream = form ?? page.GetContentStream(streamIndex);
            var bytes = stream.GetBytes();
            var id = stream.GetAsString(BoxKey)?.ToUnicodeString();
            result._streams.Add((bytes, id));
            hash.AppendData(BitConverter.GetBytes(bytes.Length));
            hash.AppendData(bytes);
            if (bytes.Length == 0) continue;
            var raw = new RandomAccessFileOrArray(new RandomAccessSourceFactory().CreateSource(bytes));
            var tokenizer = new PdfTokenizer(raw);
            var parser = new PdfCanvasParser(tokenizer, resources);
            var items = new List<PdfObject>();
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var start = checked((int)raw.GetPosition());
                var operands = parser.Parse(items);
                if (operands.Count == 0) break;
                if (operands[^1] is not PdfLiteral literal) throw Unsafe();
                var end = checked((int)raw.GetPosition());
                var op = literal.ToString();
                if (end <= start || end > bytes.Length + 1) throw Unsafe();
                var safe = !restricted && !protectedTag && clip == space.Bounds;
                double Value(int i) => operands[i] is PdfNumber n ? n.DoubleValue() : throw Unsafe();
                switch (op)
                {
                    case "q": graphics.Push((restricted, transform, clip)); break;
                    case "Q":
                        if (!graphics.TryPop(out var saved)) throw Unsafe();
                        (restricted, transform, clip) = saved;
                        break;
                    case "cm":
                        if (operands.Count != 7) throw Unsafe();
                        transform.Prepend(new Matrix(Value(0), Value(1), Value(2), Value(3), Value(4), Value(5)));
                        break;
                    case "re":
                    case "m":
                    case "l":
                    case "c":
                    case "v":
                    case "y":
                    case "h":
                        path.Add(op, transform, space, Value);
                        break;
                    case "W":
                    case "W*":
                        var rectangle = path.Bounds();
                        if (rectangle.IsEmpty) restricted = true;
                        else
                        {
                            var expanded = rectangle;
                            expanded.Inflate(.01, .01);
                            if (!expanded.Contains(space.Bounds)) clip.Intersect(rectangle);
                        }
                        break;
                    case "n":
                    case "S":
                    case "s":
                    case "f":
                    case "f*":
                    case "F":
                    case "B":
                    case "B*":
                    case "b":
                    case "b*":
                        path.Clear(); break;
                    case "Tr":
                        // Text can itself become a clip for subsequent objects.
                        if (Value(0) >= 4) restricted = true;
                        break;
                    case "gs":
                        restricted |= operands[0] is not PdfName key ||
                            !SimpleGraphicsState(resources.GetResourceObject(PdfName.ExtGState, key) as PdfDictionary);
                        break;
                    case "BMC":
                    case "BDC":
                        marked.Push(protectedTag);
                        protectedTag |= operands[0] is not PdfName tag || tag.GetValue() == "OC" ||
                            op == "BDC" && (operands[1] is not PdfDictionary metadata ||
                                metadata.KeySet().Any(k => k.GetValue() is not ("MCID" or "Lang") &&
                                    !(tag.GetValue() == "Artifact" && k.GetValue() is "Type" or "Subtype" or "Attached" or "BBox")));
                        break;
                    case "EMC": if (!marked.TryPop(out protectedTag)) throw Unsafe(); break;
                    case "BT": Boundary(); if (inText) throw Unsafe(); inText = true; break;
                    case "ET": Boundary(); if (!inText) throw Unsafe(); inText = false; break;
                    case "Tm": case "Td": case "TD": case "T*": Boundary(); break;
                    case "'":
                    case "\"":
                    case "Tj":
                    case "TJ":
                        if (op is "'" or "\"") Boundary();
                        var parts = op == "TJ" && operands[0] is PdfArray array ? array.ToArray() :
                            new[] { operands[^2] };
                        var prefix = op == "'" ? "T* " : op == "\"" ?
                            $"{Number(Value(0))} Tw {Number(Value(1))} Tc T* " : "";
                        var opInfo = new Operation(streamIndex, start, Math.Min(bytes.Length, end),
                            !restricted && !protectedTag && inText && operands.Count == (op == "\"" ? 4 : 2) &&
                            parts.All(o => o is PdfString or PdfNumber), id, Clip: clip);
                        var show = new Show(opInfo, result._texts.Count, parts, prefix);
                        foreach (var part in parts.OfType<PdfString>())
                        {
                            advances.Add(result._texts.Count);
                            result._encoded.Add(part);
                            result._texts.Add(show);
                        }
                        break;
                    case "Do":
                        result._images.Add(new(streamIndex, start, Math.Min(bytes.Length, end),
                            safe && !inText && operands.Count == 2, id, (operands[0] as PdfName)?.GetValue(),
                            !restricted && !protectedTag && !inText && operands.Count == 2 ? clip : null, transform));
                        break;
                }
            }
            raw.Close();
        }
        Boundary();
        if (inText || graphics.Count > 0 || marked.Count != 0) throw Unsafe();
        if (form == null) result.HashForms(hash);
        if (analysis != null) result.Index(analysis);
        result.Fingerprint = Convert.ToHexString(hash.GetHashAndReset());
        return result;
    }

    private static string Number(double n) => n.ToString("0.########", CultureInfo.InvariantCulture);

    private string Omit(Show show, HashSet<int> selected)
    {
        // A numeric TJ item applies a displacement without emitting a glyph.
        // Copy unselected strings byte-for-byte (also for subset CID fonts)
        // and retain explicit kerning numbers, word and line spacing.
        var output = new StringBuilder("\n").Append(show.Prefix).Append('[');
        int index = show.First;
        foreach (var item in show.Parts)
        {
            if (item is PdfString str)
            {
                if (!selected.Contains(index))
                    output.Append('<').Append(Convert.ToHexString(str.GetValueBytes())).Append('>');
                else if (_needsAdvance.Contains(index))
                    output.Append(Number(-_runs[index].Advance));
                index++;
            }
            else if (item is PdfNumber n) output.Append(Number(n.DoubleValue()));
            else throw Unsafe();
            output.Append(' ');
        }
        return output.Append("] TJ\n").ToString();
    }

    private static bool SimpleGraphicsState(PdfDictionary? state) => state != null && state.KeySet().All(key =>
        key.GetValue() switch
        {
            "Type" or "LW" or "LC" or "LJ" or "ML" or "D" or "SA" or "FL" => true,
            "ca" or "CA" => state.GetAsNumber(key)?.DoubleValue() == 1,
            "BM" => state.GetAsName(key)?.GetValue() == "Normal",
            "SMask" => state.GetAsName(key)?.GetValue() == "None",
            "OP" or "op" => state.GetAsBoolean(key)?.GetValue() == false,
            "OPM" => state.GetAsNumber(key)?.IntValue() == 0,
            _ => false
        });

    internal void Rewrite(PdfPage page, HashSet<int> shows, IReadOnlyList<NativeImagePlacement> images,
        ISet<string> removeOwned, IReadOnlyList<ScanLineChange> patches, CancellationToken token, int? previewOmission = null)
    {
        if (!CanRemove(shows)) throw Unsafe();
        var edits = TextEdits(shows);
        foreach (var form in shows.Where(_formText.ContainsKey).Select(i => _formText[i]).GroupBy(f => f.Placement))
            edits.Add(RewriteForm(page, form));
        foreach (var group in patches.GroupBy(p => p.Operator))
        {
            if (group.Any(p => !CanPatch(p.Operator, p.Name, p.Visible) || p.Fingerprint != Fingerprint)) throw Unsafe();
            var resource = PdfScanTextEditor.Rebuild(page, group.ToArray(), token);
            edits.Add((_images[group.Key], $"\n{resource} Do\n"));
        }
        if (previewOmission is { } skip)
        {
            if (skip < 0 || skip >= _images.Count || !_images[skip].Safe) throw Unsafe();
            edits.Add((_images[skip], "\n"));
        }
        foreach (var image in images)
        {
            if (image.Operator == previewOmission) continue;
            if(image.Operator<0 || image.Operator>=_images.Count || patches.Any(p=>p.Operator==image.Operator))throw Unsafe();
            var op = _images[image.Operator];
            var a = image.Original;
            var b = image.Destination;
            if (!op.Safe || op.Name is null || a.Width <= 0 || a.Height <= 0 || b.Width <= 0 || b.Height <= 0 ||
                !PageCoordinates.FromPage(page).Bounds.Contains(b)) throw Unsafe();
            var local = $"{Number(b.Width / a.Width)} 0 0 {Number(b.Height / a.Height)} {Number((b.X - a.X) / a.Width)} {Number((a.Bottom - b.Bottom) / a.Height)}";
            // Keep the source name and its original escaping, even for non-ASCII resource names.
            var doBytes = _streams[op.Stream].Data.AsSpan(op.Start, op.End - op.Start);
            var instruction=Encoding.Latin1.GetString(doBytes);
            if(image.Replacement is { } pixels)
            {
                var resource = PdfScanTextEditor.BuildPicture(page,op.Name,pixels);
                instruction=$"{page.GetResources().AddImage(resource)} Do";
            }
            edits.Add((op, $"\nq {local} cm\n{instruction}\nQ\n"));
        }
        var contents = new PdfArray();
        for (var i = 0; i < _streams.Count; i++)
        {
            var (bytes, owner) = _streams[i];
            if (owner is not null && removeOwned.Contains(owner)) continue;
            var changes = edits.Where(e => e.Item1.Stream == i).OrderBy(e => e.Item1.Start).ToArray();
            if (changes.Length == 0)
            {
                contents.Add(page.GetContentStream(i));
                continue;
            }
            // Never mutate a shared stream in place.
            contents.Add(PatchStream(bytes, changes).MakeIndirect(page.GetDocument()));
        }
        page.GetPdfObject().Put(PdfName.Contents, contents);
    }

    private List<(Operation, string)> TextEdits(HashSet<int> selected) =>
        selected.Where(n => !_formText.ContainsKey(n)).Select(n => _texts[n]).DistinctBy(s => s.First)
            .Select(s => (s.Op, Omit(s, selected))).ToList();

    private static PdfStream PatchStream(byte[] bytes, IEnumerable<(Operation, string)> changes)
    {
        using var output = new MemoryStream();
        var cursor = 0;
        foreach (var (op, replacement) in changes)
        {
            if (op.Start < cursor || op.End > bytes.Length) throw Unsafe();
            output.Write(bytes, cursor, op.Start - cursor);
            output.Write(Encoding.Latin1.GetBytes(replacement));
            cursor = op.End;
        }
        output.Write(bytes, cursor, bytes.Length - cursor);
        return new PdfStream(output.ToArray());
    }

    internal static InvalidDataException Unsafe() => new("该页面的文字定位或图层相互依赖，已保留原版。可在空白处添加文本框。");
}
