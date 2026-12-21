using System.Buffers;
using System.IO;

namespace InkboardPdfStudio.Services.Documents;

internal static class FileContent
{
    // Comparing the actual bytes detects an external edit even with identical length and timestamp.
    internal static bool Matches(string path, ReadOnlySpan<byte> expected)
    {
        using var file = File.OpenRead(path);
        if (file.Length != expected.Length) return false;
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            while (!expected.IsEmpty)
            {
                var part = buffer.AsSpan(0, Math.Min(buffer.Length, expected.Length));
                file.ReadExactly(part);
                if (!expected.StartsWith(part)) return false;
                expected = expected[part.Length..];
            }
            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }
}
