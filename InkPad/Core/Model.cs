using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InkPad.Core;

// Every page is a 1920 x 1080 sheet. All positions and pen widths are in those units.
public static class Sheet
{
    public const double W = 1920, H = 1080;

    public static readonly (string Name, string Hex)[] Inks =
    {
        ("White", "#fff3ea"), ("Coral", "#ff6b57"), ("Sky", "#5ccbff"),
        ("Yellow", "#ffd84d"), ("Green", "#7fe093"), ("Pink", "#ff9ad5"),
    };

    // "White" for a built-in ink, "Customb48cff" for any other color.
    public static string InkName(string hex)
    {
        foreach (var (name, h) in Inks) if (h == hex) return name;
        return "Custom" + hex[1..];
    }

    public static bool IsInk(string? hex) =>
        hex is { Length: 7 } && hex[0] == '#' && hex.Skip(1).All(Uri.IsHexDigit);

    static int _n;
    public static string NewId() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString("x") + Interlocked.Increment(ref _n).ToString("x") + Random.Shared.Next(4096).ToString("x");
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

// One recorded point: position, and milliseconds since the stroke began.
[JsonConverter(typeof(PtJson))]
public readonly record struct Pt(double X, double Y, int T = 0);

// Remembers what was typed, so a typed note can be reopened, edited and searched.
public record Note(string Text, double X, double Y, double Size);

// Pages and strokes never change once made. Editing makes new ones, which is what makes undo simple and safe.
public record Stroke
{
    public string Id { get; init; } = Sheet.NewId();
    public string Color { get; init; } = Sheet.Inks[0].Hex;
    public double Width { get; init; } = 9;
    public bool Marker { get; init; }           // highlighter: drawn see-through
    public bool Crisp { get; init; }            // a shape: keep its corners
    public long Time { get; init; }             // when the stroke began
    public double Duration { get; init; } = 60; // how long it took, in ms
    public string? Group { get; init; }         // strokes that are selected together
    public string? Word { get; init; }          // strokes that are erased together
    public Note? Note { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public double Loose { get; init; } // 1 while being drawn, easing to 0 when the pen lifts. Never saved.
    public double? Smooth { get; init; }        // smoothing strength. Empty means the usual amount.
    public Pt[] Points { get; init; } = [];

    [JsonIgnore] public bool Steady => Group != null || Crisp;

    public Stroke Moved(double dx, double dy) => Scaled(0, 0, 1, dx, dy);

    public Stroke Scaled(double ox, double oy, double f, double dx = 0, double dy = 0)
    {
        double Fx(double x) => Math.Round(ox + (x - ox) * f + dx, 1);
        double Fy(double y) => Math.Round(oy + (y - oy) * f + dy, 1);
        return this with
        {
            Width = Math.Round(Width * f, 2),
            Points = Points.Select(p => new Pt(Fx(p.X), Fy(p.Y), p.T)).ToArray(),
            Note = Note is null ? null : Note with { X = Fx(Note.X), Y = Fy(Note.Y), Size = Note.Size * f },
        };
    }
}

// A screenshot or pasted picture. The picture itself is a PNG in the Pictures folder.
public record PagePicture
{
    public string Id { get; init; } = Sheet.NewId();
    public string File { get; init; } = "";
    public double X { get; init; }
    public double Y { get; init; }
    public double W { get; init; }
    public double H { get; init; }
}

public enum Paper { Dots, Grid, Lines, Blank }

public record Page
{
    public string Id { get; init; } = Sheet.NewId();
    public string Name { get; init; } = "Untitled";
    public string Book { get; init; } = "My notes";
    public Paper Paper { get; init; }
    public long Made { get; init; } = Sheet.Now;
    public long Edited { get; init; } = Sheet.Now;
    public double Order { get; init; }
    public bool Pinned { get; init; }
    public long Trashed { get; init; }          // 0, or when it was moved to the trash
    public Stroke[] Strokes { get; init; } = [];
    public PagePicture[] Pictures { get; init; } = [];

    [JsonIgnore] public string TypedText => string.Join(" ", Strokes.Where(s => s.Note != null).Select(s => s.Note!.Text));

    public bool Matches(string q) => $"{Name} {Book} {TypedText}".Contains(q, StringComparison.OrdinalIgnoreCase);
}

// Points are saved as [x, y, t] to keep the files small.
public class PtJson : JsonConverter<Pt>
{
    public override Pt Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        if (r.TokenType != JsonTokenType.StartArray) throw new JsonException("A point must be a list.");
        Span<double> v = stackalloc double[3];
        int i = 0;
        while (r.Read() && r.TokenType != JsonTokenType.EndArray) { if (i < 3) v[i] = r.GetDouble(); i++; }
        if (i < 2) throw new JsonException("A point needs x and y.");
        return new Pt(v[0], v[1], (int)v[2]);
    }

    public override void Write(Utf8JsonWriter w, Pt p, JsonSerializerOptions o)
    {
        w.WriteStartArray(); w.WriteNumberValue(p.X); w.WriteNumberValue(p.Y); w.WriteNumberValue(p.T); w.WriteEndArray();
    }
}
