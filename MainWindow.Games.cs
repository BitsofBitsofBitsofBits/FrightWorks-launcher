using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static FrightWorks.Skin;

namespace FrightWorks;

// The games on the home screen (HomeScreen): every FrightWorks game of the catalog (GameLibrary) is an entry of its rail,
// and the pane shows the chosen one, where it is installed, updated, removed and played and its Settings, Mods and
// Extras are opened (which makes it the launcher's game: its profile, its folders, its menus). The last entry is the
// launcher itself: its version, updates and window. One install, update or removal runs at a time.
sealed partial class MainWindow
{
    // The launcher's games; null in the tests' one-game windows.
    internal static GameLibrary? Library;
    readonly GameLibrary? library;
    GameInstall? current;       // the launcher's game: the one whose menus are built (library only)
    internal GameInstall? SelectedGame => current;
    internal bool HasGame => hasGame;
    bool hasGame;               // a game's boards are built: the selected one, or the tests' one
    CancellationTokenSource? gameJob;
    GameInstall? jobGame;       // the game being installed, updated or removed
    string jobText = "";
    double jobProgress;
    bool GameBusy => jobGame != null && jobGame == current;
    readonly Dictionary<string, GameInstall.UpdateFound> gameUpdates = new();
    readonly Dictionary<string, GameInstall.Release?> gameReleases = new();  // the latest release; missing = not looked at yet
    readonly HashSet<string> lookedUp = new();

    // The home screen's entries that aren't a catalog game: the launcher itself, and the tests' one game.
    internal const string LauncherEntry = "launcher", OneGameEntry = "game";
    string shown = "";          // the entry the pane shows: a game's id or one of the two above
    internal string ShownEntry => shown;
    string statusLine = "";     // the launcher's game: ready, no disc yet, running
    bool statusOk;

    void SetStatus(string text, bool ok)
    {
        statusLine = text;
        statusOk = ok;
        RefreshHome();
    }

