using System.Buffers.Binary;

namespace OcarinaNotes;

public static class Astc
{
    const int BlockBytes = 16;
    const int MaxWeights = 64;
    const int MinWeightBits = 24;
    const int MaxWeightBits = 96;
    const int MaxColorIntegers = 18;
    const int Quant6 = 4;
    static readonly (int Trits, int Quints, int Bits)[] Ise =
    {
        (0, 0, 1), (1, 0, 0), (0, 0, 2), (0, 1, 0), (1, 0, 1), (0, 0, 3), (0, 1, 1), (1, 0, 2), (0, 0, 4), (0, 1, 2), (1, 0, 3),
        (0, 0, 5), (0, 1, 3), (1, 0, 4), (0, 0, 6), (0, 1, 4), (1, 0, 5), (0, 0, 7), (0, 1, 5), (1, 0, 6), (0, 0, 8)
    };
    static readonly byte[] Trits = new byte[256 * 5];
    static readonly byte[] Quints = new byte[128 * 3];
    static readonly byte[][] ColorValues = new byte[Ise.Length][];
    static readonly byte[][] WeightValues = new byte[12][];
    static readonly sbyte[,] ColorQuant = new sbyte[MaxColorIntegers / 2 + 1, 129];

    static Astc()
    {
        for (var t = 0; t < 256; t++)
        {
            int c, t3, t4;
            if ((t >> 2 & 7) == 7)
            {
                c = (t >> 5 & 7) << 2 | (t & 3);
                t4 = 2;
                t3 = 2;
            }
            else
            {
                c = t & 0x1F;
                if ((t >> 5 & 3) == 3)
                {
                    t4 = 2;
                    t3 = t >> 7 & 1;
                }
                else
                {
                    t4 = t >> 7 & 1;
                    t3 = t >> 5 & 3;
                }
            }
            int t0, t1, t2;
            if ((c & 3) == 3)
            {
                t2 = 2;
                t1 = c >> 4 & 1;
                t0 = (c >> 3 & 1) << 1 | (c >> 2 & 1 & ~(c >> 3) & 1);
            }
            else if ((c >> 2 & 3) == 3)
            {
                t2 = 2;
                t1 = 2;
                t0 = c & 3;
            }
            else
            {
                t2 = c >> 4 & 1;
                t1 = c >> 2 & 3;
                t0 = (c >> 1 & 1) << 1 | (c & 1 & ~(c >> 1) & 1);
            }
            Trits[t * 5] = (byte)t0;
            Trits[t * 5 + 1] = (byte)t1;
            Trits[t * 5 + 2] = (byte)t2;
            Trits[t * 5 + 3] = (byte)t3;
            Trits[t * 5 + 4] = (byte)t4;
        }
        for (var q = 0; q < 128; q++)
        {
            int q0, q1, q2;
            if ((q >> 1 & 3) == 3 && (q >> 5 & 3) == 0)
            {
                var b0 = q & 1;
                q2 = b0 << 2 | (q >> 4 & 1 & ~b0 & 1) << 1 | (q >> 3 & 1 & ~b0 & 1);
                q1 = 4;
                q0 = 4;
            }
            else
            {
                int c;
                if ((q >> 1 & 3) == 3)
                {
                    q2 = 4;
                    c = (q >> 3 & 3) << 3 | (~(q >> 5) & 3) << 1 | (q & 1);
                }
                else
                {
                    q2 = q >> 5 & 3;
                    c = q & 0x1F;
                }
                if ((c & 7) == 5)
                {
                    q1 = 4;
                    q0 = c >> 3 & 3;
                }
                else
                {
                    q1 = c >> 3 & 3;
                    q0 = c & 7;
                }
            }
            Quints[q * 3] = (byte)q0;
            Quints[q * 3 + 1] = (byte)q1;
            Quints[q * 3 + 2] = (byte)q2;
        }
        for (var level = 0; level < Ise.Length; level++)
        {
            ColorValues[level] = ColorTable(level);
            if (level < WeightValues.Length)
                WeightValues[level] = WeightTable(level);
        }
        for (var pairs = 1; pairs <= MaxColorIntegers / 2; pairs++)
            for (var bits = 0; bits <= 128; bits++)
            {
                ColorQuant[pairs, bits] = -1;
                for (var level = Ise.Length - 1; level >= 0; level--)
                    if (SequenceBits(pairs * 2, level) <= bits)
                    {
                        ColorQuant[pairs, bits] = (sbyte)level;
                        break;
                    }
            }
    }

