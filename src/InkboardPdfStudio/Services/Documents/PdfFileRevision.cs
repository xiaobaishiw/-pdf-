using System.Security.Cryptography;
using InkboardPdfStudio.Editor.Ink;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>The last version known to this open tab. Separate tabs cannot overwrite each other's changes.</summary>
internal sealed class PdfFileRevision(byte[] original, int verifiedPages = 0)
{
    // Reuse the immutable engine buffer on open. Keep at most one small, verified replacement
    // per tab. Large files only need a digest after the first save.
    internal const int MaxComparisonBytes = 24 * 1024 * 1024;
    internal sealed record SavePoint(byte[] Metadata, HandwritingPageState[]? Ink, bool NoStampsOrMarks)
    {
        internal bool SameAs(SavePoint? other) =>
            other is not null && NoStampsOrMarks == other.NoStampsOrMarks && Metadata.AsSpan().SequenceEqual(other.Metadata) &&
            (Ink is null ? other.Ink is null :
                other.Ink is not null && Ink.AsSpan().SequenceEqual(other.Ink, ReferenceEqualityComparer.Instance));
    }

    // Retain one full PDF, either the opened buffer or the most recent verified rewrite.
    // Every additive save is rebuilt from that same immutable input. Never promote an
    // appended output to a new base, or keep an older base across a full rewrite.
    internal sealed record InkBase(byte[] Bytes, SavePoint Point)
    {
        internal static InkBase? Capture(Checkpoint file) =>
            file.Bytes is { Length: >= 4 * 1024 * 1024 and <= MaxComparisonBytes } bytes &&
            file.Saved is { Ink.Length: > 0, NoStampsOrMarks: true } point ? new(bytes, point) : null;
    }

    internal sealed record Checkpoint(Lazy<byte[]> Digest, byte[]? Bytes, SavePoint? Saved,
        bool Written = false, InkBase? Base = null, int VerifiedPages = 0)
    {
        internal static Checkpoint FromBytes(byte[] bytes, SavePoint? saved) =>
            new(new(() => SHA256.HashData(bytes)), bytes.Length <= MaxComparisonBytes ? bytes : null, saved);

        internal bool Matches(string path) => Bytes is { } bytes
            ? FileContent.Matches(path, bytes)
            : Digest.Value.AsSpan().SequenceEqual(PdfFileTransaction.Hash(path));
    }

    private volatile Checkpoint _current = Checkpoint.FromBytes(original, null) with { VerifiedPages=verifiedPages };
    public byte[] Expected => _current.Digest.Value;
    // Pin the revision for background work before another Save can accept new bytes.
    internal Lazy<byte[]> Snapshot => _current.Digest;
    internal Checkpoint Current => _current;
    internal void Opened(SavePoint point)
    {
        var opened = _current with { Saved = point };
        _current = opened with { Base = InkBase.Capture(opened) };
    }

    internal void Accepted(Checkpoint next) => _current = next with
    {
        Written = true,
        Base = next.Base ?? InkBase.Capture(next)
    };

    // The OCR cache uses a new digest ticket to confirm a successful save. Reuse the
    // already computed value or the verified bytes, without chaining lazy delegates.
    internal void Confirmed(Checkpoint checkpoint, SavePoint? point)
    {
        if (checkpoint.Bytes is { } bytes && !checkpoint.Digest.IsValueCreated)
            _current = Checkpoint.FromBytes(bytes, point) with { Written = checkpoint.Written, Base = checkpoint.Base, VerifiedPages=checkpoint.VerifiedPages };
        else
        {
            var digest = checkpoint.Digest.Value;
            _current = checkpoint with { Digest = new(() => digest), Saved = point };
        }
    }
    internal void Accepted(byte[] hash) => _current = new(new(() => hash), null, null);
}
