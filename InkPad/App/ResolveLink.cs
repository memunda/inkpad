using System.Diagnostics;
using System.Globalization;
using System.Text;
using InkPad.Core;

namespace InkPad.App;

// Puts a page on DaVinci Resolve's timeline as a Fusion composition. Resolve Studio lets programs on the same computer do
// this through fuscript, which is installed with it, once External scripting is set to Local in its preferences.
public class ResolveLink
{
    public class Trouble(string message) : Exception(message);

    readonly string _work;
    public ResolveLink() { _work = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InkPad"); }

    // How a script gets run. Tests put a pretend Resolve here.
    public Func<string, Task<string>> Run = Fuscript;

    static readonly Dictionary<string, string> Reasons = new()
    {
        ["closed"] = "Resolve didn't answer. In Resolve, open Preferences > System > General and set External scripting using to Local.",
        ["project"] = "Open a project in Resolve first.", ["timeline"] = "Open a timeline in Resolve first.", ["playhead"] = "Resolve didn't say where the playhead is. Open the Edit page and try again.",
        ["track"] = "Resolve wouldn't add a video track.", ["blank"] = "Resolve couldn't import the blank clip InkPad uses.", ["place"] = "Resolve wouldn't place the clip. Nothing was changed.",
        ["moved"] = "Resolve put the clip in the wrong place, so InkPad took it out again.", ["comp"] = "Resolve couldn't make a Fusion composition, so InkPad took its clip out again.",
        ["open"] = "The composition didn't open in Fusion, so InkPad took its clip out again. Try once more.", ["paste"] = "Fusion didn't accept the lines, so InkPad took its clip out again.", ["wire"] = "The lines couldn't be connected in Fusion, so InkPad took its clip out again.",
    };

    // Seconds is how long the writing takes. The clip runs on well past that, because Resolve can shorten it but not extend it.
    public async Task<int> Send(string name, IReadOnlyList<Stroke> strokes, bool even, double seconds, string mapFile, Action<string> step)
    {
        step("Asking Resolve"); var t = await Ask("look", ""); int w = (int)Num(t[1]), h = (int)Num(t[2]); double fps = Num(t[3]);
        if (w < 16 || h < 16 || fps < 1) throw new Trouble("Resolve gave a timeline size InkPad can't use.");
        var (rate, scale) = Exact(fps); int frames = (int)Math.Ceiling(Math.Ceiling((seconds + 15) / 30) * 30 * rate / scale);
        step("Drawing the lines"); Directory.CreateDirectory(_work); var id = Sheet.NewId(); var nodesFile = Path.Combine(_work, "page.setting");
        var nodes = await Task.Run(() => { var n = Export.Fusion(mapFile, InkMap.Save(mapFile, strokes, even, w, w * 9 / 16), seconds, (double)rate / scale, InkMap.Length(strokes, w)); File.WriteAllText(nodesFile, n.Text); return n; });
        var blank = await Task.Run(() => Blank(w, h, rate, scale, frames));
        step("Sending"); var done = await Ask("send", $"frames = {frames}, id = {Q(id)}, blank = {Q(blank)}, nodes = {Q(nodesFile)}, map = {Q(mapFile)}, name = {Q(name)}, last = {Q(nodes.Last)}, colors = {{ {string.Join(", ", nodes.Colors.Select(Q))} }}, wires = {{ {string.Join(", ", nodes.Wires.Select(x => $"{{ {Q(x.To)}, {Q(x.Input)}, {Q(x.From)} }}"))} }}");
        return (int)Num(done[1]);
    }

    // Ink Chalk and Ink Wobble, as effects Resolve lists by itself. They're separate from the pages, so a page never carries them.
    // Says whether there was anything new, because Resolve only looks in this folder when it starts.
    public static bool InstallEffects()
    {
        var resolve = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Blackmagic Design", "DaVinci Resolve", "Support"); if (!Directory.Exists(resolve)) return false;
        var dir = Path.Combine(resolve, "Fusion", "Templates", "Edit", "Effects", "InkPad"); Directory.CreateDirectory(dir); bool news = false;
        foreach (var name in new[] { "Ink Chalk.setting", "Ink Wobble.setting" })
        {
            using var s = new StreamReader(typeof(ResolveLink).Assembly.GetManifestResourceStream(name)!); var text = s.ReadToEnd(); var file = Path.Combine(dir, name);
            if (File.Exists(file) && File.ReadAllText(file) == text) continue; news |= !File.Exists(file); File.WriteAllText(file, text);
        }
        return news;
    }

    static double Num(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    static (int, int) Exact(double fps) => Math.Abs(fps - Math.Round(fps)) < .005 ? ((int)Math.Round(fps), 1) : ((int)Math.Round(fps * 1.001) * 1000, 1001);
    static string Q(string s) => "\"" + string.Concat(s.Select(c => c is '"' or '\\' ? "\\" + c : c < 32 ? " " : c.ToString())) + "\"";

    // A see-through clip that does nothing except give the composition a place on the timeline. Made once per size and length.
    string Blank(int w, int h, int rate, int scale, int frames)
    {
        var file = Path.Combine(_work, $"InkPad blank {w}x{h} {rate}-{scale} {frames}.mov"); if (File.Exists(file)) return file;
        var temp = file + ".part"; using (var mov = new MovWriter(temp, w, h, rate, scale)) { var one = new ProRes4444(w, h).Frame(); for (int i = 0; i < frames; i++) mov.Add(one.ToArray()); mov.Finish(); }
        File.Move(temp, file, true); return file;
    }

    async Task<string[]> Ask(string what, string more)
    {
        using var s = new StreamReader(typeof(ResolveLink).Assembly.GetManifestResourceStream("resolve.lua")!);
        var said = await Run($"ASK = {{ what = \"{what}\", {more} }}\n{await s.ReadToEndAsync()}");
        var line = said.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("INK|")); if (line == null) { Log.Write("resolve: " + said); throw new Trouble(Reasons["closed"]); }
        var parts = line.Split('|')[1..]; if (parts[0] != "error") return parts;
        Log.Write("resolve: " + line); throw new Trouble(Reasons.GetValueOrDefault(parts[1], "Resolve couldn't do that. Details are in log.txt."));
    }

    static async Task<string> Fuscript(string script)
    {
        var app = Process.GetProcessesByName("Resolve").FirstOrDefault() ?? throw new Trouble("Open DaVinci Resolve first, with your timeline showing.");
        string? dir = null; try { dir = Path.GetDirectoryName(app.MainModule?.FileName); } catch { } // not readable if Resolve runs as administrator
        var exe = Path.Combine(dir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Blackmagic Design", "DaVinci Resolve"), "fuscript.exe");
        if (!File.Exists(exe)) throw new Trouble("Resolve's script runner wasn't found. This needs DaVinci Resolve Studio.");
        var file = Path.Combine(Directory.CreateTempSubdirectory("InkPad").FullName, "send.lua"); await File.WriteAllTextAsync(file, script, new UTF8Encoding(false));
        var start = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 }; start.ArgumentList.Add("-l"); start.ArgumentList.Add("lua"); start.ArgumentList.Add(file);
        using var p = Process.Start(start)!; using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            var both = Task.WhenAll(p.StandardOutput.ReadToEndAsync(limit.Token), p.StandardError.ReadToEndAsync(limit.Token)); await p.WaitForExitAsync(limit.Token); var said = await both;
            if (said[1].Trim() != "") Log.Write("resolve script: " + said[1].Trim()); return said[0];
        }
        catch (OperationCanceledException) { try { p.Kill(); } catch { } throw new Trouble("Resolve took too long to answer. Close any window it has open, check the timeline, and try again."); }
        finally { try { Directory.Delete(Path.GetDirectoryName(file)!, true); } catch { } }
    }
}