    static int Levels(int level)
    {
        var (trits, quints, bits) = Ise[level];
        return (trits == 1 ? 3 : quints == 1 ? 5 : 1) << bits;
    }

    static int Replicate(int value, int from, int to)
    {
        var result = 0;
        var have = 0;
        while (have < to)
        {
            result = result << from | value;
            have += from;
        }
        return result >> (have - to);
    }

    static byte[] ColorTable(int level)
    {
        var (trits, quints, bits) = Ise[level];
        var table = new byte[Levels(level)];
        for (var v = 0; v < table.Length; v++)
        {
            if (trits == 0 && quints == 0)
            {
                table[v] = (byte)Replicate(v, bits, 8);
                continue;
            }
            var digit = v >> bits;
            var m = v & ((1 << bits) - 1);
            if (bits == 0)
            {
                table[v] = (byte)(digit * 255 / (trits == 1 ? 2 : 4));
                continue;
            }
            var a = (m & 1) != 0 ? 0x1FF : 0;
            var x = m >> 1;
            int b, c;
            if (trits == 1)
                (b, c) = bits switch
                {
                    1 => (0, 204),
                    2 => (x << 8 | x << 4 | x << 2 | x << 1, 93),
                    3 => (x << 7 | x << 2 | x, 44),
                    4 => (x << 6 | x, 22),
                    5 => (x << 5 | x >> 2, 11),
                    _ => (x << 4 | x >> 4, 5)
                };
            else
                (b, c) = bits switch
                {
                    1 => (0, 113),
                    2 => (x << 8 | x << 3 | x << 2, 54),
                    3 => (x << 7 | x << 1 | x >> 1, 26),
                    4 => (x << 6 | x >> 1, 13),
                    _ => (x << 5 | x >> 3, 6)
                };
            var t = digit * c + b;
            t ^= a;
            table[v] = (byte)((a & 0x80) | t >> 2);
        }
        return table;
    }

    static byte[] WeightTable(int level)
    {
        var (trits, quints, bits) = Ise[level];
        var table = new byte[Levels(level)];
        for (var v = 0; v < table.Length; v++)
        {
            int t;
            if (trits == 0 && quints == 0)
                t = Replicate(v, bits, 6);
            else
            {
                var digit = v >> bits;
                var m = v & ((1 << bits) - 1);
                if (bits == 0)
                    t = trits == 1 ? new[] { 0, 32, 63 }[digit] : new[] { 0, 16, 32, 47, 63 }[digit];
                else
                {
                    var a = (m & 1) != 0 ? 0x7F : 0;
                    var x = m >> 1;
                    int b, c;
                    if (trits == 1)
                        (b, c) = bits switch
                        {
                            1 => (0, 50),
                            2 => (x << 6 | x << 2 | x, 23),
                            _ => (x << 5 | x, 11)
                        };
                    else
                        (b, c) = bits switch
                        {
                            1 => (0, 28),
                            _ => (x << 6 | x << 1, 13)
                        };
                    t = digit * c + b;
                    t ^= a;
                    t = (a & 0x20) | t >> 2;
                }
            }
            table[v] = (byte)(t > 32 ? t + 1 : t);
        }
        return table;
    }

    static int SequenceBits(int count, int level)
    {
        var (trits, quints, bits) = Ise[level];
        return count * bits + (trits == 1 ? (count * 8 + 4) / 5 : 0) + (quints == 1 ? (count * 7 + 2) / 3 : 0);
    }

    public static byte[] Decode(ReadOnlySpan<byte> blocks, int width, int height, int blockWidth, int blockHeight, out int errorBlocks)
    {
        var across = (width + blockWidth - 1) / blockWidth;
        var down = (height + blockHeight - 1) / blockHeight;
        if (blocks.Length < across * down * BlockBytes)
            throw new InvalidDataException($"{blocks.Length} bytes for {across} × {down} blocks");
        var decoder = new Decoder(blockWidth, blockHeight);
        var rgba = new byte[width * height * 4];
        var texel = new byte[blockWidth * blockHeight * 4];
        errorBlocks = 0;
        for (var by = 0; by < down; by++)
            for (var bx = 0; bx < across; bx++)
            {
                var at = (by * across + bx) * BlockBytes;
                var lo = BinaryPrimitives.ReadUInt64LittleEndian(blocks[at..]);
                var hi = BinaryPrimitives.ReadUInt64LittleEndian(blocks[(at + 8)..]);
                if (!decoder.Block(lo, hi, texel))
                {
                    errorBlocks++;
                    for (var i = 0; i < texel.Length; i += 4)
                    {
                        texel[i] = 0xFF;
                        texel[i + 1] = 0;
                        texel[i + 2] = 0xFF;
                        texel[i + 3] = 0xFF;
                    }
                }
                var x0 = bx * blockWidth;
                var y0 = by * blockHeight;
                var w = Math.Min(blockWidth, width - x0);
                var h = Math.Min(blockHeight, height - y0);
                for (var y = 0; y < h; y++)
                    Buffer.BlockCopy(texel, y * blockWidth * 4, rgba, ((y0 + y) * width + x0) * 4, w * 4);
            }
        return rgba;
    }

