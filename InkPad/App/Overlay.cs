using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using InkPad.Core;

namespace InkPad.App;

public enum OverlayMode { Hidden, View, Draw }

// The see-through window over the game.
//   View: only the ink shows, and every click goes to the game.
//   Draw: the overlay takes the mouse until you press the hotkey or Esc, then goes back to how it was before.
public class Overlay : Window
{
    readonly Editor _ed; readonly Settings _set; readonly InkCanvas _canvas; readonly Border _bar; readonly Shade _shade = new();
    readonly Button _next; nint _game, _hwnd; PixelRect _on;
    public OverlayMode Mode { get; private set; }
    public event Action? ModeChanged;
    public event Action<string>? Problem;

    public Overlay(Editor ed, Settings set, Func<string, Bitmap?> picture)
    {
        (_ed, _set) = (ed, set);
        Title = "InkPad overlay"; WindowDecorations = WindowDecorations.None; CanResize = false; ShowInTaskbar = false; ShowActivated = false; Topmost = true;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; Background = Brushes.Transparent; WindowStartupLocation = WindowStartupLocation.Manual;
        _canvas = new InkCanvas(ed, picture, overlay: true);
        var page = Ui.Text("", 14); page.TextWrapping = TextWrapping.NoWrap; page.TextTrimming = TextTrimming.CharacterEllipsis; page.MaxWidth = 130; void Named() => page.Text = ed.Page.Name; ed.Changed += Named; Named();
        _next = Ui.Button("Next monitor", NextMonitor, "", "Move the overlay to your next monitor and keep it there");
        _bar = new Border { Background = Ui.Panel, CornerRadius = new(10), Padding = new(4), Margin = new(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, BoxShadow = BoxShadows.Parse("0 4 18 0 #80000000"),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { new ToolBar(ed), new Border { Width = 1, Height = 24, Background = Ui.Line, Margin = new(5, 0) }, Ui.IconButton("prev", "Previous page (Page Up)", () => ed.Turn(-1)), page, Ui.IconButton("next", "Next page (Page Down)", () => ed.Turn(1)), Ui.IconButton("add", "New page", () => ed.AddPage()), _next, Ui.Button("Done", StopDrawing, "go") } } };
        Content = new Panel { Children = { _shade, _canvas, _bar } };
        KeyDown += (_, e) =>
        {
            if (_canvas.Typing) return;
            if (e.Key == Key.Escape) { _canvas.Cancel(); StopDrawing(); e.Handled = true; } else e.Handled = Keys.Tools(e, _ed);
        };
        Closing += (_, e) => { if (e.CloseReason != WindowCloseReason.ApplicationShutdown && e.CloseReason != WindowCloseReason.OSShutdown) { e.Cancel = true; Set(OverlayMode.Hidden); } };
    }

    public IReadOnlySet<string> Erasing => _canvas.Erasing;
    public void Toggle() => Set(Mode == OverlayMode.Hidden ? OverlayMode.View : OverlayMode.Hidden);
    // Drawing puts the overlay back how it was: hidden if it was hidden, showing if it was showing.
    OverlayMode _before = OverlayMode.Hidden;
    public void ToggleDraw() { if (Mode == OverlayMode.Draw) StopDrawing(); else Set(OverlayMode.Draw); }
    void StopDrawing() => Set(_before);

    public void Set(OverlayMode m)
    {
        if (m == Mode) return;
        var was = Mode; Mode = m; if (m == OverlayMode.Draw) _before = was;
        if (was == OverlayMode.Draw) { _canvas.FinishTyping(); _canvas.Cancel(); }
        try { Apply(m, was); } catch (Exception e) { Log.Write("overlay: " + e); Problem?.Invoke("The overlay hit a problem. Details are in log.txt."); }
        ModeChanged?.Invoke();
    }

