using InkPad.Core;

namespace InkPad.App;

public enum Tool { Select, Pen, Marker, Erase, Type, Line, Arrow, Box, Oval }

// The open notebook: pages, tools, selection and undo. The main window and the overlay share one of these,
// so whatever you draw in one shows up in the other straight away.
public class Editor
{
    record Snapshot(Page[] Pages, string Current);

    public static readonly double[] PenWidths = [5, 9, 16], TextWidths = [4, 6, 9], TextSizes = [46, 66, 100], MarkerWidths = [24, 38, 58];

    Snapshot _now;
    readonly List<Snapshot> _past = new(), _future = new();

    public Tool Tool { get; private set; } = Tool.Pen;
    public string Color { get; private set; } = Sheet.Inks[0].Hex;
    public int Size { get; private set; } = 1;
    public double Smooth { get; set; } = Curve.UsualSmooth; // for new strokes. Each stroke remembers its own.
    public HashSet<string> Selected { get; } = new();
    public Stroke[] Live { get; private set; } = []; // what is being drawn right now

    public event Action? Changed;    // pages, tools or selection
    public event Action? LiveChanged; // only the stroke in progress
    public event Action? Dirty;      // something needs saving

    public Editor(Page[] pages, string current)
    {
        _now = Settle(new(pages, current));
    }

    public Page[] Pages => _now.Pages;
    public Page Page => _now.Pages.First(p => p.Id == _now.Current);
    public bool CanUndo => _past.Count > 0;
    public bool CanRedo => _future.Count > 0;
    public double PenWidth => Tool == Tool.Marker ? MarkerWidths[Size] : PenWidths[Size];
    public IEnumerable<Stroke> Picked => Page.Strokes.Where(s => Selected.Contains(s.Id));
    public IEnumerable<PagePicture> PickedPictures => Page.Pictures.Where(p => Selected.Contains(p.Id));

    // There is always at least one page, and the open page is never one in the trash.
    static Snapshot Settle(Snapshot s)
    {
        if (!s.Pages.Any(p => p.Trashed == 0)) s = s with { Pages = [.. s.Pages, new Page { Name = "Page 1", Order = Next(s.Pages) }] };
        int i = Array.FindIndex(s.Pages, p => p.Id == s.Current);
        if (i >= 0 && s.Pages[i].Trashed == 0) return s;
        var near = s.Pages.Take(Math.Max(i, 0)).LastOrDefault(p => p.Trashed == 0) ?? s.Pages.First(p => p.Trashed == 0);
        return s with { Current = near.Id };
    }

    static double Next(Page[] p) => p.Length == 0 ? 0 : p.Max(x => x.Order) + 1;

    void Go(Snapshot s) { _now = Settle(s); var ids = Page.Strokes.Select(x => x.Id).Concat(Page.Pictures.Select(x => x.Id)).ToHashSet(); Selected.IntersectWith(ids); Changed?.Invoke(); }

    void Commit(Page[] pages, string? open = null)
    {
        _past.Add(_now); if (_past.Count > 200) _past.RemoveAt(0);
        _future.Clear(); Go(new(pages, open ?? _now.Current)); Dirty?.Invoke();
    }

    void Step(List<Snapshot> from, List<Snapshot> to)
    {
        if (from.Count == 0) return;
        to.Add(_now); var s = from[^1]; from.RemoveAt(from.Count - 1); Go(s); Dirty?.Invoke();
    }
    public void Undo() => Step(_past, _future);
    public void Redo() => Step(_future, _past);

    // ---- pages ----
    public void Change(Page p) => Commit(Pages.Select(x => x.Id == p.Id ? p : x).ToArray());
    public void Open(string id) { if (id == _now.Current || Pages.All(p => p.Id != id)) return; Selected.Clear(); Go(_now with { Current = id }); }
    public void Turn(int by) { var l = Pages.Where(p => p.Trashed == 0).ToList(); int i = l.FindIndex(p => p.Id == _now.Current) + by; if (i >= 0 && i < l.Count) Open(l[i].Id); }

