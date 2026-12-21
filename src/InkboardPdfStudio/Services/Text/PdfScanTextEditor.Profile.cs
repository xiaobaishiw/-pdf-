using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using iText.Kernel.Pdf;
using SkiaSharp;

namespace InkboardPdfStudio.Services.Text;

internal static partial class PdfScanTextEditor
{
    // Some producers attach an actual sRGB profile even to ordinary scans.
    // N=3, a profile description or an RGB fallback alone says nothing about
    // its primaries or transfer curve. Only reuse the RGB pixel path when all
    // are verified. Rebuild keeps the exact original colour space reference.
    private static bool HasStandardRgbProfile(PdfArray? space)
    {
        const int limit = 256 * 1024;
        if (space?.Size() != 2 || space.GetAsStream(1) is not { } profile ||
            profile.GetAsNumber(PdfName.N)?.DoubleValue() != 3 ||
            profile.ContainsKey(PdfName.Alternate) && !PdfName.DeviceRGB.Equals(profile.GetAsName(PdfName.Alternate)) ||
            profile.ContainsKey(PdfName.F) || profile.ContainsKey(PdfName.DecodeParms) ||
            profile.GetLength() is < 1 or > limit) return false;
        if (profile.ContainsKey(PdfName.Range))
        {
            if (profile.GetAsArray(PdfName.Range) is not { } range || range.Size() != 6) return false;
            for (int i = 0; i < 6; i++)
                if (range.GetAsNumber(i)?.DoubleValue() != i % 2) return false;
        }
        bool compressed = profile.ContainsKey(PdfName.Filter);
        if (compressed && !PdfName.FlateDecode.Equals(profile.GetAsName(PdfName.Filter))) return false;
        try
        {
            var data = profile.GetBytes(false);
            if (data is not { Length: > 0 and <= limit }) return false;
            if (compressed)
            {
                // The first four uncompressed bytes give the declared profile
                // size. Never inflate an arbitrary stream into a growing buffer.
                using var zlib = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
                Span<byte> header = stackalloc byte[4];
                zlib.ReadExactly(header);
                int length = BinaryPrimitives.ReadInt32BigEndian(header);
                if (length is < 132 or > limit) return false;
                data = new byte[length];
                header.CopyTo(data);
                zlib.ReadExactly(data.AsSpan(4));
                if (zlib.ReadByte() >= 0) return false;
            }
            if (!IsRgbMatrix(data)) return false;
            using var colour = SKColorSpace.CreateIcc(data);
            return colour?.IsSrgb == true;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or ArgumentException)
        {
            return false;
        }
    }

    private static bool IsRgbMatrix(ReadOnlySpan<byte> data)
    {
        if (data.Length < 132 || BinaryPrimitives.ReadInt32BigEndian(data) != data.Length ||
            data[8] is not (2 or 4) || !data[16..24].SequenceEqual("RGB XYZ "u8) ||
            !data[36..40].SequenceEqual("acsp"u8)) return false;
        var kind = data[12..16];
        if (!kind.SequenceEqual("mntr"u8) && !kind.SequenceEqual("scnr"u8) && !kind.SequenceEqual("spac"u8)) return false;
        int count = BinaryPrimitives.ReadInt32BigEndian(data[128..]);
        if (count is < 6 or > 128 || 132 + count * 12 > data.Length) return false;
        int required = 0;
        for (int i = 0; i < count; i++)
        {
            var record = data.Slice(132+i*12,12);
            int offset = BinaryPrimitives.ReadInt32BigEndian(record[4..]);
            int length = BinaryPrimitives.ReadInt32BigEndian(record[8..]);
            if (offset < 132 + count*12 || length < 8 || offset > data.Length-length) return false;
            // Do not let a lookup table override a plausible fallback matrix.
            var prefix = record[..3];
            if (prefix.SequenceEqual("A2B"u8) || prefix.SequenceEqual("B2A"u8) ||
                prefix.SequenceEqual("D2B"u8) || prefix.SequenceEqual("B2D"u8)) return false;
            int bit = System.Text.Encoding.ASCII.GetString(record[..4]) switch
            {
                "rXYZ" => 1, "gXYZ" => 2, "bXYZ" => 4,
                "rTRC" => 8, "gTRC" => 16, "bTRC" => 32,
                _ => 0
            };
            if ((required & bit) != 0) return false;
            required |= bit;
        }
        return required == 63;
    }
}