    readonly struct BlockMode
    {
        public BlockMode(int x, int y, bool dual, int quant, int weightBits)
        {
            Valid = true;
            X = x;
            Y = y;
            Dual = dual;
            Quant = quant;
            WeightBits = weightBits;
        }

        public bool Valid { get; }
        public int X { get; }
        public int Y { get; }
        public bool Dual { get; }
        public int Quant { get; }
        public int WeightBits { get; }
    }

    sealed class Grid
    {
        public Grid(int texels)
        {
            Index = new int[texels * 4];
            Factor = new int[texels * 4];
        }

        public int[] Index { get; }
        public int[] Factor { get; }
    }

    sealed class Decoder
    {
        readonly int _width;
        readonly int _height;
        readonly int _texels;
        readonly bool _small;
        readonly BlockMode?[] _modes = new BlockMode?[2048];
        readonly Dictionary<int, byte[]> _partitions = new();
        readonly Dictionary<int, Grid> _grids = new();
        readonly int[] _cem = new int[4];
        readonly int[] _colors = new int[MaxColorIntegers];
        readonly int[] _weights = new int[MaxWeights];
        readonly int[] _plane1;
        readonly int[] _plane2;
        readonly int[] _ends = new int[4 * 8];

        public Decoder(int width, int height)
        {
            _width = width;
            _height = height;
            _texels = width * height;
            _small = _texels < 31;
            _plane1 = new int[_texels];
            _plane2 = new int[_texels];
        }

        static uint Bits(ulong lo, ulong hi, int start, int count)
        {
            if (count == 0)
                return 0;
            var v = start >= 64 ? hi >> (start - 64) : start == 0 ? lo : lo >> start | hi << (64 - start);
            return (uint)(v & ((1UL << count) - 1));
        }

        static ulong Reverse(ulong v)
        {
            v = (v >> 1 & 0x5555555555555555UL) | (v & 0x5555555555555555UL) << 1;
            v = (v >> 2 & 0x3333333333333333UL) | (v & 0x3333333333333333UL) << 2;
            v = (v >> 4 & 0x0F0F0F0F0F0F0F0FUL) | (v & 0x0F0F0F0F0F0F0F0FUL) << 4;
            return BinaryPrimitives.ReverseEndianness(v);
        }

