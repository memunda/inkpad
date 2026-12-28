using System.Text.Json;

namespace InkPad.Core;

// Turns typed text and dragged shapes into pen strokes.
// Lettering: EMS Elfin, a single-line font by Sheldon B. Michaels, SVG conversion by Windell H. Oskay, SIL Open Font License.
public static class Make
{
    static readonly Lazy<Dictionary<char, (double Advance, double[][] Lines)>> Font = new(() =>
    {
        using var s = typeof(Make).Assembly.GetManifestResourceStream("lettering.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(s)!.ToDictionary(k => k.Key[0], k =>
        {
            var parts = k.Value.Split('|');
            return (double.Parse(parts[0]), parts.Skip(1).Select(l => l.Split(' ').Select(double.Parse).ToArray()).ToArray());
        });
    });

    // The font covers plain keyboard characters, so curly quotes and long dashes become simple ones.
    public static string Plain(string t) => t.Replace("\r", "").Replace("\t", "  ").Replace('\u2018', '\'').Replace('\u2019', '\'')
        .Replace('\u201c', '"').Replace('\u201d', '"').Replace('\u2013', '-').Replace('\u2014', '-').Replace("\u2026", "...").TrimEnd();

    public static Stroke[] Text(string text, double x, double y, double size, string color, double width)
    {
        double k = size / 1000; var group = Sheet.NewId(); var o = new List<Stroke>(); long t = Sheet.Now; int word = 0, row = 0;
        foreach (var line in text.Split('\n'))
        {
            double px = x, by = y + size * .8 + row++ * size * 1.15;
            foreach (var ch in line)
            {
                if (ch == ' ') word++;
                if (!Font.Value.TryGetValue(ch, out var g)) g = Font.Value['?'];
                foreach (var l in g.Lines)
                {
                    var p = new Pt[l.Length / 2];
                    for (int i = 0; i < p.Length; i++) p[i] = new Pt(Math.Round(px + l[i * 2] * k, 1), Math.Round(by - l[i * 2 + 1] * k, 1));
                    o.Add(new Stroke { Color = color, Width = width, Time = t, Duration = 60, Group = group, Word = group + word, Points = p });
                    t += 70;
                }
                px += g.Advance * k;
            }
            word++;
        }
        if (o.Count > 0) o[0] = o[0] with { Note = new Note(text, x, y, size) };
        return o.ToArray();
    }

    public enum Shape { Line, Arrow, Box, Oval }

    public static Pt[][] Lines(Shape kind, double x0, double y0, double x, double y, bool straight, double pen)
    {
        double dx = x - x0, dy = y - y0;
        if (straight)
        {
            if (kind is Shape.Box or Shape.Oval)
            {
                double m = Math.Max(Math.Abs(dx), Math.Abs(dy)); dx = dx < 0 ? -m : m; dy = dy < 0 ? -m : m;
            }
            else
            {
                double l = Math.Sqrt(dx * dx + dy * dy), n = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 12)) * Math.PI / 12;
                dx = l * Math.Cos(n); dy = l * Math.Sin(n);
            }
            x = x0 + dx; y = y0 + dy;
        }
        static Pt P(double a, double b) => new(Math.Round(a, 1), Math.Round(b, 1));
        switch (kind)
        {
            case Shape.Line: return [[P(x0, y0), P(x, y)]];
            case Shape.Box: return [[P(x0, y0), P(x, y0), P(x, y), P(x0, y), P(x0, y0)]];
            case Shape.Oval:
                return [Enumerable.Range(0, 49).Select(i => { double t = i / 48.0 * 2 * Math.PI - Math.PI / 2; return P(x0 + dx / 2 + Math.Cos(t) * dx / 2, y0 + dy / 2 + Math.Sin(t) * dy / 2); }).ToArray()];
            default:
                double a = Math.Atan2(dy, dx), h = Math.Min(Math.Sqrt(dx * dx + dy * dy) * .45, 26 + pen * 2.6);
                return [[P(x0, y0), P(x, y)], [P(x - h * Math.Cos(a - .5), y - h * Math.Sin(a - .5)), P(x, y), P(x - h * Math.Cos(a + .5), y - h * Math.Sin(a + .5))]];
        }
    }
}
