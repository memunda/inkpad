using System.IO.Compression;
using System.Buffers.Binary;

namespace InkPad.Core;

// One stroke turned into pixels: which ones it covers, how much, and the moment the pen reaches each.
public class InkPixels
{
    public required int[] At;        // pixel numbers, in the order the pen reaches them
    public required float[] Cover;   // 0 to 1
    public required float[] When;    // 0 to 1 through the stroke's own time
    public required float[] Thin;    // how much of the half-width a brush-like taper takes away here, in pixels
    public required float[] Ramp;    // how long the pen takes to cross that pixel, so its leading edge stays smooth

    // spread is how far past the ink's edge to look. The Fusion map uses it so thickness can still be changed there.
    // With it, Cover holds the distance inside the edge instead (negative outside).
    public static InkPixels Of(Stroke s, int w, int h, double thickness = 1, double spread = 0)
    {
        var c = Curve.Of(s); double k = w / Sheet.W, r = Math.Max(.6, s.Width * thickness * k / 2), reach = r + .5 + spread;
        var inside = new Dictionary<int, (float In, float Len)>();
        for (int i = 1; i < c.Flat.Length; i++)
        {
            double ax = c.Flat[i - 1].X * k, ay = c.Flat[i - 1].Y * k, bx = c.Flat[i].X * k, by = c.Flat[i].Y * k, dx = bx - ax, dy = by - ay, l = Math.Sqrt(dx * dx + dy * dy);
            if (l < 1e-9) { if (c.Flat.Length > 2) continue; l = 1e-9; }
            dx /= l; dy /= l; double from = c.Length[i - 1] * k;
            int x0 = Math.Max(0, (int)(Math.Min(ax, bx) - reach)), x1 = Math.Min(w - 1, (int)(Math.Max(ax, bx) + reach) + 1), y0 = Math.Max(0, (int)(Math.Min(ay, by) - reach)), y1 = Math.Min(h - 1, (int)(Math.Max(ay, by) + reach) + 1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    double px = x + .5 - ax, py = y + .5 - ay, u = px * dx + py * dy, v = Math.Abs(px * dy - py * dx), cu = Math.Clamp(u, 0, l), d = Math.Sqrt((u - cu) * (u - cu) + v * v);
                    if (d >= reach) continue;
                    float ins = (float)(r + .5 - d);
                    // The round tip gets to a pixel before the center of the line does.
                    float len = (float)(from + Math.Clamp(u - Math.Sqrt(Math.Max(0, Math.Max(r + .5, d) * Math.Max(r + .5, d) - v * v)), 0, l));
                    int at = y * w + x;
                    if (!inside.TryGetValue(at, out var o)) { inside[at] = (ins, len); continue; }
                    bool wasIn = o.In > 0, isIn = ins > 0;
                    inside[at] = (Math.Max(o.In, ins), wasIn == isIn ? wasIn || ins <= o.In ? Math.Min(o.Len, wasIn ? len : o.Len) : len : isIn ? len : o.Len);
                }
        }
        var list = inside.OrderBy(p => p.Value.Len).ToArray(); int n = list.Length; double total = Math.Max(1e-9, c.Total * k);
        var p = new InkPixels { At = new int[n], Cover = new float[n], When = new float[n], Ramp = new float[n], Thin = new float[n] };
        double run = Math.Max(1, Math.Min(60 * k, total * .4)); // how long the taper is
        for (int i = 0; i < n; i++)
        {
            var (ins, len) = list[i].Value; p.At[i] = list[i].Key; p.Cover[i] = spread > 0 ? ins - .5f : Math.Min(1, ins);
            double a = c.WhenAt(Math.Min(1, len / total)), b = c.WhenAt(Math.Min(1, (len + 1) / total));
            double near = Math.Min(1, Math.Min(len, total - len) / run); p.Thin[i] = (float)(r * (1 - near) * (1 - near));
            p.When[i] = (float)a; p.Ramp[i] = (float)Math.Max(1e-6, b - a);
        }
        return p;
    }
}

public class VideoOptions
{
    public int Width = 1920, Height = 1080;
    public int Rate = 60, Scale = 1;      // 60/1 is 60 fps, 60000/1001 is 59.94
    public double Seconds = 6, Hold = 3;  // writing time, then how long the finished page stays
    public bool Even; public double Thickness = 1; public string? OneColor;
}