        public bool Block(ulong lo, ulong hi, byte[] output)
        {
            var mode = (int)(lo & 0x7FF);
            if ((mode & 0x1FF) == 0x1FC)
                return VoidExtent(lo, hi, mode, output);
            var bm = Mode(mode);
            if (!bm.Valid)
                return false;
            var partitions = (int)Bits(lo, hi, 11, 2) + 1;
            if (bm.Dual && partitions == 4)
                return false;
            var below = 128 - bm.WeightBits;
            int colorStart;
            if (partitions == 1)
            {
                _cem[0] = (int)Bits(lo, hi, 13, 4);
                colorStart = 17;
            }
            else
            {
                colorStart = 29;
                var low = (int)Bits(lo, hi, 23, 6);
                if ((low & 3) == 0)
                    for (var i = 0; i < partitions; i++)
                        _cem[i] = low >> 2;
                else
                {
                    var extra = 3 * partitions - 4;
                    below -= extra;
                    var encoded = low | (int)Bits(lo, hi, below, extra) << 6;
                    var baseClass = (encoded & 3) - 1;
                    var bit = 2;
                    for (var i = 0; i < partitions; i++)
                        _cem[i] = ((encoded >> bit++ & 1) + baseClass) << 2;
                    for (var i = 0; i < partitions; i++, bit += 2)
                        _cem[i] += encoded >> bit & 3;
                }
            }
            var plane2 = -1;
            if (bm.Dual)
            {
                below -= 2;
                plane2 = (int)Bits(lo, hi, below, 2);
            }
            var integers = 0;
            for (var i = 0; i < partitions; i++)
                integers += ((_cem[i] >> 2) + 1) * 2;
            if (integers > MaxColorIntegers)
                return false;
            var colorBits = Math.Max(below - colorStart, 0);
            var colorLevel = ColorQuant[integers / 2, Math.Min(colorBits, 128)];
            if (colorLevel < Quant6)
                return false;
            Sequence(lo, hi, colorStart, integers, colorLevel, _colors);
            var colorTable = ColorValues[colorLevel];
            for (var i = 0; i < integers; i++)
                _colors[i] = colorTable[_colors[i]];

            var weightCount = bm.X * bm.Y * (bm.Dual ? 2 : 1);
            Sequence(Reverse(hi), Reverse(lo), 0, weightCount, bm.Quant, _weights);
            var weightTable = WeightValues[bm.Quant];
            for (var i = 0; i < weightCount; i++)
                _weights[i] = weightTable[_weights[i]];
            Infill(bm);

            var offset = 0;
            for (var p = 0; p < partitions; p++)
                if (!Endpoints(_cem[p], _colors, ref offset, p))
                    return false;

            var table = partitions > 1 ? Partition(partitions, (int)Bits(lo, hi, 13, 10)) : null;
            for (var t = 0; t < _texels; t++)
            {
                var p = table is null ? 0 : table[t];
                for (var c = 0; c < 4; c++)
                {
                    var w = c == plane2 ? _plane2[t] : _plane1[t];
                    var e0 = _ends[p * 8 + c];
                    var e1 = _ends[p * 8 + 4 + c];
                    if (c < 3)
                    {
                        e0 = e0 << 8 | 0x80;
                        e1 = e1 << 8 | 0x80;
                    }
                    else
                    {
                        e0 *= 257;
                        e1 *= 257;
                    }
                    var v = (e0 * (64 - w) + e1 * w + 32) >> 6;
                    output[t * 4 + c] = c < 3 ? (byte)(v >> 8) : Alpha(v);
                }
            }
            return true;
        }

        bool VoidExtent(ulong lo, ulong hi, int mode, byte[] output)
        {
            if ((mode & 0x200) != 0 || Bits(lo, hi, 10, 2) != 3)
                return false;
            var lowS = Bits(lo, hi, 12, 13);
            var highS = Bits(lo, hi, 25, 13);
            var lowT = Bits(lo, hi, 38, 13);
            var highT = Bits(lo, hi, 51, 13);
            var allOnes = lowS == 0x1FFF && highS == 0x1FFF && lowT == 0x1FFF && highT == 0x1FFF;
            if (!allOnes && (lowS >= highS || lowT >= highT))
                return false;
            var r = (byte)(Bits(lo, hi, 64, 16) >> 8);
            var g = (byte)(Bits(lo, hi, 80, 16) >> 8);
            var b = (byte)(Bits(lo, hi, 96, 16) >> 8);
            var a = Alpha((int)Bits(lo, hi, 112, 16));
            for (var t = 0; t < _texels; t++)
            {
                output[t * 4] = r;
                output[t * 4 + 1] = g;
                output[t * 4 + 2] = b;
                output[t * 4 + 3] = a;
            }
            return true;
        }

        static byte Alpha(int unorm16) => (byte)((unorm16 * 255 + 32767) / 65535);

        BlockMode Mode(int mode)
        {
            if (_modes[mode] is { } known)
                return known;
            var decoded = DecodeMode(mode);
            _modes[mode] = decoded;
            return decoded;
        }

