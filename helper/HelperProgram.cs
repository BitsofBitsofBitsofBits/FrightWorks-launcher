using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FrightWorks;

// The game's helper: <exePrefix>(.exe), a small program with no window that every FrightWorks game ships on top of its
// release (the game in data/ beside it), built from this repo with the game's own profile (helper/, built by the game
// repo). It is what lets a game run on its own, under RecompLauncher, or from the FrightWorks launcher:
// - with no arguments it starts the game (it is the installer's main program, so the Start menu entry and Velopack's
//   start after install and update land here);
// - the game runs it for its heavy jobs, the same flags its own launcher had: --prepare (RecompLauncher's setup step,
//   and the game's disc setup), --packs, --extras, --mods;
// - Velopack's install, update and uninstall steps (VelopackApp handles them and exits).
// On Windows, the first start of an installed game whose player has no FrightWorks Launcher yet offers it once
// (LauncherOffer): an update from a release that had its own launcher lands here.
static class HelperProgram
{
    [STAThread]
    static int Main(string[] args)
    {
        Velopack.VelopackApp.Build().Run();

        ModPatches.PatchBuilder.Enabled = GameProfile.Current.Has(GameProfile.ModPatches);
        if (args.Length > 0)
        {
            switch (args[0])
            {
                case Prepare.Flag: return Prepare.Run(args);
                case PackJobs.Flag: return PackJobs.Run(args);
                case ModJobs.Flag: return ModJobs.Run(args);
                case ExtrasJobs.Flag:
                    if (GameProfile.Current.Has(GameProfile.DiscExtras)) return ExtrasJobs.Run(args);
                    Console.Out.WriteLine("error This game has no PS2 or Xbox extras.");
                    return 1;
                case "--extract" when args.Length == 3: return Extract(args[1], args[2]);
            }
        }

        // The FrightWorks launcher installed the game: the player is in the launcher, which starts it.
        if (Environment.GetEnvironmentVariable(InstalledByLauncher) == "1") return 0;
        var paths = DataPaths.Find();
        if (OperatingSystem.IsWindows() && LauncherOffer.Ask(paths)) return 0;  // the launcher's installer is up instead
        return StartGame(paths, args);
    }

    // GameInstall.InstalledByLauncher: set by the launcher for the game's installer, and inherited by the helper it
    // starts after installing.
    const string InstalledByLauncher = "FRIGHTWORKS_INSTALLED_BY_LAUNCHER";

    static int StartGame(DataPaths paths, string[] args)
    {
        var exe = Path.Combine(paths.Game, DataPaths.GameExe);
        if (!File.Exists(exe))
        {
            Error($"The game files are missing: there is no {DataPaths.GameExe} in {paths.Game}. Install or unpack the game again.");
            return 1;
        }
        try
        {
            var start = new ProcessStartInfo(exe) { WorkingDirectory = paths.Game, UseShellExecute = false };
            foreach (var a in args) start.ArgumentList.Add(a);
            Process.Start(start)?.Dispose();
            return 0;
        }
        catch (Exception e)
        {
            Error($"{GameProfile.Current.Title} couldn't start: {e.Message}");
            return 1;
        }
    }

    // "--extract <image> <outdir>" writes <outdir>/extract.log; exit 0 ok, 2 holes, 3 wrong disc, 1 error.
    static int Extract(string image, string outDir)
    {
        var log = new List<string>();
        try
        {
            using var disc = GcDisc.Open(image);
            log.Add($"game {disc.GameId} rev {disc.Revision} \"{disc.Title}\" problem=\"{disc.Problem()}\"");
            if (disc.Problem().Length > 0) { Write(outDir, log); return 3; }
            int n = disc.Extract(outDir, (done, total, name) => { if (done % 500 == 0) log.Add($"{done}/{total} {name}"); });
            log.Add($"extracted {n} files, holes {disc.Holes}");
            Write(outDir, log);
            return disc.Holes == 0 ? 0 : 2;
        }
        catch (Exception e)
        {
            log.Add("ERROR " + e);
            Write(outDir, log);
            return 1;
        }
    }

    static void Write(string dir, List<string> log)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, "extract.log"), log);
    }

    // No window of its own: a message box on Windows, stderr elsewhere.
    internal static void Error(string text)
    {
        Console.Error.WriteLine(text);
        if (OperatingSystem.IsWindows()) Native.MessageBox(IntPtr.Zero, text, GameProfile.Current.Title, Native.MB_OK | Native.MB_ICONERROR);
    }
}

static class Native
{
    public const uint MB_OK = 0, MB_YESNO = 4, MB_ICONERROR = 0x10, MB_ICONQUESTION = 0x20;
    public const int IDYES = 6;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
    public static extern int MessageBox(IntPtr owner, string text, string caption, uint type);
}
