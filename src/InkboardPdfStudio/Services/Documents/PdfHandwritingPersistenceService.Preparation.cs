using System.IO;
using System.Security.Cryptography;
using InkboardPdfStudio.Editor.Ink;
using InkboardPdfStudio.Infrastructure;
using iText.Kernel.Pdf;

namespace InkboardPdfStudio.Services.Documents;

public sealed partial class PdfHandwritingPersistenceService
{
    // One immutable edited PDF, never a promise that the disk file is unchanged.
    // Save still goes through the same guarded write, flush, reopen and replacement.
    internal sealed class Preparation
    {
        private static int _active;
        private readonly PdfFileRevision.Checkpoint _basis;
        private readonly byte[] _input;
        private readonly Task<Result?> _work;
        private volatile bool _obsolete;
        private readonly LocalVersionStore.IdleCopy? _history;
        internal bool VersionReady => Ready && _history?.Ready == true;
        private sealed record Result(byte[] InputHash, byte[] PayloadHash, PreparedPdfBuffer Pdf);

        private Preparation(HandwritingDocumentState state, PdfFileRevision.Checkpoint basis, byte[] input,
            LocalVersionStore.IdleCopy? history)
        {
            _history = history;
            _basis = basis;
            _input = input;
            _work = Task.Run(() => Compose(state));
        }

        internal static bool SuitableSize(int size) =>
            size is >= 4 * 1024 * 1024 and <= PdfFileRevision.MaxComparisonBytes;

        private static bool CanReuse(HandwritingDocumentState state) =>
            state is { RestoredLayout: null, Images: not { Count: > 0 }, PictureAssets.Count: 0,
                Layers: not { Count: > 0 }, TextStudio.Marks.Count: 0 } &&
            state.Pages.All(InkSnapshotCache.IsCaptured);

        internal static Preparation? Start(HandwritingDocumentState state, int count, LocalVersionStore.IdleCopy? history = null)
        {
            if (state.FileRevision?.Current is not { VerifiedPages: > 0 } file || file.VerifiedPages != count ||
                state.EditedContent is not { IsCompletedSuccessfully: true } ready || !SuitableSize(ready.Result.Length) ||
                !CanReuse(state) || state.Pages.Sum(p => (long)p.Strokes.Count) < 100 ||
                Interlocked.CompareExchange(ref _active, 1, 0) != 0) return null;
            try { return new(state, file, ready.Result, history); }
            catch { Volatile.Write(ref _active, 0); throw; }
        }

        internal void Discard() => _obsolete = true;
        internal void PreferReadback() => _history?.PreferReadback();
        internal Task Completion => _work;
        internal bool Ready => _work.IsCompletedSuccessfully && _work.Result != null && !_obsolete;

        private Result? Compose(HandwritingDocumentState state)
        {
            try
            {
                if (_obsolete) return null;
                var payload = EncodePayload(state);
                if (_obsolete || payload.Length > 8 * 1024 * 1024) return null;
                var original = SHA256.HashData(_input);
                var data = PreparedPdfBuffer.Compose(
                    output => ComposeEdited(output, state, _input, _basis.VerifiedPages, payload), () => _obsolete);
                if (_obsolete) return null;
                var result = new Result(original, SHA256.HashData(payload), data);
                _history?.Start(data, () => _obsolete);
                return _obsolete ? null : result;
            }
            catch (OperationCanceledException) when (_obsolete) { return null; }
            catch (Exception ex)
            {
                DebugLog.Write($"Skipped preparing a PDF save ({ex.GetType().Name}).");
                return null;
            }
            finally { Volatile.Write(ref _active, 0); }
        }

        // Called only on the writer/recovery worker. Re-encode every current stroke,
        // comment, shape and box. Never use just a revision number or a stroke count.
        internal PreparedPdfBuffer? Get(HandwritingDocumentState state, byte[] payload, int pages)
        {
            if (_obsolete || pages != _basis.VerifiedPages ||
                !ReferenceEquals(state.FileRevision?.Current, _basis) ||
                state.EditedContent is not { IsCompletedSuccessfully: true } current ||
                !ReferenceEquals(current.Result, _input) || !CanReuse(state)) return null;
            var result = _work.GetAwaiter().GetResult();
            if (result == null || _obsolete ||
                !SHA256.HashData(payload).AsSpan().SequenceEqual(result.PayloadHash) ||
                !SHA256.HashData(_input).AsSpan().SequenceEqual(result.InputHash)) return null;
            // Only the same verified preparation consumed for this PDF write is eligible.
            // Recovery copies never take an idle version.
            if (_history != null) state.VersionWrite?.Offer(_history);
            return result.Pdf;
        }
    }

    private static void ComposeEdited(Stream output, HandwritingDocumentState state, byte[] input, int pages, byte[] payload)
    {
        using var pdf = new PdfDocument(PdfReaders.Open(input), new PdfWriter(output));
        if (pdf.GetNumberOfPages() != pages || pdf.GetReader().IsEncrypted())
            throw new InvalidDataException("无法确认暂存内容与当前 PDF 一致。");
        ApplyEditableState(pdf, state, searchable: false, payload);
    }
}