    void Apply(OverlayMode m, OverlayMode was)
    {
        _next.IsVisible = Target.Monitors(this).Count > 1; _bar.IsVisible = m == OverlayMode.Draw; _shade.Opacity = m == OverlayMode.Draw ? 1 : 0; Restyle();
        if (!OperatingSystem.IsWindows()) { if (m == OverlayMode.Hidden) Hide(); else Show(); return; }

        var front = Native.GetForegroundWindow(); if (front != _hwnd) _game = front;
        if (m == OverlayMode.Hidden) { Hide(); if (was == OverlayMode.Draw) BackToGame(); return; }

        // Look again each time it opens, or when you press a hotkey from another program, in case the game has moved.
        var pick = was == OverlayMode.Hidden || front != _hwnd ? Target.Now(this, _set.OverlayScreen) : null; var r = pick?.Where.Area ?? _on;
        if (was == OverlayMode.Hidden)
        {
            // Avalonia sizes windows in scaled units, Windows in real pixels.
            Position = r.Position; double scale = Screens.ScreenFromPoint(Position)?.Scaling ?? 1; Width = r.Width / scale; Height = r.Height / scale;
            Show();
            if (_hwnd == 0)
            {
                _hwnd = TryGetPlatformHandle()?.Handle ?? 0;
                // Avalonia rewrites the window's style now and then. This puts our part back every time it does.
                Win32Properties.AddWindowStylesCallback(this, (style, ex) => OperatingSystem.IsWindows() ? (style, Native.OverlayStyle(ex, Mode != OverlayMode.Draw)) : (style, ex));
            }
            ApplyPrivacy();
        }
        if (was == OverlayMode.Hidden || r != _on) Cover(r);
        bool ok = Native.SetClickThrough(_hwnd, m == OverlayMode.View);
        Log.Write($"overlay {m}: window {_hwnd:x}, monitor {pick?.Where.Name} {r.X},{r.Y} {r.Width}x{r.Height}, game {pick?.Game ?? "none"}, scaling {RenderScaling}, transparency {ActualTransparencyLevel}, click-through set {ok}");
        if (!ok) Problem?.Invoke("Windows refused to make the overlay click-through. Details are in log.txt.");
        if (m == OverlayMode.Draw) { Activate(); _canvas.Focus(); } // taking focus makes games let go of the mouse
        else if (was == OverlayMode.Draw) BackToGame();
    }

    // Moving to a monitor with different scaling makes Windows suggest a new size a moment later, so it's set again after that.
    void Cover(PixelRect r)
    {
        _on = r; if (!OperatingSystem.IsWindows() || _hwnd == 0) return; Native.Cover(_hwnd, r);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (OperatingSystem.IsWindows() && _on == r && Mode != OverlayMode.Hidden) Native.Cover(_hwnd, r); }, Avalonia.Threading.DispatcherPriority.Background);
    }

    // Call after the choice of monitor changes, so an open overlay goes there straight away.
    public void Follow() { if (Mode != OverlayMode.Hidden && Target.Now(this, _set.OverlayScreen) is { } p && p.Where.Area != _on) Cover(p.Where.Area); }

    void NextMonitor()
    {
        var all = Target.Monitors(this); if (all.Count < 2) return; int at = all.ToList().FindIndex(m => m.Area == _on);
        _canvas.FinishTyping(); _set.OverlayScreen = all[(at + 1) % all.Count].Key; _set.Save(); Follow(); ModeChanged?.Invoke();
    }

    void BackToGame() { if (OperatingSystem.IsWindows() && _game != 0 && Native.IsWindow(_game)) Native.SetForegroundWindow(_game); }

    public void Restyle() => _canvas.Opacity = Mode == OverlayMode.Draw ? 1 : _set.OverlayOpacity;

    public void ApplyPrivacy()
    {
        if (!OperatingSystem.IsWindows() || _hwnd == 0) return;
        if (!Native.HideFromCapture(_hwnd, _set.PrivateOverlay)) { Log.Write("capture setting failed: " + Native.LastError); if (_set.PrivateOverlay) Problem?.Invoke("Windows couldn't hide the overlay from recordings, so it may show up in them."); }
    }

    // Keeps the overlay out of our own screenshot even when it is allowed in recordings.
    public async Task<bool> StepAside()
    {
        if (!OperatingSystem.IsWindows() || _hwnd == 0 || Mode == OverlayMode.Hidden || _set.PrivateOverlay) return false;
        Native.HideFromCapture(_hwnd, true); await Task.Delay(80); return true;
    }
}

// Shown only in draw mode: a soft vignette with faint dots, so it's clear the mouse is drawing and not playing.
// The middle stays almost clear so you can still see the game.
public class Shade : Control
{
    static readonly IBrush Vignette = new RadialGradientBrush
    {
        RadiusX = new RelativeScalar(.72, RelativeUnit.Relative), RadiusY = new RelativeScalar(.78, RelativeUnit.Relative),
        GradientStops = { new(Color.FromArgb(18, 8, 9, 12), 0), new(Color.FromArgb(34, 8, 9, 12), .45), new(Color.FromArgb(92, 8, 9, 12), .78), new(Color.FromArgb(158, 8, 9, 12), 1) },
    };
    static readonly IBrush Dot = new SolidColorBrush(Colors.White, .17);

    public Shade()
    {
        IsHitTestVisible = false; Opacity = 0;
        Transitions = [new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(160), Easing = new Avalonia.Animation.Easings.CubicEaseOut() }];
    }

    public override void Render(DrawingContext c)
    {
        c.FillRectangle(Vignette, new Rect(Bounds.Size));
        const double gap = 44, r = 1.3; double x0 = Bounds.Width / 2 % gap, y0 = Bounds.Height / 2 % gap;
        for (double y = y0; y < Bounds.Height; y += gap) for (double x = x0; x < Bounds.Width; x += gap) c.DrawEllipse(Dot, null, new Point(x, y), r, r);
    }
}
