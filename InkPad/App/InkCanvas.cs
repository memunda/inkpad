using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using InkPad.Core;

namespace InkPad.App;

// The drawing surface. The main window and the overlay each have one, both showing the same Editor.
public class InkCanvas : Canvas
{
    readonly Editor _ed; readonly Func<string, Bitmap?> _picture; readonly bool _overlay;
    readonly Layer _page, _live;

    // How the 1920 x 1080 sheet sits in this control: size of one sheet unit, and where its corner is.
    double _scale = 1, _zoom = 1, _panX, _panY; Point _origin;

    HashSet<string> _gone = new(); (double X, double Y) _move; (double X, double Y, double F)? _grow; Rect? _lasso;
    Drag? _drag; bool _space;
    TextBox? _text; (double X, double Y, double Size, string Color, double Width, string? Group) _typing;

    (double P, (double, double)[] At, Stroke[] List)? _preview; // playing the writing animation
    public event Action? ZoomChanged; public event Action<bool>? MenuAsked; // right click. True when it was on something.
    public double Zoom => _zoom;
    public bool Typing => _text != null;
    public bool Bare { get; set; } // no paper pattern

    enum Act { Draw, Shape, Erase, Move, Grow, Lasso, Pan }
    record Drag(Act Act, Point Start, long Began, ulong Stamp, List<Pt> Points) { public Point Last; public (double X, double Y, double W, double H) Box; public (int X, int Y) Corner; }

    public InkCanvas(Editor ed, Func<string, Bitmap?> picture, bool overlay)
    {
        (_ed, _picture, _overlay) = (ed, picture, overlay);
        ClipToBounds = true; Focusable = true; Background = Brushes.Transparent;
        Children.Add(_page = new Layer(DrawPage)); Children.Add(_live = new Layer(DrawLive));
        ed.Changed += Refresh; ed.LiveChanged += _live.InvalidateVisual;
        SizeChanged += (_, _) => Fit();
    }

    class Layer : Control
    {
        readonly Action<DrawingContext> _draw;
        public Layer(Action<DrawingContext> draw) { _draw = draw; IsHitTestVisible = false; }
        public override void Render(DrawingContext c) => _draw(c);
    }

    static readonly Cursor Hand = new(StandardCursorType.Hand), Arrow = new(StandardCursorType.Arrow), Beam = new(StandardCursorType.Ibeam), Cross = new(StandardCursorType.Cross), Every = new(StandardCursorType.SizeAll), Fall = new(StandardCursorType.TopLeftCorner), Rise = new(StandardCursorType.TopRightCorner);

    void Refresh()
    {
        Cursor = _space ? Hand : _ed.Tool switch { Tool.Select => Arrow, Tool.Type => Beam, _ => Cross };
        _page.InvalidateVisual(); _live.InvalidateVisual();
    }

    void Fit()
    {
        foreach (var l in new[] { _page, _live }) { l.Width = Bounds.Width; l.Height = Bounds.Height; }
        _scale = Math.Max(.01, Math.Min(Bounds.Width / Sheet.W, Bounds.Height / Sheet.H));
        _origin = new((Bounds.Width - Sheet.W * _scale) / 2, (Bounds.Height - Sheet.H * _scale) / 2);
        Refresh();
    }

    // ---- places on the sheet and on screen ----
    Point ToSheet(Point p) => new(_panX + (p.X - _origin.X) / _scale / _zoom, _panY + (p.Y - _origin.Y) / _scale / _zoom);
    Point ToScreen(Point p) => new(_origin.X + (p.X - _panX) * _scale * _zoom, _origin.Y + (p.Y - _panY) * _scale * _zoom);
    Matrix View => Matrix.CreateTranslation(-_panX, -_panY) * Matrix.CreateScale(_scale * _zoom, _scale * _zoom) * Matrix.CreateTranslation(_origin.X, _origin.Y);
    Rect Paper => new(_origin, new Size(Sheet.W * _scale, Sheet.H * _scale));

