using System.IO;

namespace InkboardPdfStudio.Services.Text;

/// <summary>
/// For baseline JPEGs, reconstruct only the samples matching the ink mask.
/// Keep every other block’s dequantized coefficients
/// unchanged. Decoding the entire image to RGB would change how other viewers
/// upsample chroma even a long way away from the edit.
/// </summary>
internal static partial class JpegPaperRepair
{
    // A deliberately small subset. Progressive scans, restart intervals,
    // unusual sampling and any ambiguous boundary use the pixel path.
    internal static byte[]? TryClean(byte[] source, byte[] pixels, byte[] selected,
        int width, int height, int channels, CancellationToken token, bool blendEdges = false, bool protectPrint = false)
    {
        if (width < 1 || height < 1 || (long)width * height != selected.Length ||
            channels is not (1 or 3) || (long)selected.Length * channels != pixels.Length ||
            source.Length is < 16 or > 64000000) return null;
        try
        {
            return Clean(source, pixels, selected, width, height, channels, token, blendEdges, protectPrint);
        }
        catch (InvalidDataException) { return null; }
    }

    private static void Require(bool valid)
    {
        if (!valid) throw new InvalidDataException("Unsupported JPEG layout");
    }

    private sealed class Component(int id, int blocks, int quantizer)
    {
        internal readonly int Id = id, Blocks = blocks, Quantizer = quantizer;
        internal Table Dc = null!, Ac = null!;
        internal int InputDc, OutputDc;
    }

