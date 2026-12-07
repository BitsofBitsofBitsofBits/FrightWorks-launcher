using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace FrightWorks;

// One game of the catalog on this computer: is it installed, which version, and installing, updating and removing it.
// The game's program folder has its helper (<exePrefix>, the installer's main program) on top and the game in data/
// beside its game.json; the player's files are never in it (DataPaths: %LOCALAPPDATA%\<data folder>, Saved Games, or
// $XDG_DATA_HOME on Linux), so an update or a removal leaves the saves, settings, disc and mods.
// - Windows: the game's own Velopack install, %LOCALAPPDATA%\<packId> (the same as running its installer by hand, so a
//   game installed before the launcher is found too). Install runs its installer silently from its latest GitHub
//   release; updates come through Velopack (delta packages when there are); removal is Velopack's uninstall.
// - Linux: the game's portable .tar.gz from its latest release, unpacked into the launcher's games/<id> without the
//   portable marker (so the player's files are in $XDG_DATA_HOME, as with its AppImage); an update replaces the folder.
// FRIGHTWORKS_GAMES_SOURCE=<folder> replaces GitHub for testing: <folder>/<id>/ holds the game's Velopack output
// (Windows) or its .tar.gz (Linux).
sealed class GameInstall
{
    public const string SourceVariable = "FRIGHTWORKS_GAMES_SOURCE";
    // Set for the game's installer, whose environment the program it starts after installing inherits: the helper then
    // doesn't start the game (the player is in the launcher). An environment variable, not an argument: Velopack
    // 1.2.161's Setup.exe crashes on "-- <args>" (and then never exits).
    public const string InstalledByLauncher = "FRIGHTWORKS_INSTALLED_BY_LAUNCHER";

    public readonly CatalogGame Game;
    readonly LauncherSettings settings;

    public GameInstall(CatalogGame game, LauncherSettings settings)
    {
        Game = game;
        this.settings = settings;
    }

    public sealed record Progress(double Fraction, string Text);
    public sealed record Release(string Version, string PageUrl, string? AssetUrl, string? AssetName, long AssetSize, string? LocalFile);
    public sealed record UpdateFound(string Version, object Handle);

    static string? Source => Environment.GetEnvironmentVariable(SourceVariable) is { Length: > 0 } s ? s.Trim() : null;
    string? SourceFolder => Source is { } s ? Path.Combine(s, Game.Id) : null;

    // Velopack's folder (Windows), or the launcher's games/<id> (Linux). Tests put the installs in a folder of their own.
    public string InstallRoot => OperatingSystem.IsWindows()
        ? Path.Combine(RootOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Game.PackId)
        : Path.Combine(RootOverride ?? settings.GamesFolder, Game.Id);
    internal static string? RootOverride;

    // The program folder: the helper on top, the game in data/.
    public string ProgramFolder => OperatingSystem.IsWindows() ? Path.Combine(InstallRoot, "current") : InstallRoot;
    public string GameFolder => Path.Combine(ProgramFolder, "data");

    string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;
    string ExePrefix => Profile?.ExePrefix ?? Game.ExePrefix;
    public string GameExe => Path.Combine(GameFolder, Exe(ExePrefix + "-Game"));
    public bool Installed => File.Exists(GameExe);

    // The game's own profile (its game.json beside the game). Null when it isn't installed, or is a release from before
    // the shared launcher (no game.json: it has its own launcher, ProgramExe).
    public GameProfile? Profile
    {
        get
        {
            if (profileRead) return profile;
            profileRead = true;
            try { profile = GameProfile.FromGameFolder(GameFolder); profileError = null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                profile = null;
                profileError = e.Message;
            }
            return profile;
        }
    }
    GameProfile? profile;
    bool profileRead;
    public string? ProfileError { get { _ = Profile; return profileError; } }
    string? profileError;
    public void Forget() { profileRead = false; profile = null; }

    // The program on top of the install: the helper, or an older release's own launcher.
    public string? ProgramExe
    {
        get
        {
            foreach (var name in new[] { ExePrefix, ExePrefix + "-Launcher" })
            {
                var path = Path.Combine(ProgramFolder, Exe(name));
                if (File.Exists(path)) return path;
            }
            return null;
        }
    }