    public void ZoomTo(double z, Point? around = null)
    {
        var c = around ?? Paper.Center; var s = ToSheet(c); _zoom = Math.Clamp(z, 1, 6);
        _panX = s.X - (c.X - _origin.X) / _scale / _zoom; _panY = s.Y - (c.Y - _origin.Y) / _scale / _zoom; Pan(0, 0); ZoomChanged?.Invoke();
    }

    void Pan(double dx, double dy)
    {
        _panX = Math.Clamp(_panX + dx, 0, Sheet.W - Sheet.W / _zoom); _panY = Math.Clamp(_panY + dy, 0, Sheet.H - Sheet.H / _zoom); Refresh();
    }

    // ---- drawing ----
    static readonly ConditionalWeakTable<Stroke, Geometry> Shapes = new();
    static Geometry ShapeOf(Stroke s) => Shapes.GetValue(s, static s =>
    {
        var g = new StreamGeometry(); var n = Curve.Of(s).Nodes;
        using var c = g.Open(); c.BeginFigure(new(n[0].X, n[0].Y), false);
        for (int i = 1; i < n.Length; i++) { var (a, b) = (n[i - 1], n[i]); c.CubicBezierTo(new(a.X + a.Rx, a.Y + a.Ry), new(b.X + b.Lx, b.Y + b.Ly), new(b.X, b.Y)); }
        c.EndFigure(false); return g;
    });

    public static IPen PenFor(Stroke s, double min = 0) => new Pen(new SolidColorBrush(Avalonia.Media.Color.Parse(s.Color), s.Marker ? .35 : 1), Math.Max(min, s.Width), null, PenLineCap.Round, PenLineJoin.Round);
    public static void Draw(DrawingContext c, Stroke s, double min = 0) => c.DrawGeometry(null, PenFor(s, min), ShapeOf(s));