    private static byte[] Clean(byte[] source, byte[] pixels, byte[] selected,
        int width, int height, int channels, CancellationToken token, bool blendEdges, bool protectPrint)
    {
        int pos = 0, end = source.Length;
        int Next()
        {
            Require(pos < end);
            return source[pos++];
        }
        int Word() => (Next() << 8) | Next();
        Require(Word() == 0xffd8);
        int stepX = 8, stepY = 8;
        var components = new List<Component>();
        var quant = new int[4][];
        var positions = new List<int>();
        var tables = new Table?[8];
        for (int marker = 0; marker != 0xda;)
        {
            token.ThrowIfCancellationRequested();
            Require(Next() == 255);
            marker = Next();
            int length = Word();
            Require(length >= 2 && length - 2 <= source.Length - pos);
            end = pos + length - 2;
            switch (marker)
            {
                case 0xe0 when length >= 7:
                    Require(Next() == 'J' && Next() == 'F' && Next() == 'I' && Next() == 'F' && Next() == 0);
                    pos = end;
                    break;
                case 0xfe:
                    pos = end;
                    break;
                case 0xdb:
                    while (pos < end)
                    {
                        int id = Next();
                        Require(id < 4 && end - pos >= 64);
                        Require(positions.Count < 4 && quant[id] == null);
                        positions.Add(pos);
                        quant[id] = new int[64];
                        for (int k = 0; k < 64; k++)
                        {
                            quant[id][k] = Next();
                            Require(quant[id][k] != 0);
                        }
                    }
                    break;
                case 0xc0:
                    Require(components.Count == 0 && Next() == 8 && Word() == height && Word() == width && Next() == channels);
                    for (int j = 0; j < channels; j++)
                    {
                        int id = Next(), sampling = Next(), q = Next();
                        Require(q < 4 && (id == j + 1 || channels == 1));
                        if (j == 0 && channels == 3)
                        {
                            Require(sampling is 0x11 or 0x21 or 0x22 or 0x12);
                            stepX = 8 * (sampling >> 4);
                            stepY = 8 * (sampling & 15);
                        }
                        else Require(sampling == 0x11);
                        components.Add(new(id, (sampling >> 4) * (sampling & 15), q));
                    }
                    break;
                case 0xc4:
                    while (pos < end)
                    {
                        int id = Next();
                        Require((id & ~0x13) == 0 && tables[(id >> 4) * 4 + (id & 3)] == null);
                        tables[(id >> 4) * 4 + (id & 3)] = new Table(Next);
                    }
                    break;
                case 0xda:
                    Require(components.Count == channels && Next() == channels);
                    foreach (var c in components)
                    {
                        Require(Next() == c.Id && quant[c.Quantizer] != null);
                        int id = Next();
                        Require((id & ~0x33) == 0);
                        c.Dc = tables[id >> 4] ?? throw new InvalidDataException();
                        c.Ac = tables[4 + (id & 3)] ?? throw new InvalidDataException();
                    }
                    Require(Next() == 0 && Next() == 63 && Next() == 0);
                    break;
                default: throw new InvalidDataException();
            }
            Require(pos == end);
            end = source.Length;
        }

        var input = new EntropyReader(source, pos);
        using var output = new MemoryStream();
        var header = source.AsSpan(0, pos).ToArray();
        foreach (int offset in positions) header.AsSpan(offset, 64).Fill(1);
        output.Write(header);
        var writer = new EntropyWriter(output);
        Span<int> coefficients = stackalloc int[64];
        for (int y = 0; y < height; y += stepY)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x += stepX)
            {
                for (int plane = 0; plane < channels; plane++)
                {
                    var c = components[plane];
                    for (int n = 0; n < c.Blocks; n++)
                    {
                        int bx = x + (n % (stepX / 8)) * 8, by = y + (n / (stepX / 8)) * 8;
                        ReadBlock(c, input, quant[c.Quantizer], coefficients);
                        if (bx < width && by < height)
                            RepairBlock(selected, pixels, width, height, channels, bx, by,
                                plane == 0 ? 1 : stepX / 8, plane == 0 ? 1 : stepY / 8, plane, coefficients, blendEdges, protectPrint);
                        WriteBlock(c, writer, coefficients);
                    }
                }
            }
        }
        Require(input.AtEnd);
        writer.Complete();
        return output.ToArray();
    }

    private static readonly int[] Order =
    [
         0, 1, 8,16, 9, 2, 3,10,17,24,32,25,18,11, 4, 5,
        12,19,26,33,40,48,41,34,27,20,13, 6, 7,14,21,28,
        35,42,49,56,57,50,43,36,29,22,15,23,30,37,44,51,
        58,59,52,45,38,31,39,46,53,60,61,54,47,55,62,63
    ];

    private static void ReadBlock(Component c, EntropyReader input, int[] quant, Span<int> coefficients)
    {
        coefficients.Clear();
        int size = c.Dc.Decode(input);
        Require(size <= 11);
        c.InputDc += input.Signed(size);
        Require(c.InputDc is >= -2047 and <= 2047);
        coefficients[0] = c.InputDc * quant[0];
        for (int i = 1; i < 64;)
        {
            int symbol = c.Ac.Decode(input);
            if (symbol == 0) return;
            int bits = symbol & 15;
            i += symbol >> 4;
            Require(i < 64 && (bits is >= 1 and <= 10 || symbol == 240));
            coefficients[Order[i]] = input.Signed(bits) * quant[i];
            i++;
        }
    }

    private static void WriteBlock(Component c, EntropyWriter output, ReadOnlySpan<int> coefficients)
    {
        // DC is differential. Recreate its prediction chain even on the
        // first untouched block after the edited one.
        static int Length(int value)
        {
            int length = 0;
            for (int n = Math.Abs(value); n > 0; n >>= 1) length++;
            return length;
        }
        int diff = coefficients[0] - c.OutputDc;
        c.OutputDc = coefficients[0];
        int bits = Length(diff);
        Require(bits <= 11);
        c.Dc.Emit(output, bits);
        output.Signed(bits, diff);
        int run = 0;
        for (int i = 1; i < 64; i++)
        {
            int value = coefficients[Order[i]];
            if (value == 0) { run++; continue; }
            while (run >= 16) { c.Ac.Emit(output, 240); run -= 16; }
            bits = Length(value);
            Require(bits <= 10);
            c.Ac.Emit(output, (run << 4) | bits);
            output.Signed(bits, value);
            run = 0;
        }
        if (run > 0) c.Ac.Emit(output, 0);
    }

    // Orthonormal JPEG transform. Unit quantizers let us copy the original
    // dequantized values exactly. Only blocks touched by the mask are ever
    // transformed, so even very sharp edges elsewhere avoid recompression.
    private static readonly double[] Basis = Enumerable.Range(0, 64).Select(i =>
    {
        int u = i / 8, x = i % 8;
        return u == 0 ? 1 / Math.Sqrt(8) : .5 * Math.Cos(Math.PI * (2 * x + 1) * u / 16);
    }).ToArray();

    private static void RepairBlock(ReadOnlySpan<byte> selected, ReadOnlySpan<byte> pixels,
        int width, int height, int channels, int x, int y, int sampleX, int sampleY,
        int plane, Span<int> coefficients, bool blendEdges, bool protectPrint)
    {
        bool touched = false, fringe = true;
        for (int j = y; fringe && j < Math.Min(y + sampleY * 8, height); j++)
        {
            var strip = selected.Slice(j * width + x, Math.Min(8 * sampleX, width - x));
            if (!strip.ContainsAnyExcept((byte)0)) continue;
            touched = true;
            fringe = !strip.ContainsAnyExcept((byte)0, (byte)2);
        }
        if (!touched) return;
        double largest = 0;
        Span<double> work = stackalloc double[64];
        Span<double> spatial = stackalloc double[64];
        Span<int> previous = stackalloc int[64];
        if (protectPrint) coefficients.CopyTo(previous);
        for (int v = 0; v < 8; v++)
            for (int i = 0; i < 8; i++)
            {
                double t = 0;
                for (int u = 0; u < 8; u++) t += Basis[u * 8 + i] * coefficients[v * 8 + u];
                work[v * 8 + i] = t;
            }
        for (int j = 0; j < 8; j++)
            for (int i = 0; i < 8; i++)
            {
                double original = 0;
                for (int v = 0; v < 8; v++) original += Basis[v * 8 + j] * work[v * 8 + i];
                // A subsampled colour value is shared by a 2x2 group and the
                // upsampler may blend it into the immediately adjacent pixels.
                // Leave that value unchanged on the outside of the mask.
                if (plane != 0 && (sampleX > 1 || sampleY > 1) &&
                    !CanReplaceColor(selected, width, height, x + i * sampleX, y + j * sampleY, sampleX, sampleY, blendEdges))
                {
                    spatial[j * 8 + i] = original;
                    continue;
                }
                double sum = 0;
                for (int b = 0; b < sampleY; b++)
                    for (int a = 0; a < sampleX; a++)
                    {
                        int pos = Math.Min(height - 1, y + j * sampleY + b) * width + Math.Min(width - 1, x + i * sampleX + a);
                        if (selected[pos] == 0) { sum += original; continue; }
                        int p = pos * channels;
                        if (channels == 1) { sum += pixels[p] - 128; continue; }
                        int r = pixels[p], g = pixels[p + 1], blue = pixels[p + 2];
                        sum += plane switch
                        {
                            0 => .299 * r + .587 * g + .114 * blue - 128,
                            1 => -.168736 * r - .331264 * g + .5 * blue,
                            _ => .5 * r - .418688 * g - .081312 * blue
                        };
                    }
                spatial[j * 8 + i] = sum / (sampleX * sampleY);
                largest = Math.Max(largest, Math.Abs(spatial[j * 8 + i] - original));
            }

        // A soft margin may barely brush the next block of clean paper.
        // Requantizing an already matching block can move a pixel outside
        // the repair. Preserve all its original coefficients instead. Never
        // take this path on glyphs, rule reconstruction or a boundary retry.
        if (fringe && largest <= 2) return;
        for (int j = 0; j < 8; j++)
            for (int u = 0; u < 8; u++)
            {
                double t = 0;
                for (int i = 0; i < 8; i++) t += Basis[u * 8 + i] * spatial[j * 8 + i];
                work[j * 8 + u] = t;
            }
        for (int v = 0; v < 8; v++)
            for (int u = 0; u < 8; u++)
            {
                double t = 0;
                for (int j = 0; j < 8; j++) t += Basis[v * 8 + j] * work[j * 8 + u];
                coefficients[v * 8 + u] = (int)Math.Round(t);
            }
        if (protectPrint && !previous.SequenceEqual(coefficients))
            ProtectPrint(selected, pixels, width, height, channels, x, y, sampleX, sampleY, previous, coefficients);
    }

    private static bool CanReplaceColor(ReadOnlySpan<byte> mask, int width, int height,
        int x, int y, int sampleX, int sampleY, bool blendEdges)
    {
        int l = Math.Max(0, x - (sampleX - 1)), r = Math.Min(width, x + sampleX + sampleX - 1);
        int t = Math.Max(0, y - (sampleY - 1)), b = Math.Min(height, y + sampleY + sampleY - 1);
        if (r <= l || t >= b) return false;
        bool interior = true;
        for (int row = t; row < b; row++)
            for (int col = l; col < r; col++)
            {
                var value = mask[row * width + col];
                if (value == 0) interior = false;
                else if (blendEdges && (value & 8) != 0) return true;
            }
        return interior;
    }

    private sealed class Table
    {
        private readonly int[] _first = new int[17], _count = new int[17], _offset = new int[17];
        private readonly int[] _symbol = new int[256], _code = new int[256], _length = new int[256];
        internal Table(Func<int> read)
        {
            for (int i = 1; i <= 16; i++) _count[i] = read();
            int code = 0, current = 0;
            for (int i = 1; i <= 16; i++)
            {
                _first[i] = code;
                _offset[i] = current;
                Require(current + _count[i] <= 256 && code + _count[i] < (1 << i));
                for (int j = 0; j < _count[i]; j++)
                {
                    int v = read();
                    Require(_length[v] == 0);
                    _symbol[current++] = v;
                    _code[v] = code++;
                    _length[v] = i;
                }
                code <<= 1;
            }
        }
        internal int Decode(EntropyReader reader)
        {
            int code = 0;
            for (int i = 1; i <= 16; i++)
            {
                code = (code << 1) | reader.Read(1);
                int j = code - _first[i];
                if ((uint)j < (uint)_count[i]) return _symbol[_offset[i] + j];
            }
            throw new InvalidDataException();
        }
        internal void Emit(EntropyWriter w, int value)
        {
            Require(_length[value] != 0);
            w.Write(_length[value], _code[value]);
        }
    }

    private sealed class EntropyReader(byte[] source, int start)
    {
        private int _pos = start, _buffer, _bits;
        internal bool AtEnd => _pos == source.Length - 2 && source[_pos] == 255 && source[_pos + 1] == 217;
        internal int Signed(int size)
        {
            if (size == 0) return 0;
            int v = Read(size);
            return v < (1 << (size - 1)) ? v - ((1 << size) - 1) : v;
        }
        internal int Read(int count)
        {
            while (_bits < count)
            {
                Require(_pos < source.Length);
                int b = source[_pos++];
                if (b == 255) Require(_pos < source.Length && source[_pos++] == 0);
                _buffer = (_buffer << 8) | b;
                _bits += 8;
            }
            _bits -= count;
            return (_buffer >> _bits) & ((1 << count) - 1);
        }
    }

    private sealed class EntropyWriter(Stream stream)
    {
        private int _buffer, _bits;
        internal void Signed(int bits, int value) => Write(bits, value < 0 ? value + (1 << bits) - 1 : value);
        internal void Write(int count, int value)
        {
            _bits += count;
            _buffer = (_buffer << count) | value;
            while (_bits >= 8)
            {
                _bits -= 8;
                byte b = (byte)(_buffer >> _bits);
                stream.WriteByte(b);
                if (b == 255) stream.WriteByte(0);
            }
        }
        internal void Complete()
        {
            if (_bits != 0) Write(8 - _bits, (1 << (8 - _bits)) - 1);
            stream.WriteByte(255);
            stream.WriteByte(217);
        }
    }
}