// Renders the writing animation to a ProRes 4444 video with a see-through background.
public static class InkVideo
{
    public static void Save(string file, IReadOnlyList<Stroke> strokes, VideoOptions o, Action<double>? progress = null, CancellationToken stop = default)
    {
        int w = o.Width, h = o.Height; double fps = (double)o.Rate / o.Scale;
        var at = Timing.Of(strokes, o.Even).At; int writing = Math.Max(1, (int)Math.Round(o.Seconds * fps)), frames = writing + Math.Max(1, (int)Math.Round(o.Hold * fps));
        var done = new float[w * h * 4];  // finished strokes: red, green, blue, alpha, already multiplied by alpha
        var enc = new ProRes4444(w, h); int next = 0; InkPixels? now = null; var temp = file + ".part";
        try
        {
            using (var mov = new MovWriter(temp, w, h, o.Rate, o.Scale))
            {
                byte[] last = [];
                for (int f = 0; f < frames; f++)
                {
                    stop.ThrowIfCancellationRequested();
                    double t = Math.Min(1, (f + 1.0) / writing);
                    bool same = true;
                    while (next < strokes.Count)
                    {
                        var s = strokes[next]; var (a, d) = at[next]; double p = f + 1 >= writing ? 2 : (t - a) / d; if (p <= 0) break;
                        now ??= InkPixels.Of(s, w, h, o.Thickness); same = false;
                        var hex = o.OneColor ?? s.Color; float op = s.Marker ? .35f : 1, r = Convert.ToInt32(hex.Substring(1, 2), 16) / 255f, g = Convert.ToInt32(hex.Substring(3, 2), 16) / 255f, b = Convert.ToInt32(hex.Substring(5, 2), 16) / 255f;
                        for (int i = 0; i < now.At.Length; i++)
                        {
                            float c = p >= 1 ? 1 : Math.Clamp(((float)p - now.When[i]) / now.Ramp[i], 0, 1); if (c <= 0) break; // the pixels are in pen order
                            c *= now.Cover[i] * op; int q = now.At[i] * 4; float k = 1 - c;
                            enc.Set(now.At[i], done[q] * k + r * c, done[q + 1] * k + g * c, done[q + 2] * k + b * c, done[q + 3] * k + c);
                            if (p >= 1) { done[q] = done[q] * k + r * c; done[q + 1] = done[q + 1] * k + g * c; done[q + 2] = done[q + 2] * k + b * c; done[q + 3] = done[q + 3] * k + c; }
                        }
                        if (p < 1) break;
                        next++; now = null;
                    }
                    if (!same || last.Length == 0) last = enc.Frame();
                    mov.Add(last); progress?.Invoke((f + 1.0) / frames);
                }
                mov.Finish();
            }
            File.Move(temp, file, true);
        }
        catch { try { File.Delete(temp); } catch { } throw; }
    }
}

// The picture the Fusion nodes read. Strokes go into layers so that inside one layer no color crosses another. That way the
// whole layer can be colored in once and then shown bit by bit, however many colors it has. Most pages need one to three.
// Every panel is one ink in one layer: red says when the pen gets to a pixel, green how far the pixel is inside the
// ink's edge, blue how much thinner a brush-like taper makes the line there.
public static class InkMap
{
    public const double Range = 24; const int Most = 4;
    public record Plan(List<(bool Marker, string Hex)> Inks, List<(int Layer, int Ink)> Panels);

    // Panels run down, then across. One tall column could be more pixels high than a graphics card accepts.
    public static (int Across, int Down) Grid(int panels) => ((panels + 7) / 8, Math.Min(8, panels));

    // The last panel is three kinds of noise for the style controls: red bends lines (wobble), green eats at their edges
    // (roughness), blue is fine speckle (chalk). In whole steps, so the file stays small.
    static double Grain(int x, int y, int c) => Math.Round(255 * (c switch { 0 => .65 * Noise(x, y, 70, 1) + .35 * Noise(x, y, 33, 2), 1 => .6 * Noise(x, y, 9, 3) + .4 * Noise(x, y, 4, 4), _ => .55 * Noise(x, y, 2.6, 5) + .45 * Noise(x, y, 6, 6) })) / 255;
    static double Noise(int x, int y, double grid, uint seed)
    {
        double gx = x / grid, gy = y / grid; int ix = (int)gx, iy = (int)gy; double tx = gx - ix, ty = gy - iy; tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
        double At(int i, int j) { uint h = (uint)i * 374761393u + (uint)j * 668265263u + seed * 2246822519u; h = (h ^ h >> 13) * 1274126177u; return ((h ^ h >> 16) & 0xffff) / 65535.0; }
        double a = At(ix, iy), b = At(ix + 1, iy), d = At(ix, iy + 1), e = At(ix + 1, iy + 1); return a + (b - a) * tx + (d - a) * ty + (a - b - d + e) * tx * ty;
    }

    // Red runs from .9 (first) down to .1 (last), which leaves room either side for the reveal's soft edge.
    public static double Red(double when) => .9 - .8 * when;

