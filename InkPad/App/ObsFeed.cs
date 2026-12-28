using System.Text.Json;
using Avalonia.Threading;
using InkPad.Core;

namespace InkPad.App;

// Keeps two small files up to date that a Browser source in OBS reads many times a second.
public class ObsFeed
{
    readonly Editor _ed; readonly Settings _set; readonly string _dir; readonly Func<IReadOnlySet<string>> _erasing;
    long _rev = Sheet.Now; Stroke[]? _sent; bool _busy, _dirty;
    public bool Shown { get; private set; }
    public string PageFile => Path.Combine(_dir, "ink-obs.html");
    public event Action? Changed;

    public ObsFeed(Editor ed, Settings set, string dir, Func<IReadOnlySet<string>> erasing)
    {
        (_ed, _set, _dir, _erasing) = (ed, set, dir, erasing);
        ed.Changed += Send; ed.LiveChanged += Send;
        // The page hides itself if it hears nothing for three minutes, so a closed app doesn't leave notes on stream.
        new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (_, _) => Send()).Start();
        if (set.ObsOn) Start();
    }

    public void Start()
    {
        Directory.CreateDirectory(_dir);
        using (var s = typeof(ObsFeed).Assembly.GetManifestResourceStream("ink-obs.html")!) using (var f = File.Create(PageFile)) s.CopyTo(f);
        _set.ObsOn = true; _set.Save(); _sent = null; Send();
    }

    public void Toggle() { if (!_set.ObsOn) Start(); Shown = !Shown; Send(); Changed?.Invoke(); }
    // Called as the app closes, so it writes straight away.
    public void Hide()
    {
        if (!_set.ObsOn) return; Shown = false;
        try { File.WriteAllText(Path.Combine(_dir, "ink-now.js"), $"inkNow({{\"r\":{_rev},\"v\":false,\"t\":0}})"); } catch (Exception e) { Log.Write("OBS feed: " + e.Message); }
    }

    static object[] Row(Stroke s) => [s.Color, s.Width, Curve.Of(s).PathData(), s.Marker ? .35 : 1];

    public void Send() { if (!_set.ObsOn) return; _dirty = true; if (!_busy) _ = Pump(); }

    async Task Pump()
    {
        _busy = true;
        try
        {
            while (_dirty)
            {
                var strokes = _ed.Page.Strokes;
                if (!ReferenceEquals(_sent, strokes))
                {
                    long r = _rev + 1; var text = $"inkPage({JsonSerializer.Serialize(new { r, s = strokes.Select(Row) })})";
                    await Write("ink-page.js", text); _rev = r; _sent = strokes;
                    if (!ReferenceEquals(_ed.Page.Strokes, strokes)) continue;
                }
                _dirty = false; var gone = _erasing();
                var now = new { r = _rev, v = Shown, b = _set.ObsBoard, t = Sheet.Now, l = _ed.Live.Select(Row).ToArray(), h = strokes.Select((s, i) => (s, i)).Where(x => gone.Contains(x.s.Id)).Select(x => x.i).ToArray() };
                await Write("ink-now.js", $"inkNow({JsonSerializer.Serialize(now)})");
                await Task.Delay(25);
            }
        }
        catch (Exception e) { Log.Write("OBS feed: " + e); }
        _busy = false;
    }

    // OBS may be reading the file at that very moment, so a refused write is simply tried again.
    async Task Write(string name, string text)
    {
        for (int i = 0; ; i++)
            try { await using var f = new FileStream(Path.Combine(_dir, name), FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete); await f.WriteAsync(System.Text.Encoding.UTF8.GetBytes(text)); return; }
            catch (IOException) when (i < 20) { await Task.Delay(15); }
    }
}
