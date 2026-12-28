using System.Buffers.Binary;

namespace InkPad.Core;

// A small ProRes 4444 encoder, written from the published bitstream layout (SMPTE RDD 36).
// The picture is cut into 128 x 16 slices. Ink only touches a few at a time, so the rest are reused from the last frame.
public class ProRes4444
{
    readonly int _w, _h, _mw, _mh; readonly float[] _y, _u, _v; readonly ushort[] _a;
    readonly List<(int X, int Y, int Mbs)> _slices = new(); readonly int[] _sliceAt; readonly bool[] _dirty; readonly byte[][] _cache;
    const int Q = 4; // finest is 1. At 4 the ink is visually lossless and the files are about half the size of 2.

    public ProRes4444(int w, int h)
    {
        (_w, _h, _mw, _mh) = (w, h, (w + 15) / 16, (h + 15) / 16); int n = w * h;
        _y = new float[n]; _u = new float[n]; _v = new float[n]; _a = new ushort[n]; Array.Fill(_y, 64); Array.Fill(_u, 512); Array.Fill(_v, 512);
        _sliceAt = new int[_mw * _mh];
        for (int y = 0; y < _mh; y++)
            for (int x = 0, m = 8; x < _mw; x += m) { while (_mw - x < m) m >>= 1; for (int i = 0; i < m; i++) _sliceAt[y * _mw + x + i] = _slices.Count; _slices.Add((x, y, m)); }
        _dirty = Enumerable.Repeat(true, _slices.Count).ToArray(); _cache = new byte[_slices.Count][];
    }

    // Colors arrive multiplied by alpha, 0 to 1. Stored as 10-bit Rec. 709 video levels.
    public void Set(int at, float r, float g, float b, float a)
    {
        float y = .2126f * r + .7152f * g + .0722f * b;
        _y[at] = 64 + 876 * y; _u[at] = 512 + 896 * (b - y) / 1.8556f; _v[at] = 512 + 896 * (r - y) / 1.5748f; _a[at] = (ushort)(Math.Clamp(a, 0, 1) * 65535 + .5f);
        _dirty[_sliceAt[at / _w / 16 * _mw + at % _w / 16]] = true;
    }

    public byte[] Frame()
    {
        Parallel.For(0, _slices.Count, i => { if (_dirty[i]) { _cache[i] = Slice(_slices[i]); _dirty[i] = false; } });
        int head = 20, pic = 8 + _slices.Count * 2 + _cache.Sum(c => c.Length), size = 8 + head + pic; var o = new byte[size]; var s = o.AsSpan();
        BinaryPrimitives.WriteInt32BigEndian(s, size); "icpf"u8.CopyTo(s[4..]); s = s[8..];
        BinaryPrimitives.WriteUInt16BigEndian(s, (ushort)head); s[3] = 1; "inkn"u8.CopyTo(s[4..]); BinaryPrimitives.WriteUInt16BigEndian(s[8..], (ushort)_w); BinaryPrimitives.WriteUInt16BigEndian(s[10..], (ushort)_h);
        s[12] = 0xC0; s[14] = 1; s[15] = 1; s[16] = 1; s[17] = 2; // 4:4:4, Rec. 709, 16-bit alpha
        s = s[head..]; s[0] = 0x40; BinaryPrimitives.WriteInt32BigEndian(s[1..], pic); BinaryPrimitives.WriteUInt16BigEndian(s[5..], (ushort)_slices.Count); s[7] = 3 << 4; s = s[8..];
        foreach (var c in _cache) { BinaryPrimitives.WriteUInt16BigEndian(s, (ushort)c.Length); s = s[2..]; }
        foreach (var c in _cache) { c.CopyTo(s); s = s[c.Length..]; }
        return o;
    }

    byte[] Slice((int X, int Y, int Mbs) p)
    {
        var b = new Bits(); b.Byte(8 << 3); b.Byte(Q); b.Byte(0); b.Byte(0); b.Byte(0); b.Byte(0); b.Byte(0); b.Byte(0);
        int n = Plane(b, _y, p, false); b.Size(2, n); n = Plane(b, _u, p, true); b.Size(4, n); n = Plane(b, _v, p, true); b.Size(6, n); Alpha(b, p);
        return b.Done();
    }

