using System.Text.Json;
using Avalonia.Input;
using InkPad.Core;

namespace InkPad.App;

public enum Hot { Overlay = 1, Draw, Screenshot, Obs }

public class Settings
{
    // Modifier bits are the ones Windows uses: 1 Alt, 2 Ctrl, 4 Shift, 8 Windows.
    public record Chord(uint Mods, uint Key)
    {
        public override string ToString() =>
            string.Join(" + ", new[] { (Mods & 2) != 0 ? "Ctrl" : null, (Mods & 1) != 0 ? "Alt" : null, (Mods & 4) != 0 ? "Shift" : null, Key is >= 0x70 and <= 0x7B ? "F" + (Key - 0x6F) : ((char)Key).ToString() }.Where(s => s != null));

        // Letters, numbers and F keys only. Returns null for anything else.
        public static Chord? From(Key k, KeyModifiers m)
        {
            uint vk = k switch { >= Avalonia.Input.Key.A and <= Avalonia.Input.Key.Z => (uint)(k - Avalonia.Input.Key.A) + 'A', >= Avalonia.Input.Key.D0 and <= Avalonia.Input.Key.D9 => (uint)(k - Avalonia.Input.Key.D0) + '0', >= Avalonia.Input.Key.F1 and <= Avalonia.Input.Key.F12 => (uint)(k - Avalonia.Input.Key.F1) + 0x70, _ => 0 };
            uint mods = (m.HasFlag(KeyModifiers.Alt) ? 1u : 0) | (m.HasFlag(KeyModifiers.Control) ? 2u : 0) | (m.HasFlag(KeyModifiers.Shift) ? 4u : 0);
            return vk == 0 || System.Numerics.BitOperations.PopCount(mods) < 2 && vk < 0x70 || mods == 0 ? null : new(mods, vk);
        }
    }

    public Dictionary<Hot, Chord> Keys { get; set; } = new();
    public double OverlayOpacity { get; set; } = 1;
    public string OverlayScreen { get; set; } = ""; // empty follows the game, otherwise the monitor's corner as "x,y"
    public bool PrivateOverlay { get; set; } = true;
    public double Smoothing { get; set; } = Core.Curve.UsualSmooth;
    public bool ObsOn { get; set; }
    public bool ObsBoard { get; set; }
    public string LastPage { get; set; } = "";
    public double[] Place { get; set; } = []; // window: x, y, width, height, and 1 if maximized
    public HashSet<string> Folded { get; set; } = new(); // notebooks that are closed in the sidebar

    static readonly Dictionary<Hot, Chord> Defaults = new() { [Hot.Overlay] = new(5, 'N'), [Hot.Draw] = new(5, 'D'), [Hot.Screenshot] = new(5, 'S'), [Hot.Obs] = new(5, 'O') };
    string _file = "";

    public static Settings Load(string root)
    {
        var file = Path.Combine(root, "settings.json"); Settings s;
        try { s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(file), Library.Json) ?? new(); } catch { s = new(); }
        s._file = file; s.Keys ??= new(); s.Place ??= []; s.Folded ??= new();
        foreach (var (k, v) in Defaults) s.Keys.TryAdd(k, v);
        if (s.Smoothing < 5) s.Smoothing = Core.Curve.UsualSmooth; // there used to be an Off
        s.OverlayOpacity = Math.Clamp(s.OverlayOpacity, .2, 1);
        return s;
    }

    static readonly JsonSerializerOptions Write = new(Library.Json) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never, WriteIndented = true };
    public void Save() { try { File.WriteAllText(_file, JsonSerializer.Serialize(this, Write)); } catch (Exception e) { Log.Write("settings: " + e.Message); } }
}

// A plain text log in the notes folder, for working out what went wrong.
public static class Log
{
    public static string File = "";
    static readonly object Lock = new();
    public static void Write(string s)
    {
        lock (Lock) try { if (File != "") System.IO.File.AppendAllText(File, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {s}{Environment.NewLine}"); } catch { }
    }
}
