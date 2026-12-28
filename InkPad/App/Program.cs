using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using InkPad.Core;

namespace InkPad.App;

public class InkApp : Application
{
    public static string Root = NotesFolder(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));

    // The app used to be called Ink Notebook. Notes made then stay in that folder, because OBS and Resolve point at files in it.
    public static string NotesFolder(string documents)
    {
        string now = Path.Combine(documents, "InkPad"), before = Path.Combine(documents, "Ink Notebook");
        return !Directory.Exists(now) && Directory.Exists(before) ? before : now;
    }

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        // Text boxes and drop-downs get the same quiet outline as the buttons.
        foreach (var k in new[] { "ComboBoxBorderBrush", "TextControlBorderBrush" }) { Resources[k] = Ui.Line; Resources[k + "PointerOver"] = Ui.Soft; }
        Styles.Add(new FluentTheme { Palettes = { [ThemeVariant.Dark] = new ColorPaletteResources { Accent = Color.Parse("#ff7a66"), RegionColor = Color.Parse("#232427") } } });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d) { d.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose; d.MainWindow = new MainWindow(new Library(Root)); }
        base.OnFrameworkInitializationCompleted();
    }
}

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Two copies would overwrite each other's notes, so a second one just stops. The old name keeps versions from before the rename out too.
        using var one = new Mutex(true, "InkNotebook.OneCopy", out bool first); if (!first) return 0;
        Directory.CreateDirectory(InkApp.Root); Log.File = Path.Combine(InkApp.Root, "log.txt");
        try { if (new FileInfo(Log.File) is { Exists: true, Length: > 500_000 }) File.Delete(Log.File); } catch { }
        Log.Write($"started {Updater.Version} on {Environment.OSVersion}, .NET {Environment.Version}");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("crash: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => Log.Write("task: " + e.Exception);
        try { return Build().StartWithClassicDesktopLifetime(args); }
        catch (Exception e) { Log.Write("crash: " + e); throw; }
    }

    public static AppBuilder Build() => AppBuilder.Configure<InkApp>().UsePlatformDetect();
}
