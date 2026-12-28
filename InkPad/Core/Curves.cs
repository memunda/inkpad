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

    // Mouse strokes carry two kinds of roughness: stair steps from whole screen pixels, and slow wobble from the hand.
    // Averaging far along the line removes both, but would also round off corners and small letters. So the line is averaged
    // at several distances, and each part of it uses the furthest one that moves it no more than a set tolerance.
    // Long sweeps come out clean, while corners and small loops keep their shape.
    // Everything here looks only a limited distance ahead, so ink well behind the pen never changes again.
    static readonly double[] Reaches = [5, 9, 15, 24, 38];
    static List<(double X, double Y)> Smooth(List<(double X, double Y)> raw, double strength, bool calm)
    {
        double part = Math.Clamp(strength / UsualSmooth, .25, 1.6), step = Math.Min(2, 2 * part), room = Math.Max(.6, .28 * strength);
        // A fast stroke has its points far apart, so the gaps are bent to follow the points around them. Straight gaps would
        // leave flat spots that averaging near the pen is too short to hide.
        var fine = new List<(double X, double Y)> { raw[0] };
        for (int i = 1; i < raw.Count; i++)
        {
            var (a, b) = (raw[i - 1], raw[i]); double l = Dist(a, b);
            if (l > 3)
            {
                var (ta, tb) = (Heading(raw, i - 1), Heading(raw, i)); int k = Math.Min(64, (int)Math.Ceiling(l / 2));
                for (int m = 1; m < k; m++)
                {
                    double t = (double)m / k, t2 = t * t, t3 = t2 * t, h0 = 2 * t3 - 3 * t2 + 1, h1 = (t3 - 2 * t2 + t) * l, h2 = 3 * t2 - 2 * t3, h3 = (t3 - t2) * l;
                    fine.Add((h0 * a.X + h1 * ta.X + h2 * b.X + h3 * tb.X, h0 * a.Y + h1 * ta.Y + h2 * b.Y + h3 * tb.Y));
                }
            }
            fine.Add(b);
        }
        raw = fine;
        var e = new List<(double X, double Y)> { raw[0] }; double carry = 0;
        for (int i = 1; i < raw.Count; i++)
        {
            double l = Dist(raw[i - 1], raw[i]), at = step - carry; if (l < 1e-9) continue;
            while (at <= l) { double t = at / l; e.Add((raw[i - 1].X + (raw[i].X - raw[i - 1].X) * t, raw[i - 1].Y + (raw[i].Y - raw[i - 1].Y) * t)); at += step; }
            carry = l - (at - step);
        }
        if (Dist(e[^1], raw[^1]) > .01) e.Add(raw[^1]);

        var line = e.ToArray(); int n = line.Length; var at0 = Averaged(line, Reaches[0] * part / step, calm); var sets = new List<(double X, double Y)[]> { at0 };
        var level = new double[n]; var open = new double[n]; Array.Fill(open, 1);
        for (int k = 1; k < Reaches.Length; k++)
        {
            var a = Averaged(line, Reaches[k] * part / step, calm); sets.Add(a);
            for (int i = 0; i < n; i++) { open[i] *= Math.Clamp((1.3 * room - Dist(a[i], at0[i])) / (.6 * room), 0, 1); level[i] += open[i]; }
        }
        // Neighbouring parts have to agree on a distance, or the change between them would show as a bump.
        const int near = 8; var low = new double[n];
        for (int i = 0; i < n; i++) { double m = 9; for (int k = Math.Max(0, i - near); k <= Math.Min(n - 1, i + near); k++) m = Math.Min(m, level[k]); low[i] = m; }
        var o = new List<(double X, double Y)>(n);
        for (int i = 0; i < n; i++)
        {
            double v = 0, w = 0; for (int k = Math.Max(0, i - 2 * near); k <= Math.Min(n - 1, i + 2 * near); k++) { double g = 1 + Math.Cos(Math.PI * (k - i) / (2 * near + 1)); v += low[k] * g; w += g; }
            v /= w; int q = Math.Min(sets.Count - 2, (int)v); double t = v - q; var (a, b) = (sets[q][i], sets[q + 1][i]);
            o.Add((a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
        }
        return o;
    }

    // Averaging alone shrinks loops. Averaging the result again shows how much was lost, and that is put back.
    static (double X, double Y)[] Averaged((double X, double Y)[] e, double sigma, bool calm)
    {
        var once = Average(e, sigma, calm); var o = Average(once, sigma, calm);
        for (int i = 0; i < o.Length; i++) o[i] = (2 * once[i].X - o[i].X, 2 * once[i].Y - o[i].Y);
        return o;
    }

    // Which way the line runs through a point: the direction through its neighbours, leaning toward the closer one. At a sharp
    // turn, and at the ends, there's no single direction, so that side stays straight.
    static (double X, double Y) Heading(List<(double X, double Y)> p, int i)
    {
        if (i == 0 || i == p.Count - 1)
        {
            // The end bends as much as the gap before it did, so a circle keeps turning right up to the pen.
            int k = i == 0 ? 1 : i - 1; var (u, v) = i == 0 ? (p[0], p[1]) : (p[k], p[i]); double l = Dist(u, v); if (l < 1e-9) return default; var d = ((v.X - u.X) / l, (v.Y - u.Y) / l);
            if (p.Count < 3) return d; var h = Heading(p, k); double dot = d.Item1 * h.X + d.Item2 * h.Y; if (dot < .5) return d; var o = (X: 2 * dot * d.Item1 - h.X, Y: 2 * dot * d.Item2 - h.Y); return o;
        }
        var (a, q, b) = (p[i - 1], p[i], p[i + 1]); double la = Dist(a, q), lb = Dist(q, b); if (la < 1e-9 || lb < 1e-9) return default;
        double ax = (q.X - a.X) / la, ay = (q.Y - a.Y) / la, bx = (b.X - q.X) / lb, by = (b.Y - q.Y) / lb; if (ax * bx + ay * by < .35) return default;
        double x = ax * lb + bx * la, y = ay * lb + by * la, n = Math.Sqrt(x * x + y * y); return (x / n, y / n);
    }

    const int Tip = 5; // smallest reach at the pen
    static double[] Weights(double sigma, int n) { var g = new double[n + 1]; for (int k = 0; k <= n; k++) g[k] = Math.Exp(-k * k / (2 * sigma * sigma)); return g; }

    static (double X, double Y)[] Average((double X, double Y)[] e, double sigma, bool calm)
    {
        // Past each end the line is continued by turning it half around that end. The first and last points then stay exactly
        // where the pen was, and the line still runs into them smoothly instead of ending in a little hook.
        int n = e.Length, far = Math.Clamp((int)Math.Ceiling(sigma * 2.5), 1, n - 1); sigma = Math.Min(sigma, Math.Max(.6, far / 2.5));
        var ext = new (double X, double Y)[n + 2 * far]; Array.Copy(e, 0, ext, far, n);
        for (int k = 1; k <= far; k++) { ext[far - k] = (2 * e[0].X - e[k].X, 2 * e[0].Y - e[k].Y); ext[far + n - 1 + k] = (2 * e[^1].X - e[n - 1 - k].X, 2 * e[^1].Y - e[n - 1 - k].Y); }
        var g = new double[far + 1]; double all = 1; for (int k = 1; k <= far; k++) all += 2 * (g[k] = Math.Exp(-k * k / (2 * sigma * sigma)));
        var o = new (double X, double Y)[n];
        for (int i = 0; i < n; i++)
        {
            int c = i + far, reach = far; double sx = ext[c].X, sy = ext[c].Y, sum = all; var h = g;
            // While drawing, the reach shrinks close behind the pen, so ink there settles gently instead of swinging as the pen turns.
            int left = calm ? Math.Max(Tip, n - 1 - i) : far; if (left < far) { reach = left; h = Weights(sigma * reach / far, reach); sum = 1; for (int k = 1; k <= reach; k++) sum += 2 * h[k]; }
            for (int k = 1; k <= reach; k++) { sx += (ext[c - k].X + ext[c + k].X) * h[k]; sy += (ext[c - k].Y + ext[c + k].Y) * h[k]; }
            o[i] = (sx / sum, sy / sum);
        }
        return o;
    }

    static Curve Fit(Stroke s)
    {
        var raw = new List<Pt>(); foreach (var q in s.Points) if (raw.Count == 0 || Dist((raw[^1].X, raw[^1].Y), (q.X, q.Y)) > .4) raw.Add(q);
        var p = raw.Select(q => ((double X, double Y))(q.X, q.Y)).ToList();
        if (p.Count == 0) p.Add((0, 0));
        if (!s.Steady && p.Count > 2)
        {
            // Both versions have the same number of points, so the stroke can ease from one to the other when the pen lifts.
            var given = p; double strength = s.Smooth ?? UsualSmooth, loose = s.Loose; p = Smooth(given, strength, loose >= 1);
            if (loose is > 0 and < 1) { var live = Smooth(given, strength, true); for (int i = 0; i < p.Count; i++) p[i] = (p[i].X + (live[i].X - p[i].X) * loose, p[i].Y + (live[i].Y - p[i].Y) * loose); }
        }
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