    // The fields of a game (no window changes): its profile becomes the current one and its folders the launcher's.
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(paths), nameof(root), nameof(play), nameof(userData), nameof(configPath), nameof(modsDir), nameof(discDir))]
    void UseGame(GameInstall game)
    {
        var profile = game.Profile ?? throw new InvalidOperationException(game.Game.Title + " has no game.json.");
        current = game;
        hasGame = true;
        GameProfile.Use(profile);
        ModPatches.PatchBuilder.Enabled = profile.Has(GameProfile.ModPatches);
        paths = new DataPaths(game.ProgramFolder, game.GameFolder);
        (root, play, userData, configPath, modsDir, discDir) = (paths.Root, paths.Game, paths.UserData, paths.ConfigPath, paths.Mods, paths.Disc);
    }

    // Makes another installed game the launcher's: Play, Settings, Mods and Extras are then its. The first time,
    // the launcher offers to copy an earlier copy's files, as at its own start.
    internal async Task SelectGame(GameInstall game)
    {
        if (library == null || (game == current && hasGame && game.Profile == Game)) return;
        UseGame(game);
        library.Settings.SelectedGame = game.Game.Id;
        askedLayout = false;
        Prompts.SetFolder(play);
        discord.SetEnabled(false);  // another game's Discord application
        discord.SetPaused(GameRunning());
        if (enableServices) discord.SetEnabled(DiscordPresence.EnabledIn(new GameConfig(configPath)));
        if (enableServices) await DataImport.OfferAtStart(paths, AppTitle, this);
        AddGameBoards();
        if (enableServices) await InitializeHdrDefaults();
        RefreshDisc();
        FindControllerLibrary();
    }

    // The controller library again: a first game brings one when the launcher had none (Gamepads.Use does nothing once
    // one is loaded).
    void FindControllerLibrary()
    {
        if (library == null) return;
        gamepads.Use(library.ControllerFolder(current));
        if (enableServices && IsVisible) UpdateControllerOwnership();
    }

    // At start: the selected game's offer to copy an earlier copy's files (DataImport), before its pages are built.
    internal Task OfferImport() => hasGame ? DataImport.OfferAtStart(paths, AppTitle, this) : Task.CompletedTask;

    // No game: its menus go; the home screen still lists every game.
    internal void ClearGame()
    {
        foreach (var id in new[] { "settings", "mods", "extras" })
            if (boards.Remove(id, out var old)) stage.Children.Remove(old);
        current = null;
        hasGame = false;
        padStatus = null!;
        discord.SetEnabled(false);
        RefreshDisc();
    }

    // ----- The home screen -----
    static readonly Dictionary<string, Avalonia.Media.Imaging.Bitmap?> icons = new();

    // A game's small picture for the rail (art/games/<id>.png, built in); none for a game the launcher doesn't know yet.
    static Avalonia.Media.Imaging.Bitmap? EntryIcon(string id)
    {
        if (!icons.TryGetValue(id, out var icon)) icons[id] = icon = LoadBitmap("game-" + id + ".png");
        return icon;
    }

    static readonly Color Quiet = Argb(40, 255, 255, 255);

    HomeEntry Entry(GameInstall g)
    {
        gameUpdates.TryGetValue(g.Game.Id, out var update);
        bool looked = gameReleases.TryGetValue(g.Game.Id, out var release);
        var (badge, back, text) =
            jobGame == g ? ("Working", Purple, Cream)
            : g.Installed && update != null ? ("Update " + update.Version, Warn, Ink)
            : g.Installed ? ("Installed" + (g.Version != null ? " " + g.Version : ""), Good, Ink)
            : g.Game.Status == CatalogGame.State.Planned ? ("Planned", Quiet, CreamDim)
            : g.Game.Status == CatalogGame.State.ComingSoon && (!looked || release == null) ? ("Coming soon", Purple, Cream)
            : ("Not installed", Quiet, CreamDim);
        return new HomeEntry(g.Game.Id, g.Game.ShortTitle, badge, back, text, EntryIcon(g.Game.Id), !g.Installed);
    }

    // The entries and the shown one's pane again: after anything that changes what a game can do.
    internal void RefreshHome()
    {
        if (home == null) return;  // the constructor, before the screen is there
        var entries = new List<HomeEntry>();
        if (library == null) entries.Add(new(OneGameEntry, Game.ShortTitle, "", default, default, EntryIcon(Game.Id), false));
        else
        {
            entries.AddRange(library.Games.Select(Entry));
            entries.Add(new(LauncherEntry, "Launcher", Updater.AppVersion, Quiet, CreamDim, EntryIcon(LauncherEntry), false));
        }
        if (!entries.Any(e => e.Id == shown)) shown = current?.Game.Id ?? entries[0].Id;
        home.SetEntries(entries, shown, lastAtFoot: library != null);
        home.Show(shown == LauncherEntry ? LauncherPane()
                  : library?.Games.FirstOrDefault(g => g.Game.Id == shown) is { } game ? GamePane(game)
                  : OneGamePane());
    }

    // Shows a game's (or the launcher's) pane, as picking it in the rail does.
    internal void ShowEntry(string id)
    {
        shown = id;
        RefreshHome();
        if (OpenMenu == null) home.SelectFirst();
    }

    const string SettingsSub = "Display, graphics, controls", ModsSub = "Add mods, switch them on and off", ExtrasSub = "Disc, textures and more";

    // The tests' one game: Play and its three menus.
    HomePane OneGamePane() => new(Game.SceneTitle.Skip(1).ToArray(), statusLine, statusOk ? Good : Warn, null,
        new HomeAction("play", "Play", null, default, () => Run("play").Watch(), "Play"),
        new HomeAction[]
        {
            new("settings", "Settings", SettingsSub, CreamDim, () => Run("settings").Watch()),
            new("mods", "Mods", ModsSub, CreamDim, () => Run("mods").Watch()),
            new("extras", "Extras", ExtrasSub, CreamDim, () => Run("extras").Watch()),
        }, "");

    HomePane GamePane(GameInstall g)
    {
        bool installed = g.Installed, usable = GameLibrary.Usable(g), busy = jobGame != null, mine = jobGame == g;
        gameUpdates.TryGetValue(g.Game.Id, out var update);
        bool looked = gameReleases.TryGetValue(g.Game.Id, out var release);
        string name = g.Game.ShortTitle, text;
        Color colour = CreamDim;
        if (mine) { text = jobText; colour = Cream; }
        else if (installed)
        {
            var version = g.Version;
            text = "Installed" + (version != null ? ": version " + version : "") + ".";
            if (!usable)
            {
                text += g.ProfileError != null ? " Its game.json can't be read: " + g.ProfileError
                                               : " This version has its own launcher; update it to manage it here.";
                colour = Warn;
            }
            else colour = Good;
            if (update != null) { text += $" Version {update.Version} is out."; colour = Warn; }
            // The launcher's game also says how it stands (its disc, running).
            if (g == current && hasGame && statusLine.Length > 0)
            {
                text += "\n" + statusLine + ".";
                if (!statusOk) colour = Warn;
            }
        }
        else text = g.Game.Status switch
        {
            CatalogGame.State.Planned => "Not out yet: follow its project page.",
            CatalogGame.State.ComingSoon when !looked || release == null => "Not out yet: follow its project page.",
            _ when !looked => "Not installed. Looking for its download...",
            _ when release == null => "Not installed. There's no download for " + (OperatingSystem.IsWindows() ? "Windows" : "Linux") + " yet.",
            _ => $"Not installed. Version {release.Version}, a {Math.Max(1, release.AssetSize >> 20)} MB download.",
        };

        HomeAction? primary = null;
        if (mine) { }
        else if (usable) primary = new("play", "Play", null, default, () => PlayFrom(g).Watch(), "Play");
        else if (installed && g.ProgramExe != null) primary = new("own", "Open its launcher", null, default, () => OpenOwnLauncher(g).Watch());
        else if (!installed && release != null && g.Game.Status != CatalogGame.State.Planned)
            primary = new("install", "Install", null, default, () => InstallGame(g).Watch(), "Install", !busy);

        var tiles = new List<HomeAction>();
        if (usable && !mine)
        {
            tiles.Add(new("settings", "Settings", SettingsSub, CreamDim, () => OpenBoard(g, "settings").Watch()));
            tiles.Add(new("mods", "Mods", ModsSub, CreamDim, () => OpenBoard(g, "mods").Watch()));
            tiles.Add(new("extras", "Extras", ExtrasSub, CreamDim, () => OpenBoard(g, "extras").Watch()));
        }
        if (installed)
        {
            tiles.Add(update != null
                ? new("updates", "Update", $"To version {update.Version}; saves and settings stay", Warn, () => UpdateGame(g).Watch(), "Update", !busy)
                : new("updates", "Updates", "Look for a new version", CreamDim, () => CheckGame(g, manual: true).Watch(), "Check", !busy));
            tiles.Add(new("uninstall", "Uninstall", "Saves, settings, disc and mods stay", CreamDim, () => UninstallGame(g).Watch(), "Uninstall", !busy));
        }
        var url = g.Game.Page ?? g.Game.RepoUrl;
        if (g.Game.Status != CatalogGame.State.Planned)
            tiles.Add(new("page", "Project page", url.Replace("https://", "").TrimEnd('/'), CreamDim, () => Launcher.LaunchUriAsync(new Uri(url)).Watch()));
        string about = g.Game.About;
        if (primary?.Id == "install")
            about += $"\n\nInstall downloads {name} from its GitHub release" +
                     (OperatingSystem.IsWindows() ? " and runs its own installer (it gets a Start menu entry and runs without the launcher too)." : ".") +
                     " You need your own disc to play: the game asks for it on its first start.";
        return new HomePane(g.Game.SceneTitle.Skip(1).ToArray(), text, colour, mine ? jobProgress : null, primary, tiles, about);
    }

    HomePane LauncherPane()
    {
        string text = "Version " + Updater.AppVersion + ".";
        if (!string.IsNullOrEmpty(updateStatus?.Text)) text += "\n" + updateStatus.Text;
        var tiles = new List<HomeAction> { new("settings", "Settings", "Updates and the window", CreamDim, () => ShowBoard("launcher")) };
        if (updater.CanCheck)
            tiles.Add(new("check", "Updates", "Look for a new version", CreamDim, () => CheckForUpdates(manual: true).Watch(), "Check", !updating));
        tiles.Add(new("page", "Project page", Updater.RepoUrl.Replace("https://", ""), CreamDim, () => Launcher.LaunchUriAsync(new Uri(Updater.RepoUrl)).Watch()));
        tiles.Add(new("quit", "Quit", "Games it started keep running", CreamDim, Close, "Quit"));
        return new HomePane(new[] { "LAUNCHER" }, text, Cream, null, null, tiles,
            "One launcher for the FrightWorks games: it installs, updates and starts them, and has their settings. " +
            "Every game also runs without it, from its own Start menu entry or folder.");
    }

    // ----- The launcher's own menu: its updates and its window -----
    void BuildLauncher(MenuScreen board)
    {
        var page = board.Body;
        var lc = Section(page, "Updates");
        updateStatus = Indent(Hint(""));
        if (updater.CanCheck)
        {
            lc.Children.Add(UpdateBox());
            checkNow = new ActionRow("Check now", () => CheckForUpdates(manual: true).Watch(), "Check", "Looks for a new version of the launcher now.");
            lc.Children.Add(checkNow);
            lc.Children.Add(updateStatus);
            ShowUpdateState(null);
        }
        else
        {
            updateStatus.Text = "This launcher wasn't installed with its installer (a source build), so it doesn't look for its own updates.";
            lc.Children.Add(updateStatus);
        }
        lc = Section(page, "Window");
        lc.Children.Add(LauncherWindowRow());
    }

    // At start: the repo's catalog, the games' downloads and, when the player wants it, updates of the launcher and the
    // games. Nothing here stops the launcher: a failed look is only not shown.
    async Task StartLibrary()
    {
        var lib = library!;
        if (Environment.GetEnvironmentVariable(GameInstall.SourceVariable) == null &&
            await GameCatalog.Refresh(lib.Settings.Folder, CancellationToken.None) is { } catalog && lib.Replace(catalog))
            RefreshHome();  // a game added, or one now out
        await LookUpReleases();
        if (!updater.CheckAtStart) return;
        if (updater.CanCheck) await CheckForUpdates(manual: false);
        foreach (var g in lib.Games.Where(g => g.Installed).ToList()) await CheckGame(g, manual: false);
        var ready = lib.Games.Where(g => gameUpdates.ContainsKey(g.Game.Id) && GameLibrary.Usable(g)).ToList();
        if (ready.Count == 0 || !IsVisible || asking) return;
        asking = true;
        int pick;
        try
        {
            pick = await Dialogs.Choose(this, "Game updates", ready.Count == 1 ? $"{ready[0].Game.Title} {gameUpdates[ready[0].Game.Id].Version} is out" : "New versions are out", new[]
            {
                string.Join("\n", ready.Select(g => $"{g.Game.Title}: {g.Version ?? "?"} to {gameUpdates[g.Game.Id].Version}")),
                "Updating keeps your saves, settings, disc and mods. Each game's Updates tile has them too, and Launcher > Settings turns this question off.",
            }, ("Update now", true), ("Not now", false));
        }
        finally { asking = false; }
        if (pick != 0) return;
        foreach (var g in ready) await UpdateGame(g);
    }

    async Task LookUpReleases()
    {
        foreach (var g in library!.Games.Where(g => !g.Installed && g.Game.Status != CatalogGame.State.Planned && !lookedUp.Contains(g.Game.Id)).ToList())
        {
            try { gameReleases[g.Game.Id] = await g.Latest(CancellationToken.None); lookedUp.Add(g.Game.Id); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or System.Text.Json.JsonException)
            {
                gameReleases[g.Game.Id] = null;  // offline: no Install until the launcher looks again (its next start, or Check)
            }
            RefreshHome();
        }
    }

    async Task CheckGame(GameInstall g, bool manual)
    {
        if (!g.Installed || jobGame != null) return;
        try
        {
            if (await g.CheckUpdate(CancellationToken.None) is { } found) gameUpdates[g.Game.Id] = found;
            else gameUpdates.Remove(g.Game.Id);
        }
        catch (Exception e)
        {
            if (manual) await Dialogs.Message(this, $"Couldn't look for a new version of {g.Game.ShortTitle}: " + e.Message);
            return;
        }
        RefreshHome();
        if (manual && !gameUpdates.ContainsKey(g.Game.Id))
            await Dialogs.Message(this, $"{g.Game.ShortTitle} {g.Version} is the newest version.");
    }

    // One of a game's menus: the game becomes the launcher's first.
    async Task OpenBoard(GameInstall g, string id)
    {
        await SelectGame(g);
        if (g == current && boards.ContainsKey(id)) ShowBoard(id);
    }

    async Task PlayFrom(GameInstall g)
    {
        if (!GameLibrary.Usable(g)) { await OpenOwnLauncher(g); return; }
        if (jobGame == g) return;
        await SelectGame(g);
        CloseBoards();
        await Run("play");
    }

    // A release from before the shared launcher: its own launcher has its settings and disc setup.
    async Task OpenOwnLauncher(GameInstall g)
    {
        if (g.ProgramExe is not { } exe) return;
        try { Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false })?.Dispose(); }
        catch (Exception e) { await Dialogs.Message(this, $"{g.Game.ShortTitle} couldn't start: " + e.Message); }
    }

    // ----- Install, update, removal: one at a time, shown on the game's pane and in its rail entry -----
    async Task RunJob(GameInstall g, string start, Func<IProgress<GameInstall.Progress>, CancellationToken, Task> job)
    {
        if (jobGame != null) { await Dialogs.Message(this, $"Wait until {jobGame.Game.ShortTitle} is done."); return; }
        gameJob = new CancellationTokenSource();
        jobGame = g;
        jobText = start;
        jobProgress = 0;
        RefreshHome();
        var report = new Progress<GameInstall.Progress>(p =>
        {
            jobText = p.Text;
            jobProgress = p.Fraction;
            RefreshHome();
        });
        try { await job(report, gameJob.Token); }
        finally
        {
            jobGame = null;
            gameJob.Dispose();
            gameJob = null;
            RefreshHome();
            RefreshDisc();
        }
    }

    async Task InstallGame(GameInstall g)
    {
        if (!gameReleases.TryGetValue(g.Game.Id, out var release) || release == null) return;
        string? error = null;
        await RunJob(g, "Starting the download", async (report, cancel) =>
        {
            try { await g.Install(release, report, cancel); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (Exception e) { error = e.Message; }
        });
        if (error != null) { await Dialogs.Message(this, $"Installing {g.Game.ShortTitle} failed: {error}"); return; }
        gameUpdates.Remove(g.Game.Id);
        // The first game, or the one the player just got: the launcher's game.
        if (GameLibrary.Usable(g) && (!hasGame || current == null)) await SelectGame(g);
        else FindControllerLibrary();
        RefreshHome();
    }

    async Task UpdateGame(GameInstall g)
    {
        if (!gameUpdates.TryGetValue(g.Game.Id, out var found)) return;
        while (g.Running || (g == current && GameRunning()))
            if (!await Dialogs.OkCancel(this, $"Close {g.Game.ShortTitle} first, then press OK to update it.")) return;
        string? error = null;
        await RunJob(g, "Starting the download", async (report, cancel) =>
        {
            try { await g.Update(found, report, cancel); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (Exception e) { error = e.Message; }
        });
        if (error != null) { await Dialogs.Message(this, $"Updating {g.Game.ShortTitle} failed: {error}\n\nThe installed version is unchanged."); return; }
        gameUpdates.Remove(g.Game.Id);
        g.Forget();
        // The new version's profile and pages (a game that had its own launcher is the launcher's now).
        if (g == current && GameLibrary.Usable(g)) { hasGame = false; await SelectGame(g); }
        else if (!hasGame && GameLibrary.Usable(g)) await SelectGame(g);
        RefreshHome();
    }

    async Task UninstallGame(GameInstall g)
    {
        while (g.Running || (g == current && GameRunning()))
            if (!await Dialogs.OkCancel(this, $"Close {g.Game.ShortTitle} first, then press OK to uninstall it.")) return;
        int pick = await Dialogs.Choose(this, $"Uninstall {g.Game.ShortTitle}?", new[]
        {
            $"This removes the {g.Game.Title} program" + (OperatingSystem.IsWindows() ? ", its Start menu entry and its Apps entry." : "."),
            "Your saves, settings, disc, mods and texture packs stay where they are, and are used again if you install it again.",
        }, ("Cancel", true), ("Uninstall", false));
        if (pick != 1) return;
        if (g == current) ClearGame();
        string? error = null;
        await RunJob(g, "Uninstalling", async (report, cancel) =>
        {
            try { await g.Uninstall(cancel); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (Exception e) { error = e.Message; }
        });
        gameUpdates.Remove(g.Game.Id);
        lookedUp.Remove(g.Game.Id);
        if (error != null) await Dialogs.Message(this, $"Uninstalling {g.Game.ShortTitle} failed: {error}");
        if (!hasGame && library!.Startup() is { } other) await SelectGame(other);
        RefreshHome();
        await LookUpReleases();
    }
}