    static readonly (int X, int Y)[] Luma = [(0, 0), (8, 0), (0, 8), (8, 8)], Chroma = [(0, 0), (0, 8), (8, 0), (8, 8)];
    static readonly float[] Cos = Enumerable.Range(0, 64).Select(i => (float)((i / 8 == 0 ? Math.Sqrt(.125) : .5) * Math.Cos((2 * (i % 8) + 1) * (i / 8) * Math.PI / 16))).ToArray();
    static readonly byte[] Scan = [0, 1, 8, 9, 2, 3, 10, 11, 16, 17, 24, 25, 18, 19, 26, 27, 4, 5, 12, 20, 13, 6, 7, 14, 21, 28, 29, 22, 15, 23, 30, 31, 32, 33, 40, 48, 41, 34, 35, 42, 49, 56, 57, 50, 43, 36, 37, 44, 51, 58, 59, 52, 45, 38, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63];
    static readonly byte[] DcBook = [0x04, 0x28, 0x28, 0x4D, 0x4D, 0x70, 0x70], RunBook = [0x06, 0x06, 0x05, 0x05, 0x04, 0x29, 0x29, 0x29, 0x29, 0x28, 0x28, 0x28, 0x28, 0x28, 0x28, 0x4C], LevelBook = [0x04, 0x0A, 0x05, 0x06, 0x04, 0x28, 0x28, 0x28, 0x28, 0x4C];

    int Plane(Bits b, float[] src, (int X, int Y, int Mbs) p, bool chroma)
    {
        int start = b.Count, blocks = p.Mbs * 4; var q = new int[blocks * 64]; Span<float> px = stackalloc float[64], t = stackalloc float[64]; int k = 0;
        for (int m = 0; m < p.Mbs; m++)
            foreach (var (ox, oy) in chroma ? Chroma : Luma)
            {
                int bx = (p.X + m) * 16 + ox, by = p.Y * 16 + oy;
                for (int y = 0; y < 8; y++) { int row = Math.Min(by + y, _h - 1) * _w; for (int x = 0; x < 8; x++) px[y * 8 + x] = src[row + Math.Min(bx + x, _w - 1)] - 512; }
                for (int y = 0; y < 8; y++) for (int u = 0; u < 8; u++) { float v = 0; for (int x = 0; x < 8; x++) v += px[y * 8 + x] * Cos[u * 8 + x]; t[y * 8 + u] = v; }
                // Steps of Q, in units of one 10-bit level.
                for (int u = 0; u < 8; u++) for (int v = 0; v < 8; v++) { float s = 0; for (int y = 0; y < 8; y++) s += t[y * 8 + u] * Cos[v * 8 + y]; q[k + v * 8 + u] = (int)MathF.Round(s / Q); }
                k += 64;
            }

        int prev = q[0], sign = 0, book = 5; b.Code(0xB8, Fold(prev));
        for (int i = 64; i < q.Length; i += 64) { int d = q[i] - prev, ns = d >> 31, c = Fold((d ^ sign) - sign); b.Code(DcBook[book], c); book = Math.Min(c, 6); sign = ns; prev = q[i]; }
        int run = 0, pr = 4, pl = 2;
        for (int i = 1; i < 64; i++)
            for (int j = Scan[i]; j < q.Length; j += 64)
            {
                int v = q[j]; if (v == 0) { run++; continue; }
                int a = Math.Abs(v); b.Code(RunBook[pr], run); b.Code(LevelBook[pl], a - 1); b.Put(1, v < 0 ? 1u : 0); pr = Math.Min(run, 15); pl = Math.Min(a, 9); run = 0;
            }
        b.Align(); return b.Count - start;
    }

    static int Fold(int v) => v * 2 ^ v >> 31;

    void Alpha(Bits b, (int X, int Y, int Mbs) p)
    {
        int prev = 0xFFFF, run = -1;
        for (int y = 0; y < 16; y++)
        {
            int row = Math.Min(p.Y * 16 + y, _h - 1) * _w;
            for (int x = p.X * 16; x < (p.X + p.Mbs) * 16; x++)
            {
                int c = _a[row + Math.Min(x, _w - 1)];
                if (run >= 0 && c == prev) { run++; continue; }
                if (run >= 0) Run(run);
                int d = c - prev & 0xFFFF; if (d >= 0x10000 - 64) d -= 0x10000;
                if (d is 0 or < -64 or > 64) { b.Put(1, 1); b.Put(16, (uint)(d & 0xFFFF)); } else { b.Put(1, 0); b.Put(6, (uint)(Math.Abs(d) - 1)); b.Put(1, d < 0 ? 1u : 0); }
                prev = c; run = 0;
            }
        }
        Run(run); b.Align();
        void Run(int r) { if (r == 0) { b.Put(1, 1); return; } b.Put(1, 0); if (r < 16) b.Put(4, (uint)r); else b.Put(15, (uint)r); }
    }

    class Bits
    {
        byte[] _o = new byte[4096]; int _n, _left = 8; public int Count => _n;
        public void Byte(int v) { if (_n == _o.Length) Array.Resize(ref _o, _n * 2); _o[_n++] = (byte)v; }
        public void Put(int count, uint v)
        {
            while (count > 0)
            {
                if (_left == 8) Byte(0);
                int k = Math.Min(count, _left); uint part = v >> count - k & (1u << k) - 1; _o[_n - 1] |= (byte)(part << _left - k); _left -= k; count -= k; if (_left == 0) _left = 8;
            }
        }
        public void Align() => _left = 8;
        public void Size(int at, int v) { if (v > 65535) throw new InvalidOperationException("A slice of the picture is too detailed."); _o[at] = (byte)(v >> 8); _o[at + 1] = (byte)v; }
        public byte[] Done() => _o.AsSpan(0, _n).ToArray();

