using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace InkPad.Core;

// A point on a smooth curve, with handles measured from the point.
public record struct Node(double X, double Y, double Lx, double Ly, double Rx, double Ry);

// A stroke's raw points turned into a few smooth curve points. The screen, OBS, SVG and Fusion all use these.
public class Curve
{
    public required Node[] Nodes;
    public required (double X, double Y)[] Flat; // the same curve as short straight pieces
    public required double[] Length;             // distance along the curve at each flat point
    public double Total => Length[^1];

    static readonly ConditionalWeakTable<Stroke, Curve> Cache = new();
    public static Curve Of(Stroke s) => Cache.GetValue(s, Fit);

    static double Dist((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    public const double UsualSmooth = 11;
    (double When, double Along)[] _pace = [(0, 0), (1, 1)]; // how the pen really moved along the line: time against distance, both 0 to 1

    // Hand-drawn strokes are smoothed by averaging along the line, evenly in both directions. A point further than the
    // smoothing reach behind the pen never changes again, and the line always ends exactly at the pen. That is what lets
    // the stroke on screen and the finished one be the same shape, so nothing jumps while drawing or on letting go.
    // Fast sweeps are smoothed further than slow, careful writing, so small letters keep their shape.
    static List<(double X, double Y)> Smooth(List<Pt> raw, double reach)
    {
        const double step = 2; const int around = 4; int m = raw.Count;
        var along = new double[m]; for (int i = 1; i < m; i++) along[i] = along[i - 1] + Dist((raw[i - 1].X, raw[i - 1].Y), (raw[i].X, raw[i].Y));
        double SizeAt(int i) { int a = Math.Max(0, i - around), b = Math.Min(m - 1, i + around), ms = raw[b].T - raw[a].T; return reach * (ms <= 0 ? 1 : Math.Clamp((along[b] - along[a]) / ms / .6, .35, 1.6)); }
        var e = new List<(double X, double Y)>(); var size = new List<double>(); int at = 1; double s0 = SizeAt(0), s1 = SizeAt(1);
        for (double d = 0; d < along[^1]; d += step)
        {
            while (at < m - 1 && along[at] < d) { at++; s0 = s1; s1 = SizeAt(at); }
            double t = Math.Clamp((d - along[at - 1]) / Math.Max(1e-9, along[at] - along[at - 1]), 0, 1);
            e.Add((raw[at - 1].X + (raw[at].X - raw[at - 1].X) * t, raw[at - 1].Y + (raw[at].Y - raw[at - 1].Y) * t)); size.Add(s0 + (s1 - s0) * t);
        }
        var end = (raw[^1].X, raw[^1].Y); if (Dist(e[^1], end) > .01) { e.Add(end); size.Add(s1); }
        // Averaging alone shrinks loops. Averaging the result again shows how much was lost, and that is put back.
        var once = Average(e, size, step); var twice = Average(once, size, step);
        for (int i = 0; i < once.Count; i++) once[i] = (2 * once[i].X - twice[i].X, 2 * once[i].Y - twice[i].Y);
        return once;
    }

    static List<(double X, double Y)> Average(List<(double X, double Y)> e, List<double> size, double step)
    {
        var o = new List<(double X, double Y)>(e.Count);
        for (int i = 0; i < e.Count; i++)
        {
            // Near the ends the average narrows, so the first and last points stay put.
            int far = Math.Max(1, (int)Math.Ceiling(size[i] * 2.5 / step)), n = Math.Min(far, Math.Min(i, e.Count - 1 - i)); if (n == 0) { o.Add(e[i]); continue; }
            double sigma = Math.Max(.6, size[i] / step * n / far), sx = e[i].X, sy = e[i].Y, w = 1;
            for (int k = 1; k <= n; k++) { double g = Math.Exp(-k * k / (2 * sigma * sigma)); sx += (e[i - k].X + e[i + k].X) * g; sy += (e[i - k].Y + e[i + k].Y) * g; w += 2 * g; }
            o.Add((sx / w, sy / w));
        }
        return o;
    }

    static Curve Fit(Stroke s)
    {
        var raw = new List<Pt>(); foreach (var q in s.Points) if (raw.Count == 0 || Dist((raw[^1].X, raw[^1].Y), (q.X, q.Y)) > .4) raw.Add(q);
        var p = raw.Select(q => ((double X, double Y))(q.X, q.Y)).ToList();
        if (p.Count == 0) p.Add((0, 0));
        double reach = s.Steady ? 0 : s.Smooth ?? UsualSmooth;
        if (reach > 0 && p.Count > 2) p = Smooth(raw, reach);
        if (p.Count < 2) p.Add((p[0].X + .8, p[0].Y));
        p = s.Steady ? Simplify(p, .5) : Thin(p, .08);

        var n = new Node[p.Count];
        for (int i = 0; i < p.Count; i++)
        {
            n[i] = new Node(p[i].X, p[i].Y, 0, 0, 0, 0);
            if (i == 0 || i == p.Count - 1) continue;
            var (a, q, b) = (p[i - 1], p[i], p[i + 1]);
            double la = Dist(a, q), lb = Dist(q, b);
            double cos = ((q.X - a.X) * (b.X - q.X) + (q.Y - a.Y) * (b.Y - q.Y)) / (la * lb);
            if (!(cos > .35)) continue; // a sharp turn stays a corner
            // The direction leans toward the shorter side, which knows the bend better.
            double tx = (q.X - a.X) / la * lb + (b.X - q.X) / lb * la, ty = (q.Y - a.Y) / la * lb + (b.Y - q.Y) / lb * la, t = Math.Sqrt(tx * tx + ty * ty);
            tx /= t; ty /= t;
            n[i] = new Node(q.X, q.Y, -tx * la / 3, -ty * la / 3, tx * lb / 3, ty * lb / 3);
        }

        var flat = new List<(double X, double Y)> { (n[0].X, n[0].Y) };
        var len = new List<double> { 0 };
        for (int i = 1; i < n.Length; i++)
        {
            var (a, b) = (n[i - 1], n[i]);
            int k = Math.Clamp((int)Math.Ceiling(Dist((a.X, a.Y), (b.X, b.Y)) / 5), 1, 24);
            for (int j = 1; j <= k; j++)
            {
                double t = (double)j / k, u = 1 - t, c0 = u * u * u, c1 = 3 * u * u * t, c2 = 3 * u * t * t, c3 = t * t * t;
                var q = (c0 * a.X + c1 * (a.X + a.Rx) + c2 * (b.X + b.Lx) + c3 * b.X, c0 * a.Y + c1 * (a.Y + a.Ry) + c2 * (b.Y + b.Ly) + c3 * b.Y);
                len.Add(len[^1] + Dist(flat[^1], q)); flat.Add(q);
            }
        }
        return new Curve { Nodes = n, Flat = flat.ToArray(), Length = len.ToArray(), _pace = PaceOf(s) };
    }

    // Keeps the hand's own rhythm, evened out a little so a pause mid-stroke doesn't stall the animation.
    static (double, double)[] PaceOf(Stroke s)
    {
        var p = s.Points; if (s.Steady || p.Length < 6 || p[^1].T <= p[0].T) return [(0, 0), (1, 1)];
        double total = 0; for (int i = 1; i < p.Length; i++) total += Dist((p[i - 1].X, p[i - 1].Y), (p[i].X, p[i].Y)); if (total < 1) return [(0, 0), (1, 1)];
        const int n = 24; var o = new (double, double)[n + 1]; double along = 0; int at = 1, span = p[^1].T - p[0].T;
        for (int i = 0; i <= n; i++)
        {
            double t = p[0].T + span * i / (double)n;
            while (at < p.Length - 1 && p[at].T < t) { along += Dist((p[at - 1].X, p[at - 1].Y), (p[at].X, p[at].Y)); at++; }
            double gap = p[at].T - p[at - 1].T, part = gap <= 0 ? 1 : Math.Clamp((t - p[at - 1].T) / gap, 0, 1), here = (along + part * Dist((p[at - 1].X, p[at - 1].Y), (p[at].X, p[at].Y))) / total;
            o[i] = (i / (double)n, i == 0 ? 0 : i == n ? 1 : Math.Max(o[i - 1].Item2, .4 * i / n + .6 * Math.Clamp(here, 0, 1)));
        }
        return o;
    }

    // Between "how far through its time" and "how far along its line". Each undoes the other.
    public double AlongAt(double when) => Look(when, x => x.When, x => x.Along);
    public double WhenAt(double along) => Look(along, x => x.Along, x => x.When);
    double Look(double v, Func<(double When, double Along), double> from, Func<(double When, double Along), double> to)
    {
        if (v <= 0) return 0; if (v >= 1) return 1; int i = 1; while (i < _pace.Length - 1 && from(_pace[i]) < v) i++;
        double a = from(_pace[i - 1]), b = from(_pace[i]), t = b > a ? Math.Clamp((v - a) / (b - a), 0, 1) : 1; return to(_pace[i - 1]) + (to(_pace[i]) - to(_pace[i - 1])) * t;
    }

    // Drops points that barely change the line, working only forward from the start. What it keeps never depends on ink that
    // comes later, so the line behind the pen is final. Simplify below looks at the whole stroke, which made it shimmer.
    static List<(double X, double Y)> Thin(List<(double X, double Y)> p, double e)
    {
        var o = new List<(double X, double Y)> { p[0] }; int a = 0;
        while (a < p.Count - 1)
        {
            int b = a + 1;
            while (b + 1 < p.Count && b + 1 - a <= 8) { bool fits = true; for (int i = a + 1; i <= b && fits; i++) fits = ToSegment(p[i], p[a], p[b + 1]) <= e; if (!fits) break; b++; }
            o.Add(p[b]); a = b;
        }
        return o;
    }

    // Drops points that barely change the line (Ramer-Douglas-Peucker).
    static List<(double X, double Y)> Simplify(List<(double X, double Y)> p, double e)
    {
        var keep = new bool[p.Count]; keep[0] = keep[^1] = true;
        var todo = new Stack<(int, int)>(); todo.Push((0, p.Count - 1));
        while (todo.Count > 0)
        {
            var (a, b) = todo.Pop(); double m = 0; int k = -1;
            for (int i = a + 1; i < b; i++) { double d = ToSegment(p[i], p[a], p[b]); if (d > m) { m = d; k = i; } }
            if (m > e) { keep[k] = true; todo.Push((a, k)); todo.Push((k, b)); }
        }
        return p.Where((_, i) => keep[i]).ToList();
    }

    static double ToSegment((double X, double Y) q, (double X, double Y) a, (double X, double Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l = dx * dx + dy * dy;
        double t = l > 0 ? Math.Clamp(((q.X - a.X) * dx + (q.Y - a.Y) * dy) / l, 0, 1) : 0;
        return Dist(q, (a.X + t * dx, a.Y + t * dy));
    }

    public bool Touches(double x, double y, double reach)
    {
        for (int i = 1; i < Flat.Length; i++) if (ToSegment((x, y), Flat[i - 1], Flat[i]) < reach) return true;
        return false;
    }

    public string PathData()
    {
        static string R(double v) => Math.Round(v, 1).ToString(CultureInfo.InvariantCulture);
        var sb = new StringBuilder($"M{R(Nodes[0].X)} {R(Nodes[0].Y)}");
        for (int i = 1; i < Nodes.Length; i++)
        {
            var (a, b) = (Nodes[i - 1], Nodes[i]);
            sb.Append($"C{R(a.X + a.Rx)} {R(a.Y + a.Ry)} {R(b.X + b.Lx)} {R(b.Y + b.Ly)} {R(b.X)} {R(b.Y)}");
        }
        return sb.ToString();
    }

    public static (double X, double Y, double W, double H) Bounds(IEnumerable<Stroke> strokes)
    {
        double a = 1e9, b = 1e9, c = -1e9, d = -1e9;
        foreach (var s in strokes) foreach (var p in s.Points) { a = Math.Min(a, p.X); b = Math.Min(b, p.Y); c = Math.Max(c, p.X); d = Math.Max(d, p.Y); }
        return (a, b, c - a, d - b);
    }
}

public static class Timing
{
    // Start and length of every stroke, as fractions of the whole animation. Long pauses shrink to a quarter second.
    public static (double Ms, (double Start, double Length)[] At) Of(IReadOnlyList<Stroke> list, bool even)
    {
        var o = new (double, double)[list.Count]; double t = 0;
        for (int i = 0; i < list.Count; i++)
        {
            var s = list[i];
            if (i > 0) { var a = list[i - 1]; t += even || s.Steady || a.Steady ? 40 : Math.Clamp(s.Time - (a.Time + a.Duration), 30, 250); }
            double d = even || s.Steady ? Math.Max(25, Curve.Of(s).Total * 1.1) : Math.Max(40, s.Duration);
            o[i] = (t, d); t += d;
        }
        if (t <= 0) t = 1;
        return (t, o.Select(x => (x.Item1 / t, x.Item2 / t)).ToArray());
    }
}
