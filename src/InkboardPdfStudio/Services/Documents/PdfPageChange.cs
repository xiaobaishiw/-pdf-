using System.IO;
using System.Windows;
using iText.Kernel.Pdf;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Services.Ocr;
using InkboardPdfStudio.Services.Text;

namespace InkboardPdfStudio.Services.Documents;

// The same immutable mapping drives the page tree, the editable attachment,
// OCR and validation. No live editor collection is shifted before commit.
internal sealed class PdfPageChange
{
    private readonly int[] _destinations;
    private readonly Dictionary<string,string> _boxes = [];
    private readonly Dictionary<string,string> _groups = [];
    private readonly Dictionary<string,string> _pictures = [];
    internal int OldCount => _destinations.Length;
    internal int NewCount { get; }
    internal int Inserted { get; }
    internal int? Duplicate { get; }
    internal PdfMargin? Margin { get; }
    internal int Destination(int old) => old >= 1 && old <= OldCount ? _destinations[old - 1] : -1;

    internal PdfPageChange(int pages, int delta, Func<int,int> mapping, int? copy = null, PdfMargin? margin = null)
    {
        NewCount = checked(pages + delta);
        if (pages < 1 || NewCount < 1 || delta is < -1 or > 1) throw Invalid();
        _destinations = Enumerable.Range(1,pages).Select(mapping).ToArray();
        var retained = _destinations.Where(n => n > 0).ToHashSet();
        if (retained.Count != Math.Min(pages,NewCount) || retained.Any(n => n > NewCount) ||
            _destinations.Count(n => n <= 0) != Math.Max(0,-delta)) throw Invalid();
        Inserted = delta == 1 ? Enumerable.Range(1,NewCount).Single(n => !retained.Contains(n)) : 0;
        if (copy != null && (Inserted == 0 || Destination(copy.Value)<1)) throw Invalid();
        Duplicate = copy;
        Margin = margin;
    }

    private static InvalidDataException Invalid() => new("无法确认页面对应关系，已保留原文件。");
    private static string Fresh() => Guid.NewGuid().ToString("N");
    private static string Other(Dictionary<string,string> ids,string key)
    {
        if (!ids.TryGetValue(key,out var value)) ids[key] = value = Fresh();
        return value;
    }

    private T[] Remap<T>(IReadOnlyList<T>? values, Func<T,int> page, Func<T,int,bool,T> move)
    {
        List<T> result = [];
        foreach (var value in values ?? [])
        {
            var from = page(value);
            if (from < 1 || from > OldCount) throw Invalid();
            var to = Destination(from);
            if (to > 0) result.Add(move(value,to,false));
            if (from == Duplicate) result.Add(move(value,Inserted,true));
        }
        return result.OrderBy(page).ToArray();
    }

    internal HandwritingDocumentState MoveAnnotations(HandwritingDocumentState state)
    {
        if (Margin != null)
            return WhiteMarginStateTransformer.Transform(state, Margin.Pages, Margin.Amount, Margin.Direction);
        var assets = state.PictureAssets?.ToDictionary(p => p.Key,p => p.Value);
        var images = Remap(state.Images, p=>p.PageNumber, (image,number,clone)=>
        {
            if (!clone) return image with { PageNumber=number };
            if (assets == null || !assets.TryGetValue(image.ImageId,out var source))
                throw new InvalidDataException("未能完整读取插入的图片，已取消复制。");
            var id = Other(_pictures,image.ImageId);
            assets[id] = source;
            return image with { PageNumber=number, ImageId=id };
        });

        PdfStudioState? studio = null;
        if (state.TextStudio != null)
        {
            var boxes = Remap(state.TextStudio.Boxes, b=>b.PageNumber, (box,number,clone)=>box with
            {
                PageNumber=number,
                Id=clone ? Other(_boxes,box.Id) : box.Id,
                GroupId=clone && box.GroupId != null ? Other(_groups,box.GroupId) : box.GroupId
            });
            var marks = Remap(state.TextStudio.Marks, m=>m.PageNumber, (mark,number,clone)=>mark with
            {
                PageNumber=number, Id=clone ? Fresh() : mark.Id,
                PictureId=clone && mark.PictureId != null ? _pictures[mark.PictureId] : mark.PictureId
            });
            if (boxes.Length != 0 || marks.Length != 0) studio = new(marks,boxes);
        }
        return state with
        {
            FileRevision=null, EditedContent=null,
            Pages=Remap(state.Pages, p=>p.PageNumber, (p,n,_)=>p with
            {
                PageNumber=n,
                Strokes=p.Strokes.Select(s=> s with { PageNumber=n }).ToArray()
            }),
            Comments=Remap(state.Comments, c=>c.PageNumber, (c,n,clone)=>c with { PageNumber=n, Id=clone ? Fresh() : c.Id }),
            Shapes=Remap(state.Shapes, s=>s.PageNumber, (s,n,_)=>s with { PageNumber=n }),
            Images=images,
            PictureAssets=assets,
            TextStudio=studio
        };
    }

    internal OcrCacheSnapshot MoveRecognition(OcrCacheSnapshot original)
    {
        Dictionary<int,RecognizedPage> mapped = [];
        foreach (var (source,recognition) in original.Pages)
        {
            int number = Destination(source);
            if (number < 1) continue;
            var page = recognition;
            if (Margin?.Pages.Contains(source) == true)
            {
                var shift = new Vector(Margin.Direction=="left"?Margin.Amount:0, Margin.Direction=="top"?Margin.Amount:0);
                page = recognition with
                {
                    Space = Margin.Expand(recognition.Space),
                    Lines = recognition.Lines.Select(line => line.Map(p=>p+shift)).ToArray(),
                    CoveredAreas = recognition.CoveredAreas.Select(r => Rect.Offset(r,shift)).ToArray()
                };
            }
            mapped[number] = page;
            if (source == Duplicate)
                mapped[Inserted] = page with
                {
                    Inserted = page.Inserted.Select(p =>
                    {
                        var id = _pictures[p.Id];
                        return new RecognizedImage(id, p.LocalLines.Select(line =>
                            new TextLine(line.Atoms.Select(atom => atom with { ObjectId=id }).ToArray()) { Excluded = line.Excluded }).ToArray());
                    }).ToArray()
                };
        }
        return original with { Pages = mapped };
    }

    // A copied box must own its own stream. A shared indirect stream would
    // make a later edit on the duplicate affect the source too.
    internal void RenameCopy(PdfDocument pdf)
    {
        if (Duplicate == null || _boxes.Count == 0) return;
        var page = pdf.GetPage(Inserted);
        var original = pdf.GetPage(Destination(Duplicate.Value));
        var streams = Enumerable.Range(0,original.GetContentStreamCount())
            .Select(i=>original.GetContentStream(i).GetIndirectReference()?.GetObjNumber()).ToHashSet();
        HashSet<string> seen = [];
        for (var i = 0; i < page.GetContentStreamCount(); i++)
        {
            var stream = page.GetContentStream(i);
            if (stream.GetAsString(PdfContentProgram.BoxKey)?.ToUnicodeString() is not { } id ||
                !_boxes.TryGetValue(id,out var replacement)) continue;
            if (!seen.Add(id) || streams.Contains(stream.GetIndirectReference()?.GetObjNumber())) throw Invalid();
            stream.Put(PdfContentProgram.BoxKey,new PdfString(replacement));
        }
        if (seen.Count != _boxes.Count) throw Invalid();
    }
}