        // Small numbers use Rice codes, larger ones exponential Golomb. The codebook says where to switch.
        public void Code(int book, int v)
        {
            int sw = (book & 3) + 1, rice = book >> 5, exp = book >> 2 & 7;
            if (v >= sw << rice) { v -= (sw << rice) - (1 << exp); int e = System.Numerics.BitOperations.Log2((uint)v); Put(e - exp + sw, 0); Put(e + 1, (uint)v); }
            else { Put(v >> rice, 0); Put(1, 1); Put(rice, (uint)(v & (1 << rice) - 1)); }
        }
    }
}

// Wraps the frames in a QuickTime .mov file.
public sealed class MovWriter : IDisposable
{
    readonly FileStream _f; readonly int _w, _h, _rate, _scale; readonly List<int> _sizes = new(); readonly List<long> _at = new(); byte[]? _last; readonly long _data;

    public MovWriter(string file, int w, int h, int rate, int scale)
    {
        (_w, _h, _rate, _scale) = (w, h, rate, scale); _f = File.Create(file);
        _f.Write(Box("ftyp", "qt  "u8.ToArray(), I(0x200), "qt  "u8.ToArray())); _data = _f.Position; _f.Write(I(1)); _f.Write("mdat"u8); _f.Write(new byte[8]);
    }

    // A frame identical to the one before just points at it again, so holding the finished page costs nothing.
    public void Add(byte[] frame) { if (!ReferenceEquals(frame, _last)) { _at.Add(_f.Position); _f.Write(frame); _last = frame; } else _at.Add(_at[^1]); _sizes.Add(frame.Length); }

    public void Finish()
    {
        long end = _f.Position; var n = new byte[8]; BinaryPrimitives.WriteInt64BigEndian(n, end - _data); _f.Position = _data + 8; _f.Write(n); _f.Position = end;
        int count = _sizes.Count, dur = count * _scale; byte[] m = J(I(0x10000), I(0), I(0), I(0), I(0x10000), I(0), I(0), I(0), I(0x40000000));
        var entry = Box("ap4h", new byte[6], S(1), S(0), S(0), "inkn"u8.ToArray(), I(0), I(0x3FF), S(_w), S(_h), I(72 << 16), I(72 << 16), I(0), S(1), Name("Apple ProRes 4444"), S(32), S(-1),
            Box("fiel", [1, 0]), Box("colr", "nclc"u8.ToArray(), S(1), S(1), S(1)), Box("pasp", I(1), I(1)));
        var stbl = Box("stbl", Box("stsd", I(0), I(1), entry), Box("stts", I(0), I(1), I(count), I(_scale)), Box("stsc", I(0), I(1), I(1), I(1), I(1)),
            Box("stsz", J([I(0), I(0), I(count), .. _sizes.Select(I)])), Box("co64", J([I(0), I(count), .. _at.Select(L)])));
        // Graphics mode 0x102 marks the color as already multiplied by alpha, over black.
        var minf = Box("minf", Box("vmhd", I(1), S(0x102), S(0), S(0), S(0)), Box("hdlr", I(0), "dhlrurl "u8.ToArray(), new byte[12], [0]), Box("dinf", Box("dref", I(0), I(1), Box("url ", I(1)))), stbl);
        var mdia = Box("mdia", Box("mdhd", I(0), I(0), I(0), I(_rate), I(dur), S(0x7FFF), S(0)), Box("hdlr", I(0), "mhlrvide"u8.ToArray(), new byte[12], [0]), minf);
        var trak = Box("trak", Box("tkhd", I(0xF), I(0), I(0), I(1), I(0), I(dur), I(0), I(0), S(0), S(0), S(0), S(0), m, I(_w << 16), I(_h << 16)), mdia);
        _f.Write(Box("moov", Box("mvhd", I(0), I(0), I(0), I(_rate), I(dur), I(0x10000), S(0x100), new byte[10], m, new byte[24], I(2)), trak)); _f.Flush();
    }

    static byte[] Name(string s) { var b = new byte[32]; b[0] = (byte)s.Length; System.Text.Encoding.ASCII.GetBytes(s, b.AsSpan(1)); return b; }
    static byte[] I(int v) { var b = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, v); return b; }
    static byte[] L(long v) { var b = new byte[8]; BinaryPrimitives.WriteInt64BigEndian(b, v); return b; }
    static byte[] S(int v) => [(byte)(v >> 8), (byte)v];
    static byte[] J(params byte[][] p) => p.SelectMany(x => x).ToArray();
    static byte[] Box(string type, params byte[][] p) => J([I(8 + p.Sum(x => x.Length)), System.Text.Encoding.ASCII.GetBytes(type), .. p]);
    public void Dispose() => _f.Dispose();
}
