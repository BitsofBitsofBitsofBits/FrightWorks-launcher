using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace FrightWorks;

// Once per player, on Windows: an installed game (Velopack) started from its Start menu entry, with no FrightWorks
// Launcher installed, offers it. A player who had the game's own launcher (no100f up to 1.2.x) lands here after the
// update that replaced it with this helper. Yes downloads the launcher's installer from its latest GitHub release and
// runs it (the launcher then finds the installed game by itself); No starts the game. Either way it isn't asked again
// (launcher-offer.txt in the game's settings folder).
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static class LauncherOffer
{
    const string Repo = "FrightWorks/FrightWorks-launcher";
    const string LauncherPackId = "FrightWorks-Launcher";
    const string Mark = "launcher-offer.txt";

    // True when the launcher's installer was started (the game isn't started then).
    public static bool Ask(DataPaths paths)
    {
        try
        {
            if (!InstalledGame() || LauncherInstalled()) return false;
            var mark = Path.Combine(paths.UserData, Mark);
            if (File.Exists(mark)) return false;
            Directory.CreateDirectory(paths.UserData);
            var game = GameProfile.Current;
            int answer = Native.MessageBox(IntPtr.Zero,
                $"{game.ShortTitle}'s settings, mods, texture packs and updates are now in the FrightWorks Launcher, one launcher for every " +
                "FrightWorks game. The game itself keeps working without it.\n\nDownload and install the FrightWorks Launcher now? " +
                "(No starts the game; this isn't asked again.)",
                game.Title, Native.MB_YESNO | Native.MB_ICONQUESTION);
            File.WriteAllText(mark, (answer == Native.IDYES ? "Yes" : "No") + " " + DateTime.Now.ToString("yyyy-MM-dd") + Environment.NewLine);
            if (answer != Native.IDYES) return false;
            try
            {
                RunInstaller();
                return true;
            }
            catch (Exception e)
            {
                HelperProgram.Error("The FrightWorks Launcher couldn't be downloaded: " + e.Message + "\n\nIts download page opens instead; the game starts now.");
                try { Process.Start(new ProcessStartInfo($"https://github.com/{Repo}/releases/latest") { UseShellExecute = true })?.Dispose(); } catch (Exception) { }
                return false;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;  // can't keep the answer: don't ask
        }
    }

    // This helper runs from a Velopack install (%LOCALAPPDATA%\<packId>\current, Update.exe in the folder above).
    static bool InstalledGame()
    {
        var current = new DirectoryInfo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
        return current.Name.Equals("current", StringComparison.OrdinalIgnoreCase) && current.Parent != null &&
               File.Exists(Path.Combine(current.Parent.FullName, "Update.exe"));
    }

    static bool LauncherInstalled() =>
        File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LauncherPackId, "current",
                                 LauncherPackId + ".exe"));

    static void RunInstaller()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("FrightWorks-Helper");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        var release = http.GetFromJsonAsync<Release>($"https://api.github.com/repos/{Repo}/releases/latest").GetAwaiter().GetResult();
        var name = LauncherPackId + "-win-Setup.exe";
        var asset = release?.Assets?.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new IOException("its latest release has no installer");
        var file = Path.Combine(Path.GetTempPath(), name);
        using (var from = http.GetStreamAsync(asset.Url!).GetAwaiter().GetResult())
        using (var to = File.Create(file))
            from.CopyTo(to);
        Process.Start(new ProcessStartInfo(file) { UseShellExecute = false })?.Dispose();
    }

    sealed class Release
    {
        [JsonPropertyName("assets")] public List<Asset>? Assets { get; set; }
    }

    sealed class Asset
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("browser_download_url")] public string? Url { get; set; }
    }
}
