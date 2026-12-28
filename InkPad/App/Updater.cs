using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace InkPad.App;

// Looks for a newer release on GitHub, downloads its installer in the background, and runs it when asked.
public class Updater
{
    public static string Repo => Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "UpdateRepo")?.Value ?? "";
    public static string Version => (Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0)).ToString(3);

    public string? Ready { get; private set; } // the checked installer, once there is one
    public string Status { get; private set; } = Repo == "" ? "This copy was built on your PC, so it doesn't update itself." : "Up to date.";
    public event Action? Changed;
    bool _busy;

    public void Start() { if (Repo != "") _ = Loop(); }
    async Task Loop() { await Task.Delay(5000); while (Ready == null) { await Check(); await Task.Delay(TimeSpan.FromHours(6)); } }
    void Say(string s) { Status = s; Changed?.Invoke(); }

    public async Task Check()
    {
        if (_busy || Ready != null || Repo == "") return; _busy = true;
        try
        {
            Say("Checking for updates.");
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) }; http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("InkPad", Version));
            using var d = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
            if (Newer(d.RootElement, new Version(Version)) is not { } u) { Say("Up to date."); return; }
            Say($"Downloading version {u.Version}."); var data = await http.GetByteArrayAsync(u.Url);
            // GitHub lists a fingerprint for every file. A download that doesn't match it is never run.
            if (!Convert.ToHexString(SHA256.HashData(data)).Equals(u.Sha256, StringComparison.OrdinalIgnoreCase)) { Log.Write("update: fingerprint mismatch"); Say("The download was damaged. It will be tried again later."); return; }
            var file = Path.Combine(Directory.CreateTempSubdirectory("InkPad").FullName, "InkPadSetup.exe"); await File.WriteAllBytesAsync(file, data);
            Ready = file; Say($"Version {u.Version} is ready to install.");
        }
        catch (Exception e) { Log.Write("update: " + e.Message); Say("Couldn't check for updates. Trying again later."); }
        finally { _busy = false; }
    }

    public static (Version Version, string Url, string Sha256)? Newer(JsonElement release, Version mine)
    {
        if (!System.Version.TryParse(release.GetProperty("tag_name").GetString()?.TrimStart('v'), out var v) || v <= mine) return null;
        foreach (var a in release.GetProperty("assets").EnumerateArray())
            if (a.GetProperty("name").GetString() == "InkPadSetup.exe" && a.TryGetProperty("digest", out var g) && g.GetString() is { } s && s.StartsWith("sha256:") && a.GetProperty("browser_download_url").GetString() is { } url && url.StartsWith("https://github.com/"))
                return (v, url, s[7..]);
        return null;
    }

    public void Install()
    {
        if (Ready == null) return;
        Process.Start(new ProcessStartInfo(Ready, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART") { UseShellExecute = true });
    }
}
