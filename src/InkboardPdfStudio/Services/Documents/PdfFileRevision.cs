using System.Security.Cryptography;

namespace InkboardPdfStudio.Services.Documents;

/// <summary>The last version known to this open tab. Separate tabs cannot overwrite each other's changes.</summary>
internal sealed class PdfFileRevision(byte[] original)
{
    private volatile Lazy<byte[]> _digest = new(() => SHA256.HashData(original));
    public byte[] Expected => _digest.Value;
    // Pin the revision for background work before another Save can accept new bytes.
    internal Lazy<byte[]> Snapshot => _digest;
    internal void Accepted(byte[] hash) => _digest = new(() => hash);
}
