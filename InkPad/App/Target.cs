using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;

namespace InkPad.App;

public record Monitor(string Key, string Name, PixelRect Area, bool Main);

// A window on the desktop, as far as guessing the game needs to know. Front is the one that has the keyboard.
public record OpenWindow(nint Id, string Title, string Program, PixelRect Area, bool Framed, bool Front);

// Works out which monitor the overlay belongs on.
public static class Target
{
    // ---- monitors ----
    public static Func<IReadOnlyList<Monitor>>? Pretend; // for tests

    public static IReadOnlyList<Monitor> Monitors(WindowBase w) => Pretend?.Invoke() ?? Named(w.Screens.All.Select(s => (s.Bounds, s.IsPrimary)).ToList());

    // Names people can match to their desk. Windows' own numbers are often in a different order.
    public static IReadOnlyList<Monitor> Named(IReadOnlyList<(PixelRect Area, bool Main)> all)
    {
        var o = all.OrderBy(m => m.Area.X).ThenBy(m => m.Area.Y).ToList(); bool row = o.Zip(o.Skip(1)).All(p => p.Second.Area.X >= p.First.Area.Right - 40), column = !row && o.OrderBy(m => m.Area.Y).Zip(o.OrderBy(m => m.Area.Y).Skip(1)).All(p => p.Second.Area.Y >= p.First.Area.Bottom - 40);
        if (column) o = o.OrderBy(m => m.Area.Y).ToList();
        string[] names = (o.Count, row, column) switch { (1, _, _) => ["This monitor"], (2, true, _) => ["Left", "Right"], (3, true, _) => ["Left", "Middle", "Right"], (2, _, true) => ["Top", "Bottom"], _ => o.Select((_, i) => $"Monitor {i + 1}").ToArray() };
        return o.Select((m, i) => new Monitor($"{m.Area.X},{m.Area.Y}", names[i], m.Area, m.Main)).ToList();
    }

    public static Monitor? Holding(IReadOnlyList<Monitor> all, PixelRect r) => all.MaxBy(m => { var i = m.Area.Intersect(r); return (long)Math.Max(0, i.Width) * Math.Max(0, i.Height); });

    // ---- the game ----
    static readonly string[] Folders = [@"\steamapps\common\", @"\epic games\", @"\xboxgames\", @"\gog galaxy\games\", @"\gog games\", @"\riot games\", @"\ubisoft game launcher\games\", @"\ea games\", @"\origin games\", @"\battle.net\games\", @"\roblox\", @"\itch\apps\"];
    static readonly HashSet<string> Emulators = new(["dolphin", "cemu", "ryujinx", "yuzu", "suyu", "retroarch", "pcsx2-qt", "pcsx2", "rpcs3", "ppsspp", "ppssppwindows64", "duckstation-qt-x64-releaseltcg", "project64", "simple64-gui", "xemu", "xenia", "xenia_canary", "melonds", "azahar", "mgba", "soh", "2ship"], StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> NotGames = new(["explorer", "obs64", "resolve", "fusion", "discord", "chrome", "msedge", "firefox", "opera", "brave", "spotify", "vlc", "steam", "steamwebhelper", "epicgameslauncher", "battle.net", "wallpaper32", "wallpaper64", "wallpaperservice32", "unrealeditor", "rider64", "code", "devenv", "blender", "searchhost", "startmenuexperiencehost", "shellexperiencehost", "textinputhost", "lockapp", "nvidia overlay", "nvidia share", "gamebar", "claude", "slack", "teams", "ms-teams", "zoom"], StringComparer.OrdinalIgnoreCase);

    // Windows come in front-to-back order. A window scores for sitting in a game folder, for filling a monitor without a
    // title bar, and for being in front. Being in front isn't enough by itself, or a web page would count as a game.
    public static OpenWindow? Game(IReadOnlyList<OpenWindow> windows, IReadOnlyList<Monitor> monitors)
    {
        OpenWindow? best = null; int top = 0;
        foreach (var w in windows)
        {
            var name = Path.GetFileNameWithoutExtension(w.Program.Replace('\\', '/')); if (NotGames.Contains(name)) continue;
            bool known = Folders.Any(f => w.Program.Contains(f, StringComparison.OrdinalIgnoreCase)) || Emulators.Contains(name) || w.Title.StartsWith("Minecraft", StringComparison.OrdinalIgnoreCase) && name.StartsWith("java", StringComparison.OrdinalIgnoreCase);
            bool fills = !w.Framed && monitors.Any(m => w.Area.X <= m.Area.X && w.Area.Y <= m.Area.Y && w.Area.Right >= m.Area.Right && w.Area.Bottom >= m.Area.Bottom);
            int score = (known ? 4 : 0) + (fills ? 3 : 0); if (score == 0) continue; if (w.Front) score += 2;
            if (score > top) (best, top) = (w, score);
        }
        return best;
    }

    public record Pick(Monitor Where, string? Game, bool Chosen);

    // Your choice of monitor first, then the game's, then whichever window is in front.
    public static Pick? Choose(string chosen, IReadOnlyList<Monitor> monitors, IReadOnlyList<OpenWindow> windows)
    {
        if (monitors.Count == 0) return null;
        if (monitors.FirstOrDefault(m => m.Key == chosen) is { } fixedOne) return new(fixedOne, null, true);
        if (Game(windows, monitors) is { } g) return new(Holding(monitors, g.Area)!, g.Title, false);
        if (windows.FirstOrDefault(w => w.Front) is { } f) return new(Holding(monitors, f.Area)!, null, false);
        return new(monitors.FirstOrDefault(m => m.Main) ?? monitors[0], null, false);
    }

    public static Pick? Now(WindowBase w, string chosen) => Choose(chosen, Monitors(w), OperatingSystem.IsWindows() ? Native.OpenWindows() : []);
}