    // The installed version: Velopack's sq.version (Windows), the launcher's version.txt (Linux).
    public string? Version
    {
        get
        {
            try
            {
                if (!Installed) return null;
                if (!OperatingSystem.IsWindows())
                    return File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : null;
                var sq = Path.Combine(ProgramFolder, "sq.version");
                if (!File.Exists(sq)) return null;
                var doc = XDocument.Load(sq);
                return doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "version")?.Value.Trim();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException) { return null; }
        }
    }

    string VersionFile => Path.Combine(InstallRoot, "version.txt");

    // A program of this install is running (the game, its helper or an older launcher).
    public bool Running
    {
        get
        {
            var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ProgramFolder)) + Path.DirectorySeparatorChar;
            var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (OperatingSystem.IsLinux())
            {
                foreach (var dir in Directory.EnumerateDirectories("/proc"))
                {
                    if (!int.TryParse(Path.GetFileName(dir), out _)) continue;
                    try { if (File.ResolveLinkTarget(Path.Combine(dir, "exe"), false)?.FullName is { } exe && exe.StartsWith(folder, cmp)) return true; }
                    catch (Exception) { }  // another user's process, or gone
                }
                return false;
            }
            foreach (var name in new[] { ExePrefix + "-Game", ExePrefix, ExePrefix + "-Launcher" })
                foreach (var p in Process.GetProcessesByName(name))
                    using (p)
                    {
                        try { if (p.MainModule?.FileName is { } file && file.StartsWith(folder, cmp)) return true; }
                        catch (Exception) { }  // another user's process, or gone
                    }
            return false;
        }
    }

    // ----- Releases -----

    // The newest release that has what this system installs: its version, page and installer (Windows) or .tar.gz
    // (Linux). Null when the game has no such release yet.
    public async Task<Release?> Latest(CancellationToken cancel)
    {
        if (SourceFolder is { } local) return LocalRelease(local);
        using var http = Http.Client(TimeSpan.FromSeconds(20));
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.GetAsync($"https://api.github.com/repos/{Game.Repo}/releases/latest", cancel);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;  // no release yet (or a private repo)
        response.EnsureSuccessStatusCode();
        var release = await response.Content.ReadFromJsonAsync<GithubRelease>(cancel);
        if (release?.Tag == null) return null;
        var asset = release.Assets?.FirstOrDefault(a => a.Name != null && Wanted(a.Name));
        if (asset == null) return null;
        return new Release(release.Tag.TrimStart('v', 'V'), release.Page ?? Game.RepoUrl + "/releases/latest", asset.Url, asset.Name, asset.Size, null);
    }

    bool Wanted(string asset) => OperatingSystem.IsWindows()
        ? string.Equals(asset, Game.PackId + "-win-Setup.exe", StringComparison.OrdinalIgnoreCase)
        : asset.EndsWith("-Linux-x64.tar.gz", StringComparison.OrdinalIgnoreCase);

    Release? LocalRelease(string folder)
    {
        if (!Directory.Exists(folder)) return null;
        var file = Directory.EnumerateFiles(folder).FirstOrDefault(f => Wanted(Path.GetFileName(f)));
        if (file == null) return null;
        string version = "?";
        if (OperatingSystem.IsWindows())
        {
            // Velopack's feed: the newest full package's version.
            var feed = Path.Combine(folder, "releases.win.json");
            if (File.Exists(feed))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(feed));
                version = doc.RootElement.GetProperty("Assets").EnumerateArray()
                    .Where(a => a.GetProperty("Type").GetString() == "Full").Select(a => a.GetProperty("Version").GetString() ?? "")
                    .OrderBy(v => System.Version.TryParse(v.Split('-')[0], out var x) ? x : new System.Version()).LastOrDefault() ?? "?";
            }
        }
        else
        {
            // <packId>-<version>-Linux-x64.tar.gz
            var name = Path.GetFileName(file);
            var core = name[..^"-Linux-x64.tar.gz".Length];
            int dash = core.IndexOf('-', Game.PackId.Length);
            version = core.StartsWith(Game.PackId + "-", StringComparison.Ordinal) ? core[(Game.PackId.Length + 1)..] : dash > 0 ? core[(dash + 1)..] : core;
        }
        return new Release(version, folder, null, Path.GetFileName(file), new FileInfo(file).Length, file);
    }

    // ----- Install -----

    public async Task Install(Release release, IProgress<Progress> progress, CancellationToken cancel)
    {
        var file = await Fetch(release, progress, 0.8, cancel);
        try
        {
            if (OperatingSystem.IsWindows()) await RunInstaller(file, progress, cancel);
            else await Unpack(file, release.Version, progress, cancel);
        }
        finally
        {
            if (release.LocalFile == null) TryDelete(file);
        }
        Forget();
        if (!Installed) throw new IOException($"The installer finished, but {Game.ShortTitle} isn't in {ProgramFolder}.");
    }

    // The release file, downloaded into the launcher's downloads folder (or the test source's own).
    async Task<string> Fetch(Release release, IProgress<Progress> progress, double share, CancellationToken cancel)
    {
        if (release.LocalFile != null) return release.LocalFile;
        Directory.CreateDirectory(settings.Downloads);
        var file = Path.Combine(settings.Downloads, release.AssetName!);
        var part = file + ".part";
        using var http = Http.Client(Timeout.InfiniteTimeSpan);
        using var response = await http.GetAsync(release.AssetUrl!, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? release.AssetSize;
        await using (var from = await response.Content.ReadAsStreamAsync(cancel))
        await using (var to = File.Create(part))
        {
            var buffer = new byte[1 << 16];
            long done = 0, shown = -1;
            int read;
            while ((read = await from.ReadAsync(buffer, cancel)) > 0)
            {
                await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                done += read;
                long mb = done >> 20;
                if (mb != shown)
                {
                    shown = mb;
                    progress.Report(new Progress(total > 0 ? share * done / total : 0,
                        total > 0 ? $"Downloading: {mb} of {total >> 20} MB" : $"Downloading: {mb} MB"));
                }
            }
        }
        if (total > 0 && new FileInfo(part).Length != total) throw new IOException("The download ended early. Try again.");
        File.Move(part, file, true);
        return file;
    }

    async Task RunInstaller(string setup, IProgress<Progress> progress, CancellationToken cancel)
    {
        progress.Report(new Progress(0.85, "Installing"));
        var info = new ProcessStartInfo(setup) { UseShellExecute = false };
        info.ArgumentList.Add("--silent");
        info.Environment[InstalledByLauncher] = "1";
        using var process = Process.Start(info) ?? throw new IOException("The installer didn't start.");
        await process.WaitForExitAsync(cancel);
        if (process.ExitCode != 0) throw new IOException($"The installer stopped with code {process.ExitCode}.");
    }

    // Linux: the .tar.gz's folder becomes games/<id> (the old one goes only once the new one is complete).
    async Task Unpack(string archive, string version, IProgress<Progress> progress, CancellationToken cancel)
    {
        progress.Report(new Progress(0.85, "Unpacking"));
        var staging = InstallRoot + ".new";
        await Task.Run(() =>
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);
            using (var file = File.OpenRead(archive))
            using (var gz = new GZipStream(file, CompressionMode.Decompress))
                TarFile.ExtractToDirectory(gz, staging, overwriteFiles: true);
            // The package's one folder (FrightWorks/) is the program folder.
            var dirs = Directory.GetDirectories(staging);
            var top = dirs.Length == 1 && Directory.GetFiles(staging).Length == 0 ? dirs[0] : staging;
            // Not portable: the player's files go where the game keeps them when installed ($XDG_DATA_HOME), so an
            // update or a removal never touches them. The package's empty UserData goes with the marker.
            TryDelete(Path.Combine(top, "data", "portable.txt"));
            var userData = Path.Combine(top, "data", "UserData");
            if (Directory.Exists(userData) && !Directory.EnumerateFiles(userData, "*", SearchOption.AllDirectories).Any())
                Directory.Delete(userData, true);
            File.WriteAllText(Path.Combine(top, "version.txt"), version + "\n");
            var ready = InstallRoot + ".ready";
            if (Directory.Exists(ready)) Directory.Delete(ready, true);
            Directory.Move(top, ready);
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            var old = InstallRoot + ".old";
            if (Directory.Exists(old)) Directory.Delete(old, true);
            if (Directory.Exists(InstallRoot)) Directory.Move(InstallRoot, old);
            Directory.Move(ready, InstallRoot);
            if (Directory.Exists(old)) Directory.Delete(old, true);
        }, cancel);
    }

    // ----- Updates -----

    // A newer version than the installed one, or null.
    public async Task<UpdateFound?> CheckUpdate(CancellationToken cancel)
    {
        if (!Installed) return null;
        if (OperatingSystem.IsWindows())
        {
            var manager = Manager();
            if (manager == null)
            {
                // Not a Velopack install (copied by hand): only the release's version, to say so.
                var latest = await Latest(cancel);
                return latest != null && Newer(latest.Version, Version) ? new UpdateFound(latest.Version, latest) : null;
            }
            var info = await manager.CheckForUpdatesAsync();
            return info == null ? null : new UpdateFound(info.TargetFullRelease.Version.ToString(), info);
        }
        var release = await Latest(cancel);
        return release != null && Newer(release.Version, Version) ? new UpdateFound(release.Version, release) : null;
    }

    public async Task Update(UpdateFound found, IProgress<Progress> progress, CancellationToken cancel)
    {
        if (Running) throw new IOException($"Close {Game.ShortTitle} first.");
        if (found.Handle is Release release)
        {
            if (OperatingSystem.IsWindows()) await Install(release, progress, cancel);  // its installer over the old copy
            else
            {
                var file = await Fetch(release, progress, 0.8, cancel);
                try { await Unpack(file, release.Version, progress, cancel); }
                finally { if (release.LocalFile == null) TryDelete(file); }
            }
            Forget();
            return;
        }
        var info = (UpdateInfo)found.Handle;
        var manager = Manager() ?? throw new IOException("The game's installer files are missing: install it again.");
        progress.Report(new Progress(0, "Downloading"));
        await manager.DownloadUpdatesAsync(info, p => progress.Report(new Progress(p / 100.0 * 0.85, $"Downloading: {p}%")), cancel);
        progress.Report(new Progress(0.9, "Installing"));
        // Velopack's updater for that game: applies the package it just downloaded, without starting the game.
        var package = Path.Combine(InstallRoot, "packages", info.TargetFullRelease.FileName);
        var run = new ProcessStartInfo(Path.Combine(InstallRoot, "Update.exe")) { UseShellExecute = false };
        foreach (var a in new[] { "apply", "--silent", "--norestart", "--package", package }) run.ArgumentList.Add(a);
        using var process = Process.Start(run) ?? throw new IOException("The updater didn't start.");
        await process.WaitForExitAsync(cancel);
        if (process.ExitCode != 0) throw new IOException($"The updater stopped with code {process.ExitCode}.");
        Forget();
    }

    // Velopack's update manager for the game's install (not the launcher's): it finds the install from a program in
    // its current\ folder, the way the game's own program would.
    UpdateManager? Manager()
    {
        if (!OperatingSystem.IsWindows() || ProgramExe is not { } exe || !File.Exists(Path.Combine(InstallRoot, "Update.exe"))) return null;
        try
        {
            var locator = new WindowsVelopackLocator(new ForeignProcess(exe), null);
            var source = SourceFolder is { } local ? (IUpdateSource)new SimpleFileSource(new DirectoryInfo(local))
                                                   : new GithubSource(Game.RepoUrl, null, false);
            var manager = new UpdateManager(source, null, locator);
            return manager.IsInstalled ? manager : null;
        }
        catch (Exception) { return null; }  // not a Velopack install after all
    }

    // The game's program as Velopack's "current process": only its path matters for finding the install. The updater
    // is started by the launcher itself (Update), never through this.
    sealed class ForeignProcess(string exe) : IProcessImpl
    {
        public string GetCurrentProcessPath() => exe;
        public uint GetCurrentProcessId() => (uint)Environment.ProcessId;
        public void StartProcess(string exePath, IEnumerable<string> args, string? workDir, bool showWindow) =>
            throw new InvalidOperationException("The launcher runs the game's updater itself.");
        public void Exit(int exitCode) => throw new InvalidOperationException("The launcher doesn't exit for a game's update.");
    }

    // "1.3.0" > "1.2.1" (pre-release suffixes compare by their numbers only).
    internal static bool Newer(string theirs, string? ours)
    {
        if (ours == null) return true;
        static System.Version? V(string s) => System.Version.TryParse(s.TrimStart('v', 'V').Split('-', '+')[0], out var v) ? v : null;
        var a = V(theirs);
        var b = V(ours);
        return a != null && (b == null || a > b);
    }

    // ----- Removal -----

    // Takes the program away (Velopack's uninstall, with its shortcut and Apps & features entry, or the launcher's folder
    // on Linux). The player's saves, settings, disc and mods stay.
    public async Task Uninstall(CancellationToken cancel)
    {
        if (Running) throw new IOException($"Close {Game.ShortTitle} first.");
        if (OperatingSystem.IsWindows())
        {
            var update = Path.Combine(InstallRoot, "Update.exe");
            if (!File.Exists(update)) throw new IOException($"{Game.ShortTitle}'s uninstaller isn't there ({update}).");
            var run = new ProcessStartInfo(update) { UseShellExecute = false };
            foreach (var a in new[] { "uninstall", "--silent" }) run.ArgumentList.Add(a);
            using var process = Process.Start(run) ?? throw new IOException("The uninstaller didn't start.");
            await process.WaitForExitAsync(cancel);
            if (process.ExitCode != 0) throw new IOException($"The uninstaller stopped with code {process.ExitCode}.");
        }
        else
        {
            await Task.Run(() => { if (Directory.Exists(InstallRoot)) Directory.Delete(InstallRoot, true); }, cancel);
        }
        Forget();
    }

    static void TryDelete(string file)
    {
        try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    sealed class GithubRelease
    {
        [JsonPropertyName("tag_name")] public string? Tag { get; set; }
        [JsonPropertyName("html_url")] public string? Page { get; set; }
        [JsonPropertyName("assets")] public List<GithubAsset>? Assets { get; set; }
    }

    sealed class GithubAsset
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("browser_download_url")] public string? Url { get; set; }
        [JsonPropertyName("size")] public long Size { get; set; }
    }
}
