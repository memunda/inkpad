using System.Text.Json;
using System.Text.Json.Serialization;

namespace InkPad.Core;

// The notes folder on disk. Each notebook is a folder, each page is one JSON file in it, and pictures are plain PNGs.
//   InkPad/My notes/18f3...json      InkPad/Pictures/18f4...png
public class Library
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault, Converters = { new JsonStringEnumConverter() },
    };

    public string Root { get; }
    public string Pictures => Path.Combine(Root, "Pictures");
    public string Obs => Path.Combine(Root, "OBS");
    public string Exports => Path.Combine(Root, "Exports");
    public List<string> Problems { get; } = new();
    readonly Dictionary<string, (Page Page, string File)> _saved = new();
    readonly object _lock = new();

    public Library(string root) { Root = root; Directory.CreateDirectory(Pictures); }

    static readonly string[] Reserved = ["Pictures", "OBS", "Exports"];

    static string FolderFor(string book)
    {
        var s = string.Concat(book.Select(c => Path.GetInvalidFileNameChars().Contains(c) || "<>:\"/\\|?*".Contains(c) || c < 32 ? '_' : c)).Trim(' ', '.');
        if (s.Length == 0 || Reserved.Contains(s, StringComparer.OrdinalIgnoreCase) || System.Text.RegularExpressions.Regex.IsMatch(s, @"^(con|prn|aux|nul|com\d|lpt\d)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) s = "_" + s;
        return s;
    }

    public Page[] Load()
    {
        var o = new List<Page>();
        foreach (var dir in Directory.GetDirectories(Root))
        {
            if (Reserved.Contains(Path.GetFileName(dir), StringComparer.OrdinalIgnoreCase)) continue;
            foreach (var file in Directory.GetFiles(dir, "*.json"))
                try
                {
                    var p = JsonSerializer.Deserialize<Page>(File.ReadAllText(file), Json) ?? throw new JsonException("The file is empty.");
                    if (string.IsNullOrEmpty(p.Id) || _saved.ContainsKey(p.Id)) p = p with { Id = Sheet.NewId() };
                    p = p with { Strokes = (p.Strokes ?? []).Where(s => s is { Points.Length: > 0, Width: > 0 } && Sheet.IsInk(s.Color)).ToArray(), Pictures = p.Pictures ?? [] };
                    _saved[p.Id] = (p, file); o.Add(p);
                }
                // A page that can't be read is left exactly where it is, never overwritten or deleted.
                catch (Exception e) { Problems.Add($"{file}: {e.Message}"); }
        }
        return o.OrderBy(p => p.Order).ToArray();
    }

    // Writes only the pages that changed. Each file is written in full beside the old one, then swapped in,
    // so a crash halfway never leaves a broken page.
    public void Save(IReadOnlyList<Page> pages)
    {
        lock (_lock)
        {
            foreach (var p in pages)
            {
                if (_saved.TryGetValue(p.Id, out var was) && ReferenceEquals(was.Page, p)) continue;
                var dir = Path.Combine(Root, FolderFor(p.Book)); Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, p.Id + ".json");
                File.WriteAllText(file + ".new", JsonSerializer.Serialize(p, Json)); File.Move(file + ".new", file, true);
                if (was.File != null && !string.Equals(was.File, file, StringComparison.OrdinalIgnoreCase)) File.Delete(was.File);
                _saved[p.Id] = (p, file);
            }
            var alive = pages.Select(p => p.Id).ToHashSet();
            foreach (var id in _saved.Keys.Where(k => !alive.Contains(k)).ToArray()) { File.Delete(_saved[id].File); _saved.Remove(id); }
        }
    }

    public string PicturePath(string file) => Path.Combine(Pictures, Path.GetFileName(file));

    // Reads a "Back up" file from the web version of Ink notebook.
    public static Page[] ReadWebBackup(string json)
    {
        using var d = JsonDocument.Parse(json);
        static double N(JsonElement e, string k, double def = 0) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : def;
        static string? S(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return d.RootElement.GetProperty("pages").EnumerateArray().Select((p, i) => new Page
        {
            Name = S(p, "name") ?? "Untitled", Book = S(p, "book") ?? "My notes", Paper = Enum.TryParse<Paper>(S(p, "paper"), true, out var pa) ? pa : Paper.Dots,
            Made = (long)N(p, "made", Sheet.Now), Edited = (long)N(p, "edited", Sheet.Now), Pinned = N(p, "pin") > 0, Trashed = (long)N(p, "gone"), Order = i,
            Strokes = p.GetProperty("strokes").EnumerateArray().Select(s =>
            {
                var c = s.GetProperty("c"); var note = s.TryGetProperty("note", out var n) ? n : default;
                return new Stroke
                {
                    Id = S(s, "id") ?? Sheet.NewId(), Color = c.ValueKind == JsonValueKind.Number ? Sheet.Inks[c.GetInt32()].Hex : c.GetString()!.ToLowerInvariant(),
                    Width = N(s, "w", 9), Marker = N(s, "h") > 0, Crisp = N(s, "k") > 0, Time = (long)N(s, "t"), Duration = N(s, "d", 60), Group = S(s, "g"), Word = S(s, "q"),
                    Note = note.ValueKind == JsonValueKind.Object ? new Note(S(note, "text") ?? "", N(note, "x"), N(note, "y"), N(note, "size", 66)) : null,
                    Points = s.GetProperty("p").EnumerateArray().Select(q => new Pt(q[0].GetDouble(), q[1].GetDouble(), q.GetArrayLength() > 2 ? (int)q[2].GetDouble() : 0)).ToArray(),
                };
            }).Where(s => s.Points.Length > 0 && Sheet.IsInk(s.Color)).ToArray(),
        }).ToArray();
    }
}
