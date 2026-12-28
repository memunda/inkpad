using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using InkPad.Core;
using Page = InkPad.Core.Page;

namespace InkPad.App;

public class MainWindow : Window
{
    readonly Library _lib; readonly Settings _set; readonly Editor _ed; readonly InkCanvas _canvas; readonly Overlay _overlay; readonly ObsFeed _obs;
    readonly Native.Hotkeys? _hot;
    readonly StackPanel _list = new() { Spacing = 1 }; readonly TextBox _find = new() { PlaceholderText = "Search notes" };
    readonly Border _side, _right = new() { Width = 340, IsVisible = false, Background = Ui.Panel, CornerRadius = new(10), Margin = new(12, 0, 0, 0) };
    readonly TextBlock _name = Ui.Text("", 18, null, true), _book = Ui.Text("", 14, Ui.Soft), _saved = Ui.Text("Saved", 13, Ui.Soft), _msg = Ui.Text("", 14, Ui.OnHot, true);
    readonly Border _toast; readonly Button _zoom, _play, _overlayButton, _update; readonly Updater _updater = new(); readonly Control _top, _bar;
    readonly DispatcherTimer _saveTimer, _toastTimer;
    bool _bin, _saving, _closing; string _open = ""; Page[]? _listed; string _listKey = "";
    readonly HashSet<Hot> _taken = new();