    public void AddPage(string? name = null, PagePicture? picture = null, string? book = null)
    {
        book ??= Page.Book; var p = new Page { Name = name ?? "Page " + (Pages.Count(x => x.Book == book && x.Trashed == 0) + 1), Book = book, Paper = Page.Paper, Order = Next(Pages), Pictures = picture is null ? [] : [picture] };
        Commit([.. Pages, p], p.Id);
    }

    public void AddPages(Page[] add)
    {
        double n = Next(Pages); add = add.Select((p, i) => p with { Id = Sheet.NewId(), Order = n + i }).ToArray();
        if (add.Length > 0) Commit([.. Pages, .. add], add[0].Id);
    }

    public void Duplicate(Page p) { var c = p with { Id = Sheet.NewId(), Name = p.Name + " copy", Pinned = false, Order = p.Order + .5, Made = Sheet.Now, Edited = Sheet.Now }; Commit(Renumber([.. Pages, c]), c.Id); }

    static Page[] Renumber(Page[] l) => l.OrderBy(p => p.Order).Select((p, i) => p.Order == i ? p : p with { Order = i }).ToArray();

    // Moves a page past its neighbour in the same notebook.
    public void Move(Page p, int by)
    {
        var l = Pages.Where(x => x.Book == p.Book && x.Trashed == 0 && x.Pinned == p.Pinned).ToList(); int i = l.FindIndex(x => x.Id == p.Id) + by;
        if (i < 0 || i >= l.Count) return;
        var q = l[i]; Commit(Pages.Select(x => x.Id == p.Id ? x with { Order = q.Order } : x.Id == q.Id ? x with { Order = p.Order } : x).OrderBy(x => x.Order).ToArray());
    }

    // Puts a page right before or after another one, taking on its notebook.
    public void Place(Page p, Page by, bool after) { if (p.Id != by.Id) Commit(Renumber(Pages.Select(x => x.Id == p.Id ? x with { Book = by.Book, Pinned = by.Pinned, Order = by.Order + (after ? .5 : -.5) } : x).ToArray())); }
    public void Trash(IEnumerable<string> ids, bool on) { var set = ids.ToHashSet(); long now = Sheet.Now; Commit(Pages.Select(p => set.Contains(p.Id) ? p with { Trashed = on ? now : 0 } : p).ToArray()); }
    public void DeleteForever(string id) => Commit(Pages.Where(p => p.Id != id).ToArray());

    public void RenameBook(string from, string to) => Commit(Pages.Select(p => p.Book == from ? p with { Book = to } : p).ToArray());
    public void EmptyTrash() => Commit(Pages.Where(p => p.Trashed == 0).ToArray());

    // ---- tools ----
    public void SetTool(Tool t) { Tool = t; if (t != Tool.Select) Selected.Clear(); Changed?.Invoke(); }
    public void SetColor(string hex) { Color = hex; if (Picked.Any()) Edit(s => s with { Color = hex }); else Changed?.Invoke(); }
    public void SetSize(int i)
    {
        Size = Math.Clamp(i, 0, 2);
        if (Picked.Any()) Edit(s => s with { Width = (s.Marker ? MarkerWidths : s.Word != null && !s.Crisp ? TextWidths : PenWidths)[Size] }); else Changed?.Invoke();
    }
    public void Touch() => Changed?.Invoke();

    // ---- strokes ----
    void Edit(Func<Stroke, Stroke> f, Func<PagePicture, PagePicture>? g = null) => Set(Page.Strokes.Select(s => Selected.Contains(s.Id) ? f(s) : s).ToArray(), g is null ? null : Page.Pictures.Select(p => Selected.Contains(p.Id) ? g(p) : p).ToArray());
    void Set(Stroke[] s, PagePicture[]? pics = null) => Change(Page with { Strokes = s, Pictures = pics ?? Page.Pictures, Edited = Sheet.Now });