        BlockMode DecodeMode(int mode)
        {
            var baseQuant = mode >> 4 & 1;
            var h = mode >> 9 & 1;
            var d = mode >> 10 & 1;
            var a = mode >> 5 & 3;
            int x, y;
            if ((mode & 3) != 0)
            {
                baseQuant |= (mode & 3) << 1;
                var b = mode >> 7 & 3;
                switch (mode >> 2 & 3)
                {
                    case 0:
                        (x, y) = (b + 4, a + 2);
                        break;
                    case 1:
                        (x, y) = (b + 8, a + 2);
                        break;
                    case 2:
                        (x, y) = (a + 2, b + 8);
                        break;
                    default:
                        b &= 1;
                        (x, y) = (mode & 0x100) != 0 ? (b + 2, a + 2) : (a + 2, b + 6);
                        break;
                }
            }
            else
            {
                baseQuant |= (mode >> 2 & 3) << 1;
                if ((mode >> 2 & 3) == 0)
                    return default;
                var b = mode >> 9 & 3;
                switch (mode >> 7 & 3)
                {
                    case 0:
                        (x, y) = (12, a + 2);
                        break;
                    case 1:
                        (x, y) = (a + 2, 12);
                        break;
                    case 2:
                        (x, y) = (a + 6, b + 6);
                        d = 0;
                        h = 0;
                        break;
                    default:
                        switch (mode >> 5 & 3)
                        {
                            case 0:
                                (x, y) = (6, 10);
                                break;
                            case 1:
                                (x, y) = (10, 6);
                                break;
                            default:
                                return default;
                        }
                        break;
                }
            }
            if (x > _width || y > _height)
                return default;
            var count = x * y * (d + 1);
            var quant = baseQuant - 2 + 6 * h;
            var bits = SequenceBits(count, quant);
            if (count > MaxWeights || bits < MinWeightBits || bits > MaxWeightBits)
                return default;
            return new BlockMode(x, y, d != 0, quant, bits);
        }

        static void Sequence(ulong lo, ulong hi, int start, int count, int level, int[] values)
        {
            var (trits, quints, n) = Ise[level];
            var end = start + SequenceBits(count, level);
            var pos = start;
            uint Read(int bits)
            {
                if (bits == 0 || pos >= end)
                {
                    pos += bits;
                    return 0;
                }
                var take = Math.Min(bits, end - pos);
                var v = Bits(lo, hi, pos, take);
                pos += bits;
                return v;
            }
            if (trits == 1)
            {
                Span<int> m = stackalloc int[5];
                for (var i = 0; i < count; i += 5)
                {
                    m[0] = (int)Read(n);
                    var t = (int)Read(2);
                    m[1] = (int)Read(n);
                    t |= (int)Read(2) << 2;
                    m[2] = (int)Read(n);
                    t |= (int)Read(1) << 4;
                    m[3] = (int)Read(n);
                    t |= (int)Read(2) << 5;
                    m[4] = (int)Read(n);
                    t |= (int)Read(1) << 7;
                    for (var j = 0; j < 5 && i + j < count; j++)
                        values[i + j] = Trits[t * 5 + j] << n | m[j];
                }
            }
            else if (quints == 1)
            {
                Span<int> m = stackalloc int[3];
                for (var i = 0; i < count; i += 3)
                {
                    m[0] = (int)Read(n);
                    var q = (int)Read(3);
                    m[1] = (int)Read(n);
                    q |= (int)Read(2) << 3;
                    m[2] = (int)Read(n);
                    q |= (int)Read(2) << 5;
                    for (var j = 0; j < 3 && i + j < count; j++)
                        values[i + j] = Quints[q * 3 + j] << n | m[j];
                }
            }
            else
                for (var i = 0; i < count; i++)
                    values[i] = (int)Read(n);
        }

        void Infill(BlockMode bm)
        {
            var grid = GridFor(bm.X, bm.Y);
            var stride = bm.Dual ? 2 : 1;
            for (var t = 0; t < _texels; t++)
            {
                var i = t * 4;
                _plane1[t] = (_weights[grid.Index[i] * stride] * grid.Factor[i]
                    + _weights[grid.Index[i + 1] * stride] * grid.Factor[i + 1]
                    + _weights[grid.Index[i + 2] * stride] * grid.Factor[i + 2]
                    + _weights[grid.Index[i + 3] * stride] * grid.Factor[i + 3] + 8) >> 4;
                if (bm.Dual)
                    _plane2[t] = (_weights[grid.Index[i] * 2 + 1] * grid.Factor[i]
                        + _weights[grid.Index[i + 1] * 2 + 1] * grid.Factor[i + 1]
                        + _weights[grid.Index[i + 2] * 2 + 1] * grid.Factor[i + 2]
                        + _weights[grid.Index[i + 3] * 2 + 1] * grid.Factor[i + 3] + 8) >> 4;
            }
        }