    public MainWindow(Library lib)
    {
        _lib = lib; _set = Settings.Load(lib.Root);
        var pages = lib.Load(); _ed = new Editor(pages, _set.LastPage) { Smooth = _set.Smoothing }; _video = Ui.Button("Save video", SaveVideo, "wide"); _send = Ui.Button("Send to Resolve", SendToResolve, "go"); _resolve = new();
        Title = "InkPad"; Width = 1320; Height = 840; MinWidth = 860; MinHeight = 520; Background = Ui.Back;

        _canvas = new InkCanvas(_ed, Picture, overlay: false);
        _overlay = new Overlay(_ed, _set, Picture); _overlay.Problem += Say;
        _obs = new ObsFeed(_ed, _set, lib.Obs, () => _canvas.Erasing.Count > 0 ? _canvas.Erasing : _overlay.Erasing);

        // ---- left: notebooks ----
        _trash = Ui.Button("Trash", () => { _bin = !_bin; _listed = null; List(); });
        _find.KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; _find.Text = ""; _canvas!.Focus(); } };
        _find.TextChanged += (_, _) => { _bin = false; List(); };
        var head = new DockPanel { Children = { Docked(Ui.IconButton("side", "Hide sidebar", () => ShowSide(false)), Dock.Right), Ui.Text("InkPad", 17, null, true) } };
        var foot = new UniformGrid { Rows = 1, Children = { _trash, Ui.Button("Settings", () => Panel("settings"), "", "Settings (Ctrl+,)") } };
        var add = Ui.Button("New page", () => _ed.AddPage(), "wide", "New page (Ctrl+N)"); add.Margin = new(0, 8, 0, 0);
        _side = new Border { Width = 268, Background = Ui.Side, Padding = new(10), Child = new DockPanel { Children = { Docked(head, Dock.Top), Docked(add, Dock.Top), Docked(new Border { Child = _find, Margin = new(0, 8) }, Dock.Top), Docked(foot, Dock.Bottom), new ScrollViewer { Content = new Panel { Children = { _list, _mark } } } } } };

        // ---- top bar ----
        var showSide = Ui.IconButton("side", "Show sidebar", () => ShowSide(true)); showSide.IsVisible = false; _side.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) showSide.IsVisible = !_side.IsVisible; };
        var more = Ui.IconButton("more", "Page menu", () => { }); more.Click += (_, _) => PageMenu(_ed.Page).ShowAt(more);
        _name.TextTrimming = _book.TextTrimming = TextTrimming.CharacterEllipsis; _name.TextWrapping = _book.TextWrapping = TextWrapping.NoWrap; _name.MaxWidth = 340; _book.MaxWidth = 200;
        _update = Ui.Button("Update ready", InstallUpdate, "", "Installs the new version and reopens the app"); _update.Foreground = Ui.Hot; _update.FontWeight = FontWeight.SemiBold; _update.IsVisible = false; _updater.Changed += () => Dispatcher.UIThread.Post(() => { _update.IsVisible = _updater.Ready != null; if (_open == "settings") Panel("settings", true); });
        _play = Ui.Button("Preview", TogglePreview, "", "Play the page as it will be written"); _overlayButton = Ui.Button("Overlay", () => _overlay.Toggle(), "", "Show your notes over the game");
        _name.Background = Ui.Clear; ToolTip.SetTip(_name, "Double-click to rename (F2)"); _name.DoubleTapped += (_, _) => RenamePage(_ed.Page.Id);
        _top = new DockPanel { Margin = new(12, 8, 12, 4), Children = { Docked(Across(_update, _play, _overlayButton, Ui.Button("OBS", () => Panel("obs"), "", "Show your notes live in OBS"), Ui.Button("Export", () => Panel("export"), "go", "Export (Ctrl+E)")), Dock.Right), Across(showSide, _name, _book, more, _saved) } };
        _bar = new Border { Background = Ui.Panel, CornerRadius = new(10), Padding = new(3), Margin = new(12, 0, 12, 8), HorizontalAlignment = HorizontalAlignment.Left, Child = new ToolBar(_ed) };

        // ---- middle and right ----
        _zoom = Ui.Button("100%", () => _canvas.ZoomTo(1), "", "Fit page (Ctrl+0)");
        var zoom = new Border { Background = Ui.Panel, CornerRadius = new(8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(8), Child = Across(Ui.Button("\u2212", () => _canvas.ZoomTo(_canvas.Zoom / 1.4), "", "Zoom out (Ctrl+-)"), _zoom, Ui.Button("+", () => _canvas.ZoomTo(_canvas.Zoom * 1.4), "", "Zoom in (Ctrl++)")) };
        _canvas.ZoomChanged += () => _zoom.Content = $"{Math.Round(_canvas.Zoom * 100)}%"; _zoomBox = zoom;
        _act = Ui.Button("", () => { _toast!.IsVisible = false; _onAct?.Invoke(); }); _act.MinHeight = 32; _act.Foreground = Ui.OnHot; _act.FontWeight = FontWeight.Bold; _msg.Margin = new(0, 6, 8, 6);
        _toast = new Border { Background = Ui.Ink, CornerRadius = new(8), Padding = new(14, 4, 6, 4), Margin = new(0, 0, 0, 14), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, IsVisible = false, Child = new DockPanel { Children = { Docked(_act, Dock.Right), _msg } } };
        _main = new DockPanel { Margin = new(12, 0, 12, 12), Children = { Docked(_right, Dock.Right), new Panel { Children = { _canvas, zoom, _toast } } } };
        Content = new DockPanel { Children = { Docked(_side, Dock.Left), Docked(_top, Dock.Top), Docked(_bar, Dock.Top), _main } };

        // ---- wiring ----
        _toastTimer = new DispatcherTimer(TimeSpan.FromSeconds(4), DispatcherPriority.Background, (_, _) => { _toast.IsVisible = false; _toastTimer!.Stop(); }); _toastTimer.Stop();
        _saveTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => { _saveTimer!.Stop(); _ = Save(); }); _saveTimer.Stop();
        _ed.Dirty += () => { _saved.Text = "Saving"; _saveTimer.Stop(); _saveTimer.Start(); };
        string shown = ""; _ed.Changed += () => { if (_ed.Page.Id != shown) { shown = _ed.Page.Id; _canvas.StopPreview(); _canvas.ZoomTo(1); } Refresh(); };
        _overlay.ModeChanged += () => _overlayButton.Content = _overlay.Mode switch { OverlayMode.Hidden => "Overlay", OverlayMode.View => "Overlay on", _ => "Overlay: drawing" };
        _canvas.PreviewEnded += () => _play.Content = "Preview"; _obs.Changed += () => { if (_open == "obs") Panel("obs", true); };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Bubble); AddHandler(KeyUpEvent, (_, e) => { if (e.Key == Key.Space) _canvas.HoldSpace(false); }); Deactivated += (_, _) => _canvas.HoldSpace(false);
        DragDrop.SetAllowDrop(this, true); DragDrop.AddDropHandler(this, async (_, e) => { foreach (var f in e.DataTransfer.TryGetFiles() ?? []) await AddFile(f); });

        if (OperatingSystem.IsWindows()) { _hot = new Native.Hotkeys(id => Dispatcher.UIThread.Post(() => Pressed((Hot)id))); SetHotkeys(); }
        _canvas.MenuAsked += on => CanvasMenu(on).ShowAt(_canvas, true); Restore();
        _updater.Start(); Refresh(); if (lib.Problems.Count > 0) { foreach (var p in lib.Problems) Log.Write("could not read " + p); Say($"{lib.Problems.Count} page file(s) couldn't be read. They were left alone. See log.txt."); }
    }
    readonly Control _zoomBox; readonly DockPanel _main;

    static T Docked<T>(T c, Dock d) where T : Control { DockPanel.SetDock(c, d); return c; }
    static StackPanel Across(params Control[] c) { var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 }; s.Children.AddRange(c); return s; }

    readonly Button _act, _trash; Action? _onAct;
    public void Say(string s) => Say(s, "", null);
    void Say(string s, string act, Action? then)
    {
        _msg.Text = s; _onAct = then; _act.Content = act; _act.IsVisible = _toast.IsHitTestVisible = then != null; _toast.IsVisible = true;
        _toastTimer.Interval = TimeSpan.FromSeconds(then != null ? 8 : Math.Clamp(s.Length / 14.0, 4, 10)); // longer messages stay longer
        _toastTimer.Stop(); _toastTimer.Start(); }
    void ShowSide(bool on) => _side.IsVisible = on;

    // ---- saving ----
    async Task Save()
    {
        if (_saving) { _saveTimer.Start(); return; }
        _saving = true; var pages = _ed.Pages;
        try { await Task.Run(() => _lib.Save(pages)); if (ReferenceEquals(pages, _ed.Pages)) _saved.Text = "Saved"; }
        catch (Exception e) { Log.Write("save: " + e); _saved.Text = "Not saved"; Say("Your notes couldn't be saved: " + e.Message); _saveTimer.Interval = TimeSpan.FromSeconds(5); _saveTimer.Start(); }
        _saving = false;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e); if (_closing) return;
        _canvas.FinishTyping(); _saveTimer.Stop(); _set.LastPage = _ed.Page.Id; Remember(); _set.Save();
        try { _lib.Save(_ed.Pages); }
        catch (Exception x) { Log.Write("save on close: " + x); if (e.CloseReason != WindowCloseReason.OSShutdown) { e.Cancel = true; Say("Your notes couldn't be saved, so the app stayed open: " + x.Message); return; } }
        _closing = true; _obs.Hide(); if (OperatingSystem.IsWindows()) _hot?.Dispose();
    }

    // ---- window size and place ----
    PixelPoint _spot; Size _was; WindowState _before;
    void Restore()
    {
        if (_set.Place is { Length: 5 } p)
        {
            // Only go back there if the title bar would still be on a monitor.
            var spot = new PixelPoint((int)p[0], (int)p[1]); Width = Math.Max(MinWidth, p[2]); Height = Math.Max(MinHeight, p[3]);
            if (Screens.All.Any(s => s.WorkingArea.Contains(new PixelPoint(spot.X + 80, spot.Y + 20)))) { WindowStartupLocation = WindowStartupLocation.Manual; Position = spot; }
            (_spot, _was) = (spot, new(Width, Height)); if (p[4] == 1) WindowState = WindowState.Maximized;
        }
        // Windows moves a window before it says that it was maximized, so look a moment later.
        void Note() => Dispatcher.UIThread.Post(() => { if (WindowState == WindowState.Normal && !_closing) (_spot, _was) = (Position, ClientSize); }, DispatcherPriority.Background);
        PositionChanged += (_, _) => Note(); SizeChanged += (_, _) => Note(); Opened += (_, _) => Note();
    }
    void Remember() { if (_was.Width > 0) _set.Place = [_spot.X, _spot.Y, _was.Width, _was.Height, WindowState == WindowState.Maximized || WindowState == WindowState.FullScreen && _before == WindowState.Maximized ? 1 : 0]; }
    void FullScreen() { if (WindowState == WindowState.FullScreen) WindowState = _before; else { _before = WindowState; WindowState = WindowState.FullScreen; } }

    // Notes are saved first. The installer waits for this window to close, swaps the files, then opens the new version.
    void InstallUpdate()
    {
        try { _canvas.FinishTyping(); _lib.Save(_ed.Pages); _updater.Install(); Close(); }
        catch (Exception e) { Log.Write("update: " + e); Say("The update couldn't start: " + e.Message); }
    }

    // ---- hotkeys ----
    void SetHotkeys()
    {
        if (!OperatingSystem.IsWindows() || _hot is null) return;
        _hot.Set(_set.Keys.Select(k => ((int)k.Key, k.Value.Mods, k.Value.Key)).ToArray(), taken => Dispatcher.UIThread.Post(() =>
        {
            _taken.Clear(); _taken.UnionWith(taken.Select(t => (Hot)t));
            if (taken.Count > 0) Say($"Another program already uses {string.Join(" and ", taken.Select(t => _set.Keys[(Hot)t]))}. Pick a different hotkey in Settings.");
            if (_open == "settings") Panel("settings", true);
        }));
    }

    void Pressed(Hot h)
    {
        switch (h)
        {
            case Hot.Overlay: _overlay.Toggle(); break;
            case Hot.Draw: _overlay.ToggleDraw(); break;
            case Hot.Screenshot: _ = Screenshot(); break;
            case Hot.Obs: _obs.Toggle(); break;
        }
    }

    // ---- pictures ----
    readonly Dictionary<string, Bitmap?> _pictures = new(), _thumbs = new();
    Bitmap? Picture(string file) => Cached(_pictures, file, 1920, 12);
    Bitmap? Cached(Dictionary<string, Bitmap?> d, string file, int width, int keep)
    {
        if (d.TryGetValue(file, out var b)) return b;
        if (d.Count >= keep) d.Remove(d.Keys.First());
        try { using var s = File.OpenRead(_lib.PicturePath(file)); b = Bitmap.DecodeToWidth(s, width); } catch (Exception e) { Log.Write("picture: " + e.Message); }
        return d[file] = b;
    }

    static PagePicture Placed(string file, PixelSize p, bool fill)
    {
        double f = Math.Min(Sheet.W / p.Width, Sheet.H / p.Height); if (!fill) f = Math.Min(f * .7, 1.5);
        double w = p.Width * f, h = p.Height * f; return new PagePicture { File = file, W = w, H = h, X = (Sheet.W - w) / 2, Y = (Sheet.H - h) / 2 };
    }

    async Task Screenshot()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            if (Target.Now(this, _set.OverlayScreen) is not { } pick) return; var a = pick.Where.Area; var r = new Native.RECT { Left = a.X, Top = a.Y, Right = a.Right, Bottom = a.Bottom }; bool aside = await _overlay.StepAside();
            var name = Sheet.NewId() + ".png"; var size = new PixelSize(r.Width, r.Height);
            bool ok = await Task.Run(() =>
            {
                if (!OperatingSystem.IsWindows() || Native.Grab(r) is not { } px) return false;
                unsafe { fixed (byte* p = px) { using var b = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, (nint)p, size, new Vector(96, 96), r.Width * 4); b.Save(_lib.PicturePath(name), new PngBitmapEncoderOptions()); } }
                return true;
            });
            if (aside) _overlay.ApplyPrivacy();
            if (!ok) { Say("Windows wouldn't let the screen be copied."); return; }
            _ed.AddPage("Screenshot " + DateTime.Now.ToString("t"), Placed(name, size, true)); Say("Screenshot saved to a new page.");
        }
        catch (Exception e) { Log.Write("screenshot: " + e); Say("The screenshot failed: " + e.Message); }
    }

    async Task AddPicture(Bitmap b)
    {
        var name = Sheet.NewId() + ".png"; await Task.Run(() => b.Save(_lib.PicturePath(name), new PngBitmapEncoderOptions())); _ed.Add(Placed(name, b.PixelSize, false));
    }

    async Task AddFile(IStorageItem f)
    {
        var path = f.TryGetLocalPath(); if (path is null) return;
        try
        {
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) { var p = Library.ReadWebBackup(await File.ReadAllTextAsync(path)); _ed.AddPages(p); Say($"Imported {p.Length} page{(p.Length == 1 ? "" : "s")}."); }
            else { using var b = new Bitmap(path); await AddPicture(b); }
        }
        catch (Exception e) { Log.Write("import: " + e); Say("That file couldn't be opened."); }
    }

    async void Import()
    {
        var f = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Import a picture or backup", FileTypeFilter = [new FilePickerFileType("Backups and pictures") { Patterns = ["*.json", "*.png", "*.jpg", "*.jpeg", "*.webp"] }] });
        foreach (var x in f) await AddFile(x);
    }

    // ---- keyboard and clipboard ----
    const string ClipTag = "ink-notebook-app:";
    record Clipped(Stroke[] Strokes, PagePicture[] Pictures);

    async void OnKey(object? s, KeyEventArgs e)
    {
        if (e.Source is TextBox || _canvas.Typing || e.Handled) return;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Alt)) // Shift may be down: that's how some keyboards type a plus
        {
            if (e.Key is Key.OemPlus or Key.Add) { e.Handled = true; _canvas.ZoomTo(_canvas.Zoom * 1.4); return; }
            if (e.Key is Key.OemMinus or Key.Subtract) { e.Handled = true; _canvas.ZoomTo(_canvas.Zoom / 1.4); return; }
        }
        if (e.KeyModifiers == KeyModifiers.Control)
            switch (e.Key)
            {
                case Key.C or Key.X when _ed.Selected.Count > 0: e.Handled = true; await CopyPicked(e.Key == Key.X); return;
                case Key.E: e.Handled = true; Panel("export"); return;
                case Key.OemComma: e.Handled = true; Panel("settings"); return;
                case Key.V: e.Handled = true; await Paste(); return;
                case Key.N: e.Handled = true; _ed.AddPage(); return;
                case Key.F: e.Handled = true; ShowSide(true); _find.Focus(); return;
                case Key.D0 or Key.NumPad0: e.Handled = true; _canvas.ZoomTo(1); return;
            }
        if (e.KeyModifiers == KeyModifiers.None)
        {
            if (e.Key == Key.Space && e.Source is not Avalonia.Controls.Button) { e.Handled = true; _canvas.HoldSpace(true); return; }
            if (e.Key == Key.F) { e.Handled = true; Clean(_top.IsVisible); return; }
            if (e.Key == Key.F1) { e.Handled = true; ShowKeys(); return; }
            if (e.Key == Key.F2) { e.Handled = true; RenamePage(_ed.Page.Id); return; }
            if (e.Key == Key.F11) { e.Handled = true; FullScreen(); return; }
            if (e.Key == Key.Escape)
            {
                // One thing at a time, from the smallest to the largest.
                e.Handled = true; if (_canvas.Cancel()) return;
                if (_ed.Selected.Count > 0) { _ed.Selected.Clear(); _ed.Touch(); } else if (!_top.IsVisible) Clean(false); else if (_open != "") Panel(_open); else if (WindowState == WindowState.FullScreen) FullScreen();
                return;
            }
        }
        if (Keys.Tools(e, _ed)) e.Handled = true;
    }

    bool _sideWas = true, _rightWas;
    void Clean(bool on)
    {
        if (on) { _sideWas = _side.IsVisible; _rightWas = _right.IsVisible; _side.IsVisible = _right.IsVisible = false; } else { _side.IsVisible = _sideWas; _right.IsVisible = _rightWas; }
        _top.IsVisible = _bar.IsVisible = _zoomBox.IsVisible = !on; _main.Margin = on ? default : new(12, 0, 12, 12); _canvas.Bare = on; _ed.Selected.Clear(); _ed.Touch();
    }

    void ShowKeys() => _ = Shortcuts.Window(_set).ShowDialog(this);
    async void RenamePage(string id) { if (_ed.Pages.FirstOrDefault(p => p.Id == id) is { } p && await Ui.Ask(this, "Rename page", p.Name) is { } n && _ed.Pages.FirstOrDefault(x => x.Id == id) is { } now) _ed.Change(now with { Name = n }); }

    static MenuItem It(string t, Action a, string key = "", bool on = true) { var i = new MenuItem { Header = t, IsEnabled = on, InputGesture = key == "" ? null : KeyGesture.Parse(key) }; i.Click += (_, _) => a(); return i; }
    static MenuFlyout Menu(params Control[] items) { var m = new MenuFlyout(); foreach (var i in items) m.Items.Add(i); return m; }

    MenuFlyout CanvasMenu(bool on) => on
        ? Menu(It("Cut", () => _ = CopyPicked(true), "Ctrl+X"), It("Copy", () => _ = CopyPicked(false), "Ctrl+C"), It("Duplicate", () => _ed.Paste(_ed.Picked.ToArray(), _ed.PickedPictures.ToArray(), 40), "Ctrl+D"), new Separator(),
            It("Bring to front", () => _ed.Arrange(true)), It("Send to back", () => _ed.Arrange(false)), new Separator(), It("Delete", _ed.DeleteSelected, "Delete"))
        : Menu(It("Paste", () => _ = Paste(), "Ctrl+V"), It("Select all", _ed.PickAll, "Ctrl+A", _ed.Page.Strokes.Length + _ed.Page.Pictures.Length > 0), new Separator(), It("Insert picture...", Import), PaperMenu(_ed.Page), It("Fit page", () => _canvas.ZoomTo(1), "Ctrl+D0", _canvas.Zoom > 1));

    async Task CopyPicked(bool cut) { var c = new Clipped(_ed.Picked.ToArray(), _ed.PickedPictures.ToArray()); if (cut) _ed.DeleteSelected(); await Copy(ClipTag + JsonSerializer.Serialize(c, Library.Json)); }
    async Task Copy(string text) { if (Clipboard is { } c) await c.SetTextAsync(text); }

    async Task Paste()
    {
        if (Clipboard is not { } c) return;
        try
        {
            var t = await c.TryGetTextAsync();
            if (t?.StartsWith(ClipTag) == true) { var o = JsonSerializer.Deserialize<Clipped>(t[ClipTag.Length..], Library.Json)!; _ed.Paste(o.Strokes ?? [], o.Pictures ?? [], 40); return; }
            if (string.IsNullOrWhiteSpace(t)) { if (await c.TryGetBitmapAsync() is { } b) await AddPicture(b); return; }
            var p = Make.Plain(t); if (p.Length > 600) p = p[..600];
            _ed.Add(Make.Text(p, 120, 120, Editor.TextSizes[_ed.Size], _ed.Color, Editor.TextWidths[_ed.Size]));
        }
        catch (Exception e) { Log.Write("paste: " + e); Say("That couldn't be pasted."); }
    }

    // ---- sidebar ----
    class Thumb : Control
    {
        readonly Page _p; readonly Func<string, Bitmap?> _pic;
        public Thumb(Page p, Func<string, Bitmap?> pic) { (_p, _pic) = (p, pic); Width = 72; Height = 40.5; ClipToBounds = true; }
        static readonly IBrush Board = new SolidColorBrush(Color.Parse("#151617"));
        public override void Render(DrawingContext c)
        {
            c.FillRectangle(Board, new Rect(Bounds.Size)); using var v = c.PushTransform(Matrix.CreateScale(Width / Sheet.W, Width / Sheet.W));
            foreach (var i in _p.Pictures) if (_pic(i.File) is { } b) c.DrawImage(b, new Rect(i.X, i.Y, i.W, i.H));
            foreach (var s in _p.Strokes) InkCanvas.Draw(c, s, 20);
        }
    }

    void Refresh()
    {
        Title = _ed.Page.Name + " - InkPad"; _name.Text = _ed.Page.Name; _book.Text = _ed.Page.Book; if (!_canvas.Playing) _play.Content = "Preview"; List(); if (_open == "export") Stats();
    }

    static string When(long ms) { var d = DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime; return d.Date == DateTime.Today ? d.ToString("t") : d.ToString(d.Year == DateTime.Today.Year ? "MMM d" : "MMM d, yyyy"); }

    // Rebuilding the list draws every thumbnail again, which made each finished stroke stutter.
    // So when only the ink on a page changed, wait until drawing pauses.
    DispatcherTimer? _listLater; string _shape = "";
    void List()
    {
        var shape = string.Join("|", _ed.Pages.Select(p => $"{p.Id}{p.Name}{p.Book}{p.Pinned}{p.Trashed}{p.Order}")) + _ed.Page.Id + _find.Text + _bin;
        if (shape != _shape || _listed is null) { _shape = shape; _listLater?.Stop(); ListNow(); return; }
        if (_listLater is null) { _listLater = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) }; _listLater.Tick += (_, _) => { _listLater.Stop(); ListNow(); }; }
        _listLater.Stop(); _listLater.Start();
    }

    void ListNow()
    {
        var q = _find.Text?.Trim() ?? ""; var key = $"{_ed.Page.Id}|{q}|{_bin}"; if (ReferenceEquals(_listed, _ed.Pages) && key == _listKey) return;
        (_listed, _listKey) = (_ed.Pages, key); _list.Children.Clear();
        var all = _ed.Pages.Where(p => p.Trashed != 0 == _bin && (q == "" || p.Matches(q))).ToList();
        _rows.Clear(); int gone = _ed.Pages.Count(p => p.Trashed != 0); _trash.Content = _bin ? "Back to notes" : gone > 0 ? $"Trash ({gone})" : "Trash";
        void Head(string t, Button? b = null) { var d = new DockPanel { Margin = new(8, 8, 0, 2), MinHeight = 32 }; if (b != null) { b.MinHeight = 32; b.FontSize = 13; b.Foreground = Ui.Soft; b.Padding = new(8, 0); d.Children.Add(Docked(b, Dock.Right)); } var x = Ui.Text(t, 14, Ui.Soft, true); x.TextWrapping = TextWrapping.NoWrap; x.TextTrimming = TextTrimming.CharacterEllipsis; d.Children.Add(x); _list.Children.Add(d); }
        void Empty(string t) { var x = Ui.Text(t, 14, Ui.Soft); x.Margin = new(8, 12); _list.Children.Add(x); }

        if (_bin)
        {
            Head("Trash", all.Count == 0 ? null : Ui.Button("Empty", EmptyTrash)); foreach (var p in all) _list.Children.Add(Row(p, q)); if (all.Count == 0) Empty("Trash is empty."); return;
        }
        var pins = all.Where(p => p.Pinned).ToList(); if (pins.Count > 0) { Head("Pinned"); foreach (var p in pins) _list.Children.Add(Row(p, q)); }
        foreach (var g in all.Where(p => !p.Pinned).GroupBy(p => p.Book)) { bool shut = q == "" && _set.Folded.Contains(g.Key); _list.Children.Add(BookHead(g.Key, g.Count(), shut)); if (!shut) foreach (var p in g) _list.Children.Add(Row(p, q)); }
        if (all.Count == 0) Empty("Nothing matches. Search covers page names and typed notes, not handwriting.");
    }

    // A notebook's heading: click to fold it, right-click or the dots for its menu.
    Control BookHead(string book, int pages, bool shut)
    {
        var name = Ui.Text(book, 14, Ui.Soft, true); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
        var arrow = Ui.Icon(shut ? "shut" : "open"); arrow.Width = arrow.Height = 14; arrow.Margin = new(0, 0, 6, 0);
        var fold = Ui.Button(new DockPanel { Children = { Docked(arrow, Dock.Left), Docked(Ui.Text(shut ? pages.ToString() : "", 13, Ui.Soft), Dock.Right), name } }, () => { if (!_set.Folded.Remove(book)) _set.Folded.Add(book); _set.Save(); _listed = null; List(); });
        AutomationProperties.SetName(fold, (shut ? "Open " : "Close ") + book); fold.MinHeight = 32; fold.Padding = new(4, 0, 8, 0); fold.HorizontalAlignment = fold.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        MenuFlyout Actions() => Menu(It("New page here", () => { _set.Folded.Remove(book); _ed.AddPage(book: book); }),
            It("Rename notebook...", async () => { if (await Ui.Ask(this, "Rename notebook", book) is { } n) { if (_set.Folded.Remove(book)) _set.Folded.Add(n); _ed.RenameBook(book, n); } }), new Separator(),
            It("Move notebook to trash", () => ToTrash(_ed.Pages.Where(p => p.Book == book && p.Trashed == 0).Select(p => p.Id).ToArray())));
        var more = Ui.IconButton("more", "Notebook menu", () => { }); more.Width = 32; more.MinHeight = 32; more.Click += (_, _) => Actions().ShowAt(more); fold.ContextFlyout = Actions();
        return new DockPanel { Margin = new(0, 8, 0, 2), Children = { Docked(more, Dock.Right), fold } };
    }

    void ToTrash(string[] ids)
    {
        if (ids.Length == 0) return; var open = _ed.Page.Id; _ed.Trash(ids, true);
        Say(ids.Length == 1 ? "Page moved to trash." : $"{ids.Length} pages moved to trash.", "Undo", () => { _ed.Trash(ids, false); _ed.Open(open); });
    }
    async void DeleteForever(Page p) { if (await Ui.Confirm(this, "Delete this page?", $"\"{p.Name}\" is deleted for good once you close the app. Until then, Undo brings it back.", "Delete")) _ed.DeleteForever(p.Id); }

    // ---- dragging pages into a new order ----
    readonly List<(Button B, string Id)> _rows = new(); (string Id, Point At, bool On)? _pull; (string Id, bool After)? _drop;
    readonly Border _mark = new() { Height = 2, Background = Ui.Hot, VerticalAlignment = VerticalAlignment.Top, IsVisible = false, IsHitTestVisible = false }; // where the page would land
    void Draggable(Button b, string id)
    {
        void Clear() { _mark.IsVisible = false; _drop = null; }
        void End(bool ok)
        {
            var (p, d) = (_pull, _drop); _pull = null; b.Opacity = 1; Clear(); if (!ok || p is not { On: true } || d is not { } to) return;
            Dispatcher.UIThread.Post(() => { if (_ed.Pages.FirstOrDefault(x => x.Id == id) is { } me && _ed.Pages.FirstOrDefault(x => x.Id == to.Id) is { } by) _ed.Place(me, by, to.After); });
        }
        b.AddHandler(PointerPressedEvent, (_, e) => { if (e.GetCurrentPoint(b).Properties.IsLeftButtonPressed) _pull = (id, e.GetPosition(_list), false); }, RoutingStrategies.Tunnel);
        b.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (_pull is not { } p || p.Id != id) return; var at = e.GetPosition(_list); if (!p.On && Math.Abs(at.Y - p.At.Y) < 8) return;
            _pull = p with { On = true }; b.Opacity = .5; Clear();
            foreach (var (r, to) in _rows)
            {
                if (to == id || r.TranslatePoint(default, _list) is not { } o || at.Y < o.Y || at.Y >= o.Y + r.Bounds.Height) continue; bool after = at.Y > o.Y + r.Bounds.Height / 2;
                _mark.Margin = new(0, o.Y + (after ? r.Bounds.Height : 0) - 1, 0, 0); _mark.IsVisible = true; _drop = (to, after); break;
            }
        }, RoutingStrategies.Tunnel);
        b.AddHandler(PointerReleasedEvent, (_, _) => End(true), RoutingStrategies.Tunnel); b.PointerCaptureLost += (_, _) => End(false);
    }

    async void EmptyTrash() { int n = _ed.Pages.Count(p => p.Trashed != 0); if (await Ui.Confirm(this, "Empty the trash?", $"This deletes {n} page{(n == 1 ? "" : "s")} for good once you close the app. Until then, Undo brings them back.", "Empty trash")) _ed.EmptyTrash(); }

    Control Row(Page p, string q)
    {
        var name = Ui.Text(p.Name, 14, null, true); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
        int at = q == "" ? -1 : p.TypedText.IndexOf(q, StringComparison.OrdinalIgnoreCase); var t = p.TypedText.Replace('\n', ' ');
        var sub = Ui.Text(at >= 0 ? t[Math.Max(0, at - 12)..Math.Min(t.Length, at + 40)] : When(p.Edited), 13, Ui.Soft); sub.TextWrapping = TextWrapping.NoWrap; sub.TextTrimming = TextTrimming.CharacterEllipsis;
        var b = Ui.Button(new DockPanel { Children = { Docked(new Border { Child = new Thumb(p, f => Cached(_thumbs, f, 144, 200)), CornerRadius = new(4), ClipToBounds = true, Margin = new(0, 0, 10, 0) }, Dock.Left), new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, sub } } } }, () => { if (!_bin) _ed.Open(p.Id); });
        if (!_bin) { _rows.Add((b, p.Id)); Draggable(b, p.Id); }
        b.HorizontalAlignment = HorizontalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Padding = new(8, 6); b.Focusable = false; if (p.Id == _ed.Page.Id) b.Background = Ui.Panel;
        b.ContextFlyout = PageMenu(p);
        if (_bin) return new DockPanel { Children = { Docked(Ui.Button("Restore", () => _ed.Trash([p.Id], false)), Dock.Right), b } };
        return b;
    }

    // Menus are built from a page as it was when the list was drawn, so each action looks up the current one first.
    MenuFlyout PageMenu(Page was)
    {
        Page Now() => _ed.Pages.FirstOrDefault(p => p.Id == was.Id) ?? _ed.Page; var m = new MenuFlyout();
        if (was.Trashed != 0) { m.Items.Add(It("Restore", () => _ed.Trash([was.Id], false))); m.Items.Add(It("Delete for good...", () => DeleteForever(was))); return m; }
        m.Items.Add(It("Rename...", () => RenamePage(was.Id), "F2"));
        m.Items.Add(It("Duplicate", () => _ed.Duplicate(Now()))); m.Items.Add(It(was.Pinned ? "Unpin" : "Pin", () => _ed.Change(Now() with { Pinned = !was.Pinned })));
        var move = new MenuItem { Header = "Move to notebook" };
        foreach (var b in _ed.Pages.Where(p => p.Trashed == 0).Select(p => p.Book).Distinct().Where(b => b != was.Book)) move.Items.Add(It(b.Replace("_", "__"), () => _ed.Change(Now() with { Book = b })));
        move.Items.Add(It("New notebook...", async () => { if (await Ui.Ask(this, "New notebook", "") is { } n) _ed.Change(Now() with { Book = n }); })); m.Items.Add(move);
        m.Items.Add(It("Move up", () => _ed.Move(Now(), -1))); m.Items.Add(It("Move down", () => _ed.Move(Now(), 1)));
        m.Items.Add(new Separator()); m.Items.Add(PaperMenu(was)); m.Items.Add(new Separator()); m.Items.Add(It("Move to trash", () => ToTrash([was.Id]))); return m;
    }

    MenuItem PaperMenu(Page was)
    {
        var m = new MenuItem { Header = "Paper" };
        foreach (var k in Enum.GetValues<Paper>()) { var i = It(k.ToString(), () => { if (_ed.Pages.FirstOrDefault(p => p.Id == was.Id) is { } now) _ed.Change(now with { Paper = k }); }); i.ToggleType = MenuItemToggleType.Radio; i.IsChecked = was.Paper == k; m.Items.Add(i); }
        return m;
    }

    // ---- right-hand panels ----
    static readonly (string Name, int Rate, int Scale)[] Rates = [("23.976", 24000, 1001), ("24", 24, 1), ("25", 25, 1), ("29.97", 30000, 1001), ("30", 30, 1), ("50", 50, 1), ("59.94", 60000, 1001), ("60", 60, 1)];
    static readonly (string Name, int W, int H)[] Sizes = [("1080p", 1920, 1080), ("1440p", 2560, 1440), ("4K", 3840, 2160)];
    static ComboBox Pick(int at, params string[] items) => new() { ItemsSource = items, SelectedIndex = at, Width = 150 };
    readonly ComboBox _scope = Pick(0, "This page", "Selected only"), _pace = Pick(0, "As I drew it", "Even pace"), _fps = Pick(7, Rates.Select(r => r.Name).ToArray()), _size = Pick(0, Sizes.Select(s => s.Name).ToArray());
    readonly NumericUpDown _secs = new() { Minimum = .5m, Maximum = 600, Increment = .5m, Value = 6, FormatString = "0.0", Width = 150, ShowButtonSpinner = false }, _hold = new() { Minimum = 0, Maximum = 600, Increment = 1, Value = 5, FormatString = "0.0", Width = 150, ShowButtonSpinner = false };
    readonly TextBlock _stats = Ui.Text(""); readonly Button _video, _send; readonly ResolveLink _resolve; bool _advanced, _sending; bool _ownSecs, _settingSecs, _exportReady; CancellationTokenSource? _rendering;

    Stroke[] Chosen() => _scope.SelectedIndex == 1 ? _ed.Picked.ToArray() : _ed.Page.Strokes;
    bool Even => _pace.SelectedIndex == 1; double Secs => (double)(_secs.Value ?? 6); (string Name, int Rate, int Scale) Fps => Rates[Math.Max(0, _fps.SelectedIndex)];

    void Panel(string which, bool keep = false)
    {
        if (!keep && _open == which) { _open = ""; _right.IsVisible = false; _right.Child = null; return; }
        _open = which; _right.Child = null; _right.Child = new ScrollViewer { Content = new Border { Padding = new(16), Child = which switch { "export" => ExportPanel(), "obs" => ObsPanel(), _ => SettingsPanel() } } }; _right.IsVisible = true;
    }

    StackPanel Stack(string title, params Control[] c) { var s = new StackPanel { Spacing = 8 }; foreach (var b in c.OfType<Button>()) b.HorizontalAlignment = HorizontalAlignment.Stretch; s.Children.Add(new DockPanel { Children = { Docked(Ui.IconButton("close", "Close (Esc)", () => { if (_open != "") Panel(_open); }), Dock.Right), Ui.Text(title, 19, null, true) } }); s.Children.AddRange(c); return s; }
    static Button Wide(string text, Action click) { var b = Ui.Button(text, click, "wide"); b.HorizontalAlignment = HorizontalAlignment.Stretch; return b; }
    static Control Free(Control c) { (c.Parent as Panel)?.Children.Remove(c); return c; } // lets a control be reused when its panel is opened again

    void Stats()
    {
        var l = Chosen(); if (!_ownSecs && l.Length > 0) { _settingSecs = true; _secs.Value = (decimal)Math.Clamp(Math.Round(Timing.Of(l, Even).Ms / 1000) / 2, 1, 12); _settingSecs = false; }
        _stats.Text = l.Length == 0 ? "No strokes chosen." : $"{l.Length} stroke{(l.Length == 1 ? "" : "s")}";
    }

    Control ExportPanel()
    {
        if (!_exportReady)
        {
            _exportReady = true; _secs.ValueChanged += (_, _) => { if (!_settingSecs) _ownSecs = true; }; _scope.SelectionChanged += (_, _) => { _ownSecs = false; Stats(); }; _pace.SelectionChanged += (_, _) => Stats();
        }
        if (_rendering == null) _scope.SelectedIndex = _ed.Picked.Any() ? 1 : 0; Stats();
        // The one button most people need, and everything else folded away.
        var more = new StackPanel { Spacing = 8, IsVisible = _advanced }; Button fold = null!;
        fold = Ui.Button(_advanced ? "Hide advanced" : "Advanced", () => { _advanced = more.IsVisible = !_advanced; fold.Content = _advanced ? "Hide advanced" : "Advanced"; }, "wide");
        _video.HorizontalAlignment = HorizontalAlignment.Stretch;
        more.Children.AddRange([Ui.Row("Timing", Free(_pace)), Ui.Row("Writing, seconds", Free(_secs)),
            Ui.Section("Paste it yourself"), Ui.Text("If Send to Resolve doesn't work, copy the same nodes and paste them in Fusion. Connect the last one to MediaOut1. If an Open File window appears, press Cancel.", 13, Ui.Soft), Ui.Row("Timeline fps", Free(_fps)), Wide("Copy for Fusion", CopyFusion),
            Ui.Section("Finished video"), Ui.Text("A see-through clip for other editors. Uses the fps above.", 13, Ui.Soft), Ui.Row("Hold at end, seconds", Free(_hold)), Ui.Row("Size", Free(_size)), Free(_video),
            Ui.Section("Files"), Wide("Save PNG", () => SaveAs("png")), Wide("Save SVG", () => SaveAs("svg")), Wide("Open exports folder", () => _ = Launcher.LaunchDirectoryInfoAsync(Directory.CreateDirectory(_lib.Exports)))]);
        return Stack("Export", Ui.Row("Strokes", Free(_scope)), Free(_stats), (Button)Free(_send),
            Ui.Text("Puts the page on your timeline at the playhead, on a free track above your clips. Style each color in Fusion, or the whole clip on the Edit page.", 13, Ui.Soft), fold, more);
    }

    string SafeName => string.Concat(_ed.Page.Name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Trim() is { Length: > 0 } n ? n : "Notes";

    // Always a new file. Writing over one that's already in an edit would change that edit.
    string NewExport(string ext) { Directory.CreateDirectory(_lib.Exports); for (int i = 1; ; i++) { var f = Path.Combine(_lib.Exports, SafeName + (i == 1 ? "" : " " + i) + ext); if (!File.Exists(f)) return f; } }

    async void SaveVideo()
    {
        if (_rendering != null) { _rendering.Cancel(); return; }
        var l = Chosen(); if (l.Length == 0) { Say("There's nothing to export."); return; }
        var z = Sizes[Math.Max(0, _size.SelectedIndex)]; var o = new VideoOptions { Width = z.W, Height = z.H, Rate = Fps.Rate, Scale = Fps.Scale, Seconds = Secs, Hold = (double)(_hold.Value ?? 5), Even = Even };
        var file = NewExport(".mov"); _rendering = new(); var stop = _rendering.Token; int shown = -1;
        try
        {
            _video.Content = "Starting";
            await Task.Run(() => InkVideo.Save(file, l, o, p => { int n = (int)(p * 100); if (n != shown) { shown = n; Dispatcher.UIThread.Post(() => { if (_rendering != null) _video.Content = $"{n}%  (press to cancel)"; }); } }, stop));
            Say($"Saved {Path.GetFileName(file)}."); await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(_lib.Exports));
        }
        catch (OperationCanceledException) { Say("Export canceled."); }
        catch (Exception e) { Log.Write("video: " + e); Say("The video couldn't be saved: " + e.Message); }
        _rendering = null; _video.Content = "Save video";
    }

    // Named so Resolve can't take it for an image sequence, which it does when a file name ends in a number.
    string NewMap() => NewExport(" lines.png");

    async void SendToResolve()
    {
        if (_sending) return; var l = Chosen(); if (l.Length == 0) { Say("There's nothing to send."); return; }
        _sending = true; string? map = null;
        try
        {
            map = NewMap(); await _resolve.Send(_ed.Page.Name, l, Even, Secs, map, step => _send.Content = step + "...");
            bool news = false; try { news = ResolveLink.InstallEffects(); } catch (Exception e) { Log.Write("effects: " + e.Message); }
            Say(news ? "On your timeline. Ink Chalk and Ink Wobble will be in Resolve's Effects after you restart it." : "On your timeline, at the playhead.");
        }
        catch (Exception e)
        {
            if (e is not ResolveLink.Trouble) Log.Write("send: " + e); try { if (map != null) File.Delete(map); } catch { }
            Say(e is ResolveLink.Trouble ? e.Message : "That couldn't be sent: " + e.Message);
        }
        _sending = false; _send.Content = "Send to Resolve";
    }

    async void CopyFusion()
    {
        var l = Chosen(); if (l.Length == 0) { Say("There's nothing to export."); return; }
        try
        {
            bool even = Even; var file = NewMap(); double secs = Secs, fps = (double)Fps.Rate / Fps.Scale;
            await Copy((await Task.Run(() => Export.Fusion(file, InkMap.Save(file, l, even, 1920, 1080), secs, fps, InkMap.Length(l, 1920)))).Text); Say("Copied. Paste in Fusion and connect the last node to MediaOut1.");
        }
        catch (Exception e) { Log.Write("fusion: " + e); Say("That couldn't be copied: " + e.Message); }
    }

    async void SaveAs(string ext)
    {
        var l = Chosen(); if (l.Length == 0) { Say("There's nothing to export."); return; }
        var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = SafeName + "." + ext, DefaultExtension = ext }); if (f is null) return;
        try
        {
            await using var o = await f.OpenWriteAsync(); if (o.CanSeek) o.SetLength(0);
            if (ext == "png") { using var b = new RenderTargetBitmap(new PixelSize(1920, 1080)); using (var c = b.CreateDrawingContext()) foreach (var s in l) InkCanvas.Draw(c, s); b.Save(o, new PngBitmapEncoderOptions()); }
            else await o.WriteAsync(System.Text.Encoding.UTF8.GetBytes(Export.Svg(l)));
            Say("Saved " + f.Name);
        }
        catch (Exception e) { Log.Write("export: " + e); Say("That file couldn't be saved: " + e.Message); }
    }

    void TogglePreview() { if (_canvas.Playing) { _canvas.StopPreview(); return; } var l = Chosen(); if (l.Length == 0) { Say("Nothing to preview yet."); return; } Stats(); _play.Content = "Stop"; _canvas.Play(l, Even, Secs); }

    Control ObsPanel()
    {
        var board = new CheckBox { IsChecked = _set.ObsBoard }; board.IsCheckedChanged += (_, _) => { _set.ObsBoard = board.IsChecked == true; _set.Save(); _obs.Send(); };
        if (!_set.ObsOn) return Stack("Live in OBS", Ui.Text("Shows your notes in OBS as you draw, as ink on a transparent background."), Ui.Button("Turn on", () => { try { _obs.Start(); } catch (Exception e) { Log.Write("obs: " + e); Say("That didn't work: " + e.Message); } Panel("obs", true); }, "go"));
        return Stack("Live in OBS", Ui.Button(_obs.Shown ? "Hide notes in OBS" : "Show notes in OBS", _obs.Toggle, "go"), Ui.Text($"Hotkey: {_set.Keys[Hot.Obs]}", 14, Ui.Soft), Ui.Row("Dark board behind the ink", board),
            Ui.Section("Set up OBS once"), Ui.Text("1. Add a Browser source and check Local file.\n2. Choose the file below.\n3. Set width to 1920 and height to 1080."), new SelectableTextBlock { Text = _obs.PageFile, TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = Ui.Ink },
            Ui.Button("Open its folder", () => _ = Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(_lib.Obs)), "wide"));
    }

    Control SettingsPanel()
    {
        var names = new Dictionary<Hot, string> { [Hot.Overlay] = "Show or hide overlay", [Hot.Draw] = "Draw on overlay", [Hot.Screenshot] = "Screenshot to new page", [Hot.Obs] = "Show or hide in OBS" };
        var opacity = new Slider { Minimum = 20, Maximum = 100, Value = _set.OverlayOpacity * 100, Width = 150 }; opacity.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) { _set.OverlayOpacity = opacity.Value / 100; _overlay.Restyle(); } }; opacity.LostFocus += (_, _) => _set.Save();
        var priv = new CheckBox { IsChecked = _set.PrivateOverlay }; priv.IsCheckedChanged += (_, _) => { _set.PrivateOverlay = priv.IsChecked == true; _set.Save(); _overlay.ApplyPrivacy(); };
        var s = Stack("Settings", Ui.Section("Hotkeys"));
        foreach (var (h, n) in names) s.Children.Add(Ui.Row(n + (_taken.Contains(h) ? " (in use)" : ""), ChordButton(h)));
        double[] reach = [6, Curve.UsualSmooth, 18]; var smooth = Pick(Math.Max(0, Array.IndexOf(reach, _set.Smoothing)), "Light", "Normal", "Strong"); smooth.SelectionChanged += (_, _) => { _set.Smoothing = _ed.Smooth = reach[Math.Max(0, smooth.SelectedIndex)]; _set.Save(); };
        var all = Target.Monitors(this); var where = Pick(1 + all.ToList().FindIndex(m => m.Key == _set.OverlayScreen), all.Select(m => $"{m.Name}{(m.Main && all.Count > 1 ? " (main)" : "")}, {m.Area.Width} x {m.Area.Height}").Prepend("The game's monitor").ToArray()); where.Width = 190;
        var found = Ui.Text("", 13, Ui.Soft); void Tell() { var p = Target.Now(this, _set.OverlayScreen); found.Text = p == null ? "" : p.Chosen ? "Stays there whatever you're playing. Screenshots come from there too." : p.Game != null ? $"Game found: {p.Game}{(all.Count > 1 ? $" ({p.Where.Name.ToLowerInvariant()})" : "")}" : "No game open right now. It looks again every time you open the overlay."; }
        where.SelectionChanged += (_, _) => { _set.OverlayScreen = where.SelectedIndex > 0 ? all[where.SelectedIndex - 1].Key : ""; _set.Save(); _overlay.Follow(); Tell(); }; Tell();
        s.Children.AddRange([Ui.Text("Click one, then press the new keys.", 13, Ui.Soft), Ui.Section("Drawing"), Ui.Row("Line smoothing", smooth), Ui.Section("Overlay"), Ui.Row("Show it on", where), found, Ui.Row("Ink strength", opacity), Ui.Row("Hide from recordings", priv), Ui.Text("You see the overlay, but OBS and screenshots don't.", 13, Ui.Soft), Ui.Text("Games need to run borderless or windowed for the overlay to show.", 13, Ui.Soft),
            Ui.Section("Files"), Wide("Open notes folder", () => _ = Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(_lib.Root))), Wide("Import a picture or backup...", Import),
            Ui.Section("Help"), Wide("Keyboard shortcuts (F1)", ShowKeys),
            Ui.Section("Version " + Updater.Version), Ui.Text(_updater.Status, 13, Ui.Soft)]);
        if (_updater.Ready != null) s.Children.Add(Ui.Button("Install update", InstallUpdate, "wide")); else if (Updater.Repo != "") s.Children.Add(Ui.Button("Check for updates", () => _ = _updater.Check(), "wide"));
        return s;
    }

    Button ChordButton(Hot h)
    {
        Button b = null!; b = Ui.Button(_set.Keys[h].ToString(), () => b.Content = "Press keys", "wide"); b.HorizontalAlignment = HorizontalAlignment.Right; b.MinWidth = 130;
        b.LostFocus += (_, _) => b.Content = _set.Keys[h].ToString();
        b.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (b.Content as string != "Press keys") return; e.Handled = true; if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;
            if (e.Key == Key.Escape) { b.Content = _set.Keys[h].ToString(); return; }
            if (Settings.Chord.From(e.Key == Key.System ? Key.None : e.Key, e.KeyModifiers) is not { } c) { Say("Use two of Ctrl, Alt and Shift plus a letter or number, or one of them plus an F key."); return; }
            if (_set.Keys.Any(k => k.Key != h && k.Value == c)) { Say($"{c} is already one of your hotkeys."); return; }
            _set.Keys[h] = c; _set.Save(); SetHotkeys(); Panel("settings", true);
        }, RoutingStrategies.Tunnel);
        return b;
    }
}