    public static Plan Save(string file, IReadOnlyList<Stroke> strokes, bool even)
    {
        const int w = 1920, h = 1080, size = w * h; var at = Timing.Of(strokes, even).At;
        var inks = strokes.Select(s => (s.Marker, s.Color)).Distinct().OrderByDescending(k => k.Marker).ToList();
        var topLayer = new sbyte[size]; Array.Fill(topLayer, (sbyte)-1); var topInk = new byte[size];
        var deep = new SortedDictionary<(int Layer, int Ink), float[]>(); var thin = new Dictionary<(int Layer, int Ink), float[]>(); var layers = new List<(float[] When, float[] Deep)>();
        // Highlighter lies under everything, whenever it was drawn.
        foreach (int i in Enumerable.Range(0, strokes.Count).OrderByDescending(i => strokes[i].Marker))
        {
            var s = strokes[i]; int ink = inks.IndexOf((s.Marker, s.Color)), layer = 0; var p = InkPixels.Of(s, w, h, 1, Range);
            for (int j = 0; j < p.At.Length; j++) if (p.Cover[j] > -.5f && topLayer[p.At[j]] is >= 0 and var t) layer = Math.Max(layer, topInk[p.At[j]] == ink ? t : t + 1);
            layer = Math.Min(layer, Most - 1);
            while (layers.Count <= layer) { var a = new float[size]; Array.Fill(a, 1); var b = new float[size]; Array.Fill(b, -99); layers.Add((a, b)); }
            if (!deep.TryGetValue((layer, ink), out var mine)) { mine = new float[size]; Array.Fill(mine, -99); deep[(layer, ink)] = mine; thin[(layer, ink)] = new float[size]; }
            var slim = thin[(layer, ink)];
            var (when, all) = layers[layer];
            for (int j = 0; j < p.At.Length; j++)
            {
                int q = p.At[j]; float t = (float)(at[i].Start + at[i].Length * p.When[j]), d = p.Cover[j], o = all[q];
                if (o < -.5f ? d > o : d > -.5f && t < when[q]) when[q] = t;
                if (d > o) all[q] = d; if (d > mine[q]) { mine[q] = d; slim[q] = p.Thin[j]; }
                if (d > -.5f) { topLayer[q] = (sbyte)layer; topInk[q] = (byte)ink; }
            }
        }
        var panels = deep.Keys.ToList(); var pages = panels.Select(k => (layers[k.Layer].When, Deep: deep[k], Thin: thin[k])).ToArray();
        var (across, down) = Grid(panels.Count + 1);
        Png16.Save(file, w * across, h * down, (i, c) =>
        {
            int x = i % (w * across), y = i / (w * across), panel = x / w * down + y / h, q = y % h * w + x % w; if (panel > pages.Length) return 0; if (panel == pages.Length) return Grain(q % w, q / w, c);
            var (when, d, less) = pages[panel]; return c switch { 0 => Red(when[q]), 1 => .5 + Math.Clamp(d[q], -Range, Range) / (2 * Range), _ => less[q] / 16 };
        });
        return new(inks, panels);
    }
}

// A minimal 16-bit PNG writer. Eight bits would only give 256 moments in the animation.
static class Png16
{
    public static void Save(string file, int w, int h, Func<int, int, double> value)
    {
        using var f = File.Create(file); f.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var head = new byte[13]; BinaryPrimitives.WriteInt32BigEndian(head, w); BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), h); head[8] = 16; head[9] = 2; Chunk(f, "IHDR", head);
        using var m = new MemoryStream();
        using (var z = new ZLibStream(m, CompressionLevel.Fastest, true))
        {
            var row = new byte[1 + w * 6]; var before = new byte[row.Length]; var o = new byte[row.Length];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++) for (int c = 0; c < 3; c++) BinaryPrimitives.WriteUInt16BigEndian(row.AsSpan(1 + x * 6 + c * 2), (ushort)Math.Round(Math.Clamp(value(y * w + x, c), 0, 1) * 65535));
                o[0] = 2; for (int i = 1; i < row.Length; i++) o[i] = (byte)(row[i] - before[i]); // store the change from the row above
                z.Write(o); (row, before) = (before, row);
            }
        }
        Chunk(f, "IDAT", m.ToArray()); Chunk(f, "IEND", []);
    }

    static void Chunk(Stream f, string type, byte[] data)
    {
        Span<byte> n = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(n, data.Length); f.Write(n);
        var t = System.Text.Encoding.ASCII.GetBytes(type); f.Write(t); f.Write(data);
        uint c = 0xFFFFFFFF; foreach (var b in t) c = Table[(c ^ b) & 255] ^ (c >> 8); foreach (var b in data) c = Table[(c ^ b) & 255] ^ (c >> 8);
        BinaryPrimitives.WriteUInt32BigEndian(n, ~c); f.Write(n);
    }
    static readonly uint[] Table = Enumerable.Range(0, 256).Select(i => { uint c = (uint)i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; }).ToArray();
}