        Grid GridFor(int wx, int wy)
        {
            var key = wx << 8 | wy;
            if (_grids.TryGetValue(key, out var known))
                return known;
            var grid = new Grid(_texels);
            var ds = (1024 + _width / 2) / (_width - 1);
            var dt = (1024 + _height / 2) / (_height - 1);
            var last = wx * wy - 1;
            for (var t = 0; t < _texels; t++)
            {
                var s = t % _width;
                var u = t / _width;
                var gs = (ds * s * (wx - 1) + 32) >> 6;
                var gt = (dt * u * (wy - 1) + 32) >> 6;
                var js = gs >> 4;
                var fs = gs & 0xF;
                var jt = gt >> 4;
                var ft = gt & 0xF;
                var v0 = js + jt * wx;
                var w11 = (fs * ft + 8) >> 4;
                var i = t * 4;
                grid.Index[i] = Math.Min(v0, last);
                grid.Index[i + 1] = Math.Min(v0 + 1, last);
                grid.Index[i + 2] = Math.Min(v0 + wx, last);
                grid.Index[i + 3] = Math.Min(v0 + wx + 1, last);
                grid.Factor[i] = 16 - fs - ft + w11;
                grid.Factor[i + 1] = fs - w11;
                grid.Factor[i + 2] = ft - w11;
                grid.Factor[i + 3] = w11;
            }
            _grids[key] = grid;
            return grid;
        }

        byte[] Partition(int count, int seed)
        {
            var key = count << 10 | seed;
            if (_partitions.TryGetValue(key, out var known))
                return known;
            var table = new byte[_texels];
            for (var t = 0; t < _texels; t++)
                table[t] = (byte)Select(seed, t % _width, t / _width, count, _small);
            _partitions[key] = table;
            return table;
        }

        static int Select(int seed, int x, int y, int count, bool small)
        {
            if (small)
            {
                x <<= 1;
                y <<= 1;
            }
            seed += (count - 1) * 1024;
            var rnum = Hash((uint)seed);
            Span<int> s = stackalloc int[12];
            s[0] = (int)(rnum & 0xF);
            s[1] = (int)(rnum >> 4 & 0xF);
            s[2] = (int)(rnum >> 8 & 0xF);
            s[3] = (int)(rnum >> 12 & 0xF);
            s[4] = (int)(rnum >> 16 & 0xF);
            s[5] = (int)(rnum >> 20 & 0xF);
            s[6] = (int)(rnum >> 24 & 0xF);
            s[7] = (int)(rnum >> 28 & 0xF);
            s[8] = (int)(rnum >> 18 & 0xF);
            s[9] = (int)(rnum >> 22 & 0xF);
            s[10] = (int)(rnum >> 26 & 0xF);
            s[11] = (int)((rnum >> 30 | rnum << 2) & 0xF);
            for (var i = 0; i < 12; i++)
                s[i] *= s[i];
            int sh1, sh2;
            if ((seed & 1) != 0)
            {
                sh1 = (seed & 2) != 0 ? 4 : 5;
                sh2 = count == 3 ? 6 : 5;
            }
            else
            {
                sh1 = count == 3 ? 6 : 5;
                sh2 = (seed & 2) != 0 ? 4 : 5;
            }
            var sh3 = (seed & 0x10) != 0 ? sh1 : sh2;
            for (var i = 0; i < 8; i++)
                s[i] >>= i % 2 == 0 ? sh1 : sh2;
            for (var i = 8; i < 12; i++)
                s[i] >>= sh3;
            var a = (s[0] * x + s[1] * y + (int)(rnum >> 14)) & 0x3F;
            var b = (s[2] * x + s[3] * y + (int)(rnum >> 10)) & 0x3F;
            var c = (s[4] * x + s[5] * y + (int)(rnum >> 6)) & 0x3F;
            var d = (s[6] * x + s[7] * y + (int)(rnum >> 2)) & 0x3F;
            if (count < 4)
                d = 0;
            if (count < 3)
                c = 0;
            if (a >= b && a >= c && a >= d)
                return 0;
            if (b >= c && b >= d)
                return 1;
            return c >= d ? 2 : 3;
        }

        static uint Hash(uint n)
        {
            n ^= n >> 15;
            n *= 0xEEDE0891;
            n ^= n >> 5;
            n += n << 16;
            n ^= n >> 7;
            n ^= n >> 3;
            n ^= n << 6;
            n ^= n >> 17;
            return n;
        }