    public void SetLive(Stroke[] s) { Live = s; LiveChanged?.Invoke(); }
    public void Add(IEnumerable<Stroke> s) => Set([.. Page.Strokes, .. s]);
    public void Replace(string? group, IEnumerable<Stroke> s) => Set([.. Page.Strokes.Where(x => group == null || x.Group != group), .. s]);
    public void Erase(HashSet<string> ids) => Set(Page.Strokes.Where(s => !ids.Contains(s.Id)).ToArray());
    public void Add(PagePicture p) { Selected.Clear(); Set(Page.Strokes, [.. Page.Pictures, p]); }

    public void Shift(double dx, double dy) { if (Selected.Count > 0) Edit(s => s.Moved(dx, dy), p => p with { X = p.X + dx, Y = p.Y + dy }); }
    public void Grow(double x, double y, double f) => Edit(s => s.Scaled(x, y, f), p => p with { X = x + (p.X - x) * f, Y = y + (p.Y - y) * f, W = p.W * f, H = p.H * f });
    public void DeleteSelected() { if (Selected.Count > 0) Set(Page.Strokes.Where(s => !Selected.Contains(s.Id)).ToArray(), Page.Pictures.Where(p => !Selected.Contains(p.Id)).ToArray()); }

    // Later strokes are drawn over earlier ones, so the order in the list is the stacking.
    public void Arrange(bool front)
    {
        T[] Sort<T>(T[] l, Func<T, string> id) { var a = l.Where(x => Selected.Contains(id(x))); var b = l.Where(x => !Selected.Contains(id(x))); return front ? [.. b, .. a] : [.. a, .. b]; }
        if (Selected.Count > 0) Set(Sort(Page.Strokes, s => s.Id), Sort(Page.Pictures, p => p.Id));
    }

    // Adds copies with fresh ids and selects them.
    public void Paste(IEnumerable<Stroke> strokes, IEnumerable<PagePicture> pics, double by)
    {
        var map = new Dictionary<string, string>(); string? New(string? o) => o is null ? null : map.TryGetValue(o, out var n) ? n : map[o] = Sheet.NewId();
        var s = strokes.Select(x => x.Moved(by, by) with { Id = Sheet.NewId(), Group = New(x.Group), Word = New(x.Word) }).ToArray();
        var p = pics.Select(x => x with { Id = Sheet.NewId(), X = x.X + by, Y = x.Y + by }).ToArray();
        if (s.Length + p.Length == 0) return;
        Tool = Tool.Select; Set([.. Page.Strokes, .. s], [.. Page.Pictures, .. p]);
        Selected.Clear(); Selected.UnionWith(s.Select(x => x.Id)); Selected.UnionWith(p.Select(x => x.Id)); Changed?.Invoke();
    }

    public void Pick(Stroke s) { if (s.Group is null) Selected.Add(s.Id); else Selected.UnionWith(Page.Strokes.Where(x => x.Group == s.Group).Select(x => x.Id)); }
    public void PickAll() { Tool = Tool.Select; Selected.UnionWith(Page.Strokes.Select(s => s.Id)); Selected.UnionWith(Page.Pictures.Select(p => p.Id)); Changed?.Invoke(); }

    // Box around everything selected, or null.
    public (double X, double Y, double W, double H)? Box()
    {
        double a = 1e9, b = 1e9, c = -1e9, d = -1e9; bool any = false;
        if (Picked.Any()) { var r = Curve.Bounds(Picked); (a, b, c, d) = (r.X, r.Y, r.X + r.W, r.Y + r.H); any = true; }
        foreach (var p in PickedPictures) { any = true; a = Math.Min(a, p.X); b = Math.Min(b, p.Y); c = Math.Max(c, p.X + p.W); d = Math.Max(d, p.Y + p.H); }
        return any ? (a - 14, b - 14, c - a + 28, d - b + 28) : null;
    }
}