    static void DrawPart(DrawingContext c, Stroke s, double part)
    {
        if (part >= 1) { Draw(c, s); return; }
        var f = Curve.Of(s); double end = f.Total * part; var g = new StreamGeometry();
        using (var o = g.Open())
        {
            o.BeginFigure(new(f.Flat[0].X, f.Flat[0].Y), false);
            for (int i = 1; i < f.Flat.Length; i++)
            {
                if (f.Length[i] <= end) { o.LineTo(new(f.Flat[i].X, f.Flat[i].Y)); continue; }
                var (a, b) = (f.Flat[i - 1], f.Flat[i]); double t = (end - f.Length[i - 1]) / Math.Max(1e-9, f.Length[i] - f.Length[i - 1]);
                o.LineTo(new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t)); break;
            }
            o.EndFigure(false);
        }
        c.DrawGeometry(null, PenFor(s), g);
    }

    static readonly IBrush Board = new SolidColorBrush(Avalonia.Media.Color.Parse("#151617")), Dot = new SolidColorBrush(Colors.White, .15), Shade = new SolidColorBrush(Colors.White, .13);
    static readonly IPen Rule = new Pen(new SolidColorBrush(Colors.White, .08), 1.5);

    void DrawPage(DrawingContext c)
    {
        if (!_overlay) c.FillRectangle(Board, Bare ? new Rect(Bounds.Size) : Paper);
        using var clip = c.PushClip(Paper); using var view = c.PushTransform(View);
        var p = _ed.Page;
        if (!_overlay && !Bare && p.Paper != InkPad.Core.Paper.Blank)
        {
            const double s = 60;
            if (p.Paper == InkPad.Core.Paper.Dots) for (double y = s / 2; y < Sheet.H; y += s) for (double x = s / 2; x < Sheet.W; x += s) c.FillRectangle(Dot, new Rect(x - 1.5, y - 1.5, 3, 3));
            else
            {
                for (double y = s; y < Sheet.H; y += s) c.DrawLine(Rule, new(0, y), new(Sheet.W, y));
                if (p.Paper == InkPad.Core.Paper.Grid) for (double x = s; x < Sheet.W; x += s) c.DrawLine(Rule, new(x, 0), new(x, Sheet.H));
            }
        }
        // The overlay leaves pictures out: a screenshot of the game would only cover the game.
        if (!_overlay)
            foreach (var i in p.Pictures)
                if (_picture(i.File) is { } b) using (Shifted(c, i.Id)) c.DrawImage(b, new Rect(i.X, i.Y, i.W, i.H));
        if (_preview is { } v) { for (int i = 0; i < v.List.Length; i++) { double t = (v.P - v.At[i].Item1) / v.At[i].Item2; if (t > 0) DrawPart(c, v.List[i], t >= 1 ? 1 : Curve.Of(v.List[i]).AlongAt(t)); } return; }
        foreach (var s in p.Strokes) if (!_gone.Contains(s.Id)) using (Shifted(c, s.Id)) Draw(c, Settled(s));
    }

    // While dragging, selected things are drawn where they would land. The page itself changes only when you let go.
    DrawingContext.PushedState Shifted(DrawingContext c, string id)
    {
        var m = Matrix.Identity;
        if (_ed.Selected.Contains(id))
        {
            if (_move != default) m = Matrix.CreateTranslation(_move.X, _move.Y);
            if (_grow is { } g) m = Matrix.CreateTranslation(-g.X, -g.Y) * Matrix.CreateScale(g.F, g.F) * Matrix.CreateTranslation(g.X, g.Y);
        }
        return c.PushTransform(m);
    }

    void DrawLive(DrawingContext c)
    {
        using var clip = c.PushClip(Paper); using var view = c.PushTransform(View);
        foreach (var s in _ed.Live) Draw(c, s);
        if (_move == default && _grow is null && _ed.Tool == Tool.Select && _ed.Box() is { } b)
        {
            double u = 1 / (_scale * _zoom), h = 5 * u;
            c.DrawRectangle(null, new Pen(Brushes.White, 1.4 * u, new DashStyle([5, 4], 0)), new Rect(b.X, b.Y, b.W, b.H));
            foreach (var (x, y) in Corners) c.DrawRectangle(Brushes.White, new Pen(HandleEdge, u), new Rect(b.X + b.W * x - h, b.Y + b.H * y - h, h * 2, h * 2));
        }
        if (_lasso is { } l) c.FillRectangle(Shade, l);
    }

    // The corners of the selection, as fractions of its width and height.
    static readonly (int X, int Y)[] Corners = [(0, 0), (1, 0), (0, 1), (1, 1)]; static readonly IBrush HandleEdge = new SolidColorBrush(Avalonia.Media.Color.Parse("#151617"));
    (int X, int Y)? CornerAt(Point q) { if (_ed.Box() is not { } b) return null; foreach (var (x, y) in Corners) if (Math.Abs(q.X - b.X - b.W * x) < Reach(11) && Math.Abs(q.Y - b.Y - b.H * y) < Reach(11)) return (x, y); return null; }
    bool InBox(Point q) => _ed.Box() is { } r && new Rect(r.X, r.Y, r.W, r.H).Contains(q);
    Stroke? InkAt(Point q) => _ed.Page.Strokes.LastOrDefault(s => Curve.Of(s).Touches(q.X, q.Y, Reach(8) + s.Width / 2));

    // ---- mouse and pen ----
    static Make.Shape? ShapeFor(Tool t) => t switch { Tool.Line => Make.Shape.Line, Tool.Arrow => Make.Shape.Arrow, Tool.Box => Make.Shape.Box, Tool.Oval => Make.Shape.Oval, _ => null };
    double Reach(double px) => px / (_scale * _zoom);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Source is Visual v && _text != null && (v == _text || _text.IsVisualAncestorOf(v))) return;
        StopPreview(); if (_text != null) { FinishTyping(); e.Handled = true; return; }
        if (_drag != null) return;
        Focus(); var pt = e.GetCurrentPoint(this); var q = ToSheet(pt.Position); e.Handled = true;
        Drag New(Act a) => new(a, q, Sheet.Now, e.Timestamp, [new Pt(Math.Round(q.X, 1), Math.Round(q.Y, 1))]) { Last = pt.Position };
        if (pt.Properties.IsMiddleButtonPressed || _space && pt.Properties.IsLeftButtonPressed) { _drag = New(Act.Pan); e.Pointer.Capture(this); return; }
        if (pt.Properties.IsRightButtonPressed)
        {
            // Right-clicking something selects it first, unless it's part of the selection already.
            if (_ed.Tool != Tool.Select || !InBox(q))
            {
                var on = InkAt(q); var under = on is null && !_overlay ? _ed.Page.Pictures.LastOrDefault(p => new Rect(p.X, p.Y, p.W, p.H).Contains(q)) : null;
                _ed.Selected.Clear(); if (on != null || under != null) { _ed.SetTool(Tool.Select); if (on != null) _ed.Pick(on); else _ed.Selected.Add(under!.Id); }
                _ed.Touch();
            }
            MenuAsked?.Invoke(_ed.Selected.Count > 0); return;
        }
        if (!pt.Properties.IsLeftButtonPressed) return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (_ed.Tool == Tool.Type) { StartTyping(q.X, q.Y - Editor.TextSizes[_ed.Size] / 2); return; }
        if (_ed.Tool == Tool.Select)
        {
            var hit = InkAt(q);
            if (e.ClickCount == 2 && hit?.Group is { } g && _ed.Page.Strokes.FirstOrDefault(s => s.Group == g && s.Note != null) is { } n) { StartTyping(n.Note!.X, n.Note.Y, n); return; }
            var box = _ed.Box();
            if (box is { } b && CornerAt(q) is { } corner) { _drag = New(Act.Grow); _drag.Box = b; _drag.Corner = corner; e.Pointer.Capture(this); return; }
            bool inside = !shift && box is { } r && new Rect(r.X, r.Y, r.W, r.H).Contains(q);
            var pic = hit is null && !inside && !_overlay ? _ed.Page.Pictures.LastOrDefault(p => new Rect(p.X, p.Y, p.W, p.H).Contains(q)) : null;
            // A screenshot that fills the page would catch every drag, so it has to be clicked with Alt.
            if (pic is { W: > Sheet.W * .95, H: > Sheet.H * .8 } && !e.KeyModifiers.HasFlag(KeyModifiers.Alt)) pic = null;
            if (inside || hit != null || pic != null)
            {
                if (!inside && !_ed.Selected.Contains(hit?.Id ?? pic!.Id)) { if (!shift) _ed.Selected.Clear(); if (hit != null) _ed.Pick(hit); else _ed.Selected.Add(pic!.Id); }
                _drag = New(Act.Move);
            }
            else { if (!shift) _ed.Selected.Clear(); _drag = New(Act.Lasso); }
            _ed.Touch();
        }
        else if (_ed.Tool == Tool.Erase) { _drag = New(Act.Erase); Rub(q); }
        else if (ShapeFor(_ed.Tool) != null) _drag = New(Act.Shape);
        else { _drag = New(Act.Draw); _ed.SetLive([Drawing()]); }
        e.Pointer.Capture(this);
    }

    Stroke Drawing() => new() { Id = "live", Loose = 1, Color = _ed.Color, Width = _ed.PenWidth, Marker = _ed.Tool == Tool.Marker, Smooth = _ed.Smooth * Math.Clamp(Reach(1) / 1.2, .2, 1.4), Points = _drag!.Points.ToArray() };

    void Rub(Point q)
    {
        var hit = _ed.Page.Strokes.Where(s => !_gone.Contains(s.Id) && Curve.Of(s).Touches(q.X, q.Y, Reach(7) + s.Width / 2)).ToList(); if (hit.Count == 0) return;
        foreach (var s in hit) { _gone.Add(s.Id); if (s.Word != null) _gone.UnionWith(_ed.Page.Strokes.Where(x => x.Word == s.Word).Select(x => x.Id)); }
        _page.InvalidateVisual(); _ed.SetLive([]);
    }
    public IReadOnlySet<string> Erasing => _gone;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this); var q = ToSheet(pos);
        if (_drag is null && _ed.Tool == Tool.Select && !_space) Cursor = CornerAt(q) is { } at ? at.X == at.Y ? Fall : Rise : InBox(q) ? Every : Arrow;
        if (_drag is not { } d || e.Pointer.Captured != this) return;
        switch (d.Act)
        {
            case Act.Pan: Pan((d.Last.X - pos.X) / _scale / _zoom, (d.Last.Y - pos.Y) / _scale / _zoom); d.Last = pos; break;
            case Act.Draw or Act.Erase:
                // Windows batches fast mouse movement. Reading every point in the batch keeps quick strokes round.
                foreach (var i in e.GetIntermediatePoints(this))
                {
                    var p = ToSheet(i.Position); if (d.Act == Act.Erase) { Rub(p); continue; }
                    var l = d.Points[^1]; if (Math.Abs(l.X - p.X) + Math.Abs(l.Y - p.Y) > 1.2 / _zoom) d.Points.Add(new(Math.Round(p.X, 1), Math.Round(p.Y, 1), (int)(e.Timestamp - d.Stamp)));
                }
                if (d.Act == Act.Draw) _ed.SetLive([Drawing()]); break;
            case Act.Shape:
                if (Math.Abs(q.X - d.Start.X) + Math.Abs(q.Y - d.Start.Y) > 4)
                    _ed.SetLive(Make.Lines(ShapeFor(_ed.Tool) ?? Make.Shape.Line, d.Start.X, d.Start.Y, q.X, q.Y, e.KeyModifiers.HasFlag(KeyModifiers.Shift), _ed.PenWidth).Select(p => new Stroke { Id = "live", Color = _ed.Color, Width = _ed.PenWidth, Crisp = true, Points = p }).ToArray());
                break;
            case Act.Move: _move = (q.X - d.Start.X, q.Y - d.Start.Y); Refresh(); break;
            case Act.Grow:
                // The opposite corner stays where it is.
                double ox = d.Box.X + d.Box.W * (1 - d.Corner.X), oy = d.Box.Y + d.Box.H * (1 - d.Corner.Y), gx = (q.X - ox) * (d.Corner.X * 2 - 1) / d.Box.W, gy = (q.Y - oy) * (d.Corner.Y * 2 - 1) / d.Box.H;
                _grow = (ox, oy, Math.Clamp(Math.Max(gx, gy), .15, 8)); Refresh(); break;
            case Act.Lasso: _lasso = new Rect(d.Start, q).Normalize(); _live.InvalidateVisual(); break;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e); if (_drag is not { } d) return;
        var live = _ed.Live; var gone = _gone; var (move, grow, lasso) = (_move, _grow, _lasso); double took = Math.Max(20, e.Timestamp - d.Stamp);
        Clear(); e.Pointer.Capture(null);
        switch (d.Act)
        {
            case Act.Draw when live.Length > 0: var done = live[0] with { Id = Sheet.NewId(), Time = d.Began, Duration = took, Loose = 0 }; Settle(done.Id); _ed.Add([done]); break;
            case Act.Shape when live.Length > 0:
                var g = live.Length > 1 ? Sheet.NewId() : null; _ed.Add(live.Select((s, i) => s with { Id = Sheet.NewId(), Group = g, Word = g, Time = d.Began + i, Duration = took })); break;
            case Act.Erase when gone.Count > 0: _ed.Erase(gone); break;
            case Act.Move when Math.Abs(move.X) + Math.Abs(move.Y) > 2: _ed.Shift(move.X, move.Y); break;
            case Act.Grow when grow is { } f: _ed.Grow(f.X, f.Y, f.F); break;
            case Act.Lasso when lasso is { } r:
                foreach (var s in _ed.Page.Strokes) if (s.Points.Any(p => r.Contains(new Point(p.X, p.Y)))) _ed.Pick(s);
                foreach (var p in _ed.Page.Pictures) if (!_overlay && r.Contains(new Rect(p.X, p.Y, p.W, p.H))) _ed.Selected.Add(p.Id);
                _ed.Touch(); break;
        }
        Refresh();
    }

    // For a moment after the pen lifts, the end of the stroke eases into its final shape.
    string _settling = ""; System.Diagnostics.Stopwatch _since = new(); DispatcherTimer? _ease;
    void Settle(string id)
    {
        _settling = id; _since.Restart(); if (_ease is null) { _ease = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) }; _ease.Tick += (_, _) => { if (_since.ElapsedMilliseconds >= 180) { _settling = ""; _ease.Stop(); } _page.InvalidateVisual(); }; }
        _ease.Start();
    }
    Stroke Settled(Stroke s) => s.Id != _settling ? s : s with { Loose = Math.Pow(1 - Math.Clamp(_since.ElapsedMilliseconds / 180.0, 0, 1), 3) * .999 };

    void Clear() { _drag = null; _gone = new(); _move = default; _grow = null; _lasso = null; if (_ed.Live.Length > 0) _ed.SetLive([]); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); if (_drag != null) { Clear(); Refresh(); } }
    public bool Cancel() { bool busy = _drag != null || _text != null; if (_drag != null) { Clear(); Refresh(); } CancelTyping(); return busy; } // true if there was something to cancel

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e); if (_overlay || _text != null) return; e.Handled = true;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) ZoomTo(_zoom * Math.Pow(1.2, e.Delta.Y), e.GetPosition(this));
        else if (_zoom > 1) { bool side = e.KeyModifiers.HasFlag(KeyModifiers.Shift); Pan(-(side ? e.Delta.Y : e.Delta.X) * 90 / _zoom, side ? 0 : -e.Delta.Y * 90 / _zoom); }
    }

    public void HoldSpace(bool on) { if (_space != on && !_overlay) { _space = on; Refresh(); } }

    // ---- typing ----
    void StartTyping(double x, double y, Stroke? old = null)
    {
        var n = old?.Note; double size = n?.Size ?? Editor.TextSizes[_ed.Size], z = _scale * _zoom;
        _typing = (x, y, size, old?.Color ?? _ed.Color, old?.Width ?? Editor.TextWidths[_ed.Size], old?.Group);
        var at = ToScreen(new(x, y));
        _text = new TextBox { Text = n?.Text ?? "", AcceptsReturn = true, PlaceholderText = "Type a note. Ctrl+Enter when done.", MinWidth = 260, FontSize = Math.Max(14, size * z * .75), Foreground = new SolidColorBrush(Avalonia.Media.Color.Parse(_typing.Color)), Background = new SolidColorBrush(Colors.Black, .85) };
        SetLeft(_text, Math.Clamp(at.X - 10, 0, Math.Max(0, Bounds.Width - 270))); SetTop(_text, Math.Clamp(at.Y - 6, 0, Math.Max(0, Bounds.Height - 60)));
        var box = _text;
        _text.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { e.Handled = true; FinishTyping(); Focus(); } else if (e.Key == Key.Escape) { e.Handled = true; CancelTyping(); Focus(); } }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _text.LostFocus += (_, _) => { if (_text == box) FinishTyping(); };
        Children.Add(_text); Avalonia.Threading.Dispatcher.UIThread.Post(() => box.Focus());
    }

    void CancelTyping() { if (_text is { } t) { _text = null; Children.Remove(t); } }

    public void FinishTyping()
    {
        if (_text is not { } t) return; var y = _typing; var s = Make.Plain(t.Text ?? ""); CancelTyping();
        if (s.Length > 0) _ed.Replace(y.Group, Make.Text(s, y.X, y.Y, y.Size, y.Color, y.Width)); else if (y.Group != null) _ed.Replace(y.Group, []);
    }

    // ---- preview of the writing animation ----
    Avalonia.Threading.DispatcherTimer? _timer;
    public bool Playing => _timer != null;
    public event Action? PreviewEnded;

    public void Play(Stroke[] list, bool even, double seconds)
    {
        StopPreview(); if (list.Length == 0) return;
        var at = Timing.Of(list, even).At; var w = System.Diagnostics.Stopwatch.StartNew();
        _timer = new(TimeSpan.FromMilliseconds(16), Avalonia.Threading.DispatcherPriority.Render, (_, _) =>
        {
            double t = w.Elapsed.TotalSeconds; if (t > seconds + .9) { StopPreview(); return; }
            _preview = (Math.Min(1, t / seconds), at, list); _page.InvalidateVisual();
        });
        _timer.Start();
    }

    public void StopPreview() { if (_timer is null) return; _timer.Stop(); _timer = null; _preview = null; Refresh(); PreviewEnded?.Invoke(); }
}