        bool Endpoints(int cem, int[] v, ref int offset, int partition)
        {
            var o = offset;
            offset += ((cem >> 2) + 1) * 2;
            var e = partition * 8;
            switch (cem)
            {
                case 0:
                    Set(e, v[o], v[o], v[o], 255, v[o + 1], v[o + 1], v[o + 1], 255);
                    return true;
                case 1:
                {
                    var l0 = v[o] >> 2 | (v[o + 1] & 0xC0);
                    var l1 = Math.Min(l0 + (v[o + 1] & 0x3F), 255);
                    Set(e, l0, l0, l0, 255, l1, l1, l1, 255);
                    return true;
                }
                case 4:
                    Set(e, v[o], v[o], v[o], v[o + 2], v[o + 1], v[o + 1], v[o + 1], v[o + 3]);
                    return true;
                case 5:
                {
                    var (d0, b0) = Transfer(v[o + 1], v[o]);
                    var (d1, b1) = Transfer(v[o + 3], v[o + 2]);
                    var l1 = Clamp(b0 + d0);
                    Set(e, b0, b0, b0, b1, l1, l1, l1, Clamp(b1 + d1));
                    return true;
                }
                case 6:
                    Set(e, v[o] * v[o + 3] >> 8, v[o + 1] * v[o + 3] >> 8, v[o + 2] * v[o + 3] >> 8, 255, v[o], v[o + 1], v[o + 2], 255);
                    return true;
                case 8:
                    Direct(e, v[o], v[o + 1], v[o + 2], v[o + 3], v[o + 4], v[o + 5], 255, 255);
                    return true;
                case 9:
                    Delta(e, v, o, false);
                    return true;
                case 10:
                    Set(e, v[o] * v[o + 3] >> 8, v[o + 1] * v[o + 3] >> 8, v[o + 2] * v[o + 3] >> 8, v[o + 4], v[o], v[o + 1], v[o + 2], v[o + 5]);
                    return true;
                case 12:
                    Direct(e, v[o], v[o + 1], v[o + 2], v[o + 3], v[o + 4], v[o + 5], v[o + 6], v[o + 7]);
                    return true;
                case 13:
                    Delta(e, v, o, true);
                    return true;
                default:
                    return false;
            }
        }

        void Direct(int e, int r0, int r1, int g0, int g1, int b0, int b1, int a0, int a1)
        {
            if (r1 + g1 + b1 >= r0 + g0 + b0)
                Set(e, r0, g0, b0, a0, r1, g1, b1, a1);
            else
                Set(e, (r1 + b1) >> 1, (g1 + b1) >> 1, b1, a1, (r0 + b0) >> 1, (g0 + b0) >> 1, b0, a0);
        }

        void Delta(int e, int[] v, int o, bool alpha)
        {
            var (dr, br) = Transfer(v[o + 1], v[o]);
            var (dg, bg) = Transfer(v[o + 3], v[o + 2]);
            var (db, bb) = Transfer(v[o + 5], v[o + 4]);
            var (da, ba) = alpha ? Transfer(v[o + 7], v[o + 6]) : (0, 255);
            int r0 = br, g0 = bg, b0 = bb, a0 = ba;
            int r1 = br + dr, g1 = bg + dg, b1 = bb + db, a1 = ba + da;
            if (dr + dg + db >= 0)
                Set(e, Clamp(r0), Clamp(g0), Clamp(b0), Clamp(a0), Clamp(r1), Clamp(g1), Clamp(b1), Clamp(a1));
            else
                Set(e, Clamp((r1 + b1) >> 1), Clamp((g1 + b1) >> 1), Clamp(b1), Clamp(a1), Clamp((r0 + b0) >> 1), Clamp((g0 + b0) >> 1), Clamp(b0), Clamp(a0));
        }

        static (int Delta, int Base) Transfer(int a, int b)
        {
            b >>= 1;
            b |= a & 0x80;
            a >>= 1;
            a &= 0x3F;
            if ((a & 0x20) != 0)
                a -= 0x40;
            return (a, b);
        }

        static int Clamp(int v) => Math.Clamp(v, 0, 255);

        void Set(int e, int r0, int g0, int b0, int a0, int r1, int g1, int b1, int a1)
        {
            _ends[e] = r0;
            _ends[e + 1] = g0;
            _ends[e + 2] = b0;
            _ends[e + 3] = a0;
            _ends[e + 4] = r1;
            _ends[e + 5] = g1;
            _ends[e + 6] = b1;
            _ends[e + 7] = a1;
        }
    }
}
