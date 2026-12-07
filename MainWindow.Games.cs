using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static FrightWorks.Skin;

namespace FrightWorks;

// Games: a page for each FrightWorks game of the catalog (GameLibrary), where it is installed, updated, removed,
// played and chosen as the launcher's game (Settings, Mods and Extras are then its), and a Launcher page for the
// launcher's own version, updates and window. One install, update or removal runs at a time.
sealed partial class MainWindow
{
    // The launcher's games; null in the tests' one-game windows.
    internal static GameLibrary? Library;
    readonly GameLibrary? library;
    GameInstall? current;       // the selected game (library only)
    internal GameInstall? SelectedGame => current;
    internal bool HasGame => hasGame;
    bool hasGame;               // a game's boards are built: the selected one, or the tests' one
    CancellationTokenSource? gameJob;
    GameInstall? jobGame;       // the game being installed, updated or removed
    string jobText = "";
    bool GameBusy => jobGame != null && jobGame == current;
    internal readonly Dictionary<string, GamePage> gamePages = new();
    readonly Dictionary<string, GameInstall.UpdateFound> gameUpdates = new();
    readonly Dictionary<string, GameInstall.Release?> gameReleases = new();  // the latest release; missing = not looked at yet
    readonly HashSet<string> lookedUp = new();
    TextBlock? launcherVersion;

    internal sealed class GamePage
    {
        public required TextBlock Status;
        public required ActionRow Play, Select, Install, Update, Check, Remove, OwnLauncher;
        public required ThemedBar Bar;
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

    // Makes another installed game the launcher's: its title in the sky, its Settings, Mods and Extras. The first time,
    // the launcher offers to copy an earlier copy's files, as at its own start.
    internal async Task SelectGame(GameInstall game)
    {
        if (library == null || (game == current && hasGame && game.Profile == Game)) return;
        UseGame(game);
        library.Settings.SelectedGame = game.Game.Id;
        askedLayout = false;
        Prompts.SetFolder(play);
        scene.TitleLines = Game.SceneTitle;
        discord.SetEnabled(false);  // another game's Discord application
        discord.SetPaused(GameRunning());
        if (enableServices) discord.SetEnabled(DiscordPresence.EnabledIn(new GameConfig(configPath)));
        if (enableServices) await DataImport.OfferAtStart(paths, AppTitle, this);
        AddGameBoards();
        if (enableServices) await InitializeHdrDefaults();
        RefreshDisc();
        RefreshGames();
    }

    // At start: the selected game's offer to copy an earlier copy's files (DataImport), before its pages are built.
    internal Task OfferImport() => hasGame ? DataImport.OfferAtStart(paths, AppTitle, this) : Task.CompletedTask;

    // No game: back to the launcher's own title, and only Games.
    internal void ClearGame()
    {
        foreach (var id in new[] { "settings", "mods", "extras" })
            if (boards.Remove(id, out var old)) stage.Children.Remove(old);
        current = null;
        hasGame = false;
        padStatus = null!;
        scene.TitleLines = new[] { "FRIGHTWORKS", "LAUNCHER" };
        discord.SetEnabled(false);
        RefreshDisc();
    }

    // ----- The Games menu -----
    void BuildGames(MenuScreen board)
    {
        gamePages.Clear();
        foreach (var g in library!.Games)
        {
            var page = MenuScreen.NewPage();
            board.AddTab(g.Game.ShortTitle, page);
            var game = g;
            var card = Section(page, g.Game.Title, g.Game.StatusText);
            var gp = new GamePage
            {
                Status = Indent(Status()),
                Play = new ActionRow("Play", () => PlayFrom(game).Watch(), "Play", $"Starts {g.Game.ShortTitle}."),
                Select = new ActionRow("Settings, mods and extras", () => OpenGame(game).Watch(), "Choose",
                    $"Makes {g.Game.ShortTitle} the launcher's game: the title in the sky, Play, Settings, Mods and Extras are then its."),
                Install = new ActionRow("Install", () => InstallGame(game).Watch(), "Install",
                    $"Downloads {g.Game.ShortTitle} from its GitHub release and installs it" +
                    (OperatingSystem.IsWindows() ? " with its own installer (it gets a Start menu entry and runs without the launcher too)." : ".") +
                    " You need your own disc to play: the game asks for it on its first start."),
                Update = new ActionRow("Update", () => UpdateGame(game).Watch(), "Update",
                    "Downloads and installs the new version. Your saves, settings, disc and mods stay."),
                Check = new ActionRow("Check for updates", () => CheckGame(game, manual: true).Watch(), "Check", "Looks for a new version now."),
                Remove = new ActionRow("Uninstall", () => UninstallGame(game).Watch(), "Remove",
                    $"Removes the {g.Game.ShortTitle} program. Your saves, settings, disc and mods stay, for when you install it again."),
                OwnLauncher = new ActionRow("Open its own launcher", () => OpenOwnLauncher(game).Watch(), "Open",
                    "This version still has a launcher of its own: update it to manage it here."),
                Bar = Bar(),
            };
            gp.Bar.Maximum = 1000;
            card.Children.Add(gp.Status);
            card.Children.Add(gp.Bar);
            foreach (var row in new[] { gp.Play, gp.Select, gp.Install, gp.Update, gp.Check, gp.OwnLauncher, gp.Remove }) card.Children.Add(row);
            card.Children.Add(Indent(Hint(g.Game.About)));
            var url = g.Game.Page ?? g.Game.RepoUrl;
            if (g.Game.Status != CatalogGame.State.Planned)
                card.Children.Add(new ActionRow("Project page", () => Launcher.LaunchUriAsync(new Uri(url)).Watch(), "Open", url));
            gamePages[g.Game.Id] = gp;
        }

        // The launcher itself.
        var launcherPage = MenuScreen.NewPage();
        board.AddTab("Launcher", launcherPage);
        var lc = Section(launcherPage, LauncherTitle);
        launcherVersion = Indent(Status());
        launcherVersion.Text = "Version " + Updater.AppVersion;
        launcherVersion.Foreground = Brush(Cream);
        lc.Children.Add(launcherVersion);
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
        lc = Section(launcherPage, "Window");
        lc.Children.Add(LauncherWindowRow());
        lc = Section(launcherPage, "About");
        lc.Children.Add(Indent(Hint("One launcher for the FrightWorks games: it installs, updates and starts them, and has their settings. " +
                                    "Every game also runs without it, from its own Start menu entry or folder.")));
        lc.Children.Add(new ActionRow("Project page", () => Launcher.LaunchUriAsync(new Uri(Updater.RepoUrl)).Watch(), "Open", Updater.RepoUrl));
        lc.Children.Add(new ActionRow("Quit the launcher", Close, "Quit", "Closes the launcher. Games it started keep running."));
        RefreshGames();
    }

    internal void RefreshGames()
    {
        if (library == null) return;
        foreach (var g in library.Games)
        {
            if (!gamePages.TryGetValue(g.Game.Id, out var page)) continue;
            bool installed = g.Installed, usable = GameLibrary.Usable(g), busy = jobGame != null, mine = jobGame == g;
            gameUpdates.TryGetValue(g.Game.Id, out var update);
            bool looked = gameReleases.TryGetValue(g.Game.Id, out var release);
            string text;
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
                if (g == current && hasGame) text += " This is the launcher's game.";
            }
            else text = g.Game.Status switch
            {
                CatalogGame.State.Planned => "Not out yet: follow its project page.",
                CatalogGame.State.ComingSoon when !looked || release == null => "Not out yet: follow its project page.",
                _ when !looked => "Not installed. Looking for its download...",
                _ when release == null => "Not installed. There's no download for " + (OperatingSystem.IsWindows() ? "Windows" : "Linux") + " yet.",
                _ => $"Not installed. Version {release.Version}, a {Math.Max(1, release.AssetSize >> 20)} MB download.",
            };
            page.Status.Text = text;
            page.Status.Foreground = Brush(colour);
            page.Bar.IsVisible = mine;
            page.Play.IsVisible = installed && !mine;
            page.Select.IsVisible = usable && !(g == current && hasGame) && !mine;
            page.Install.IsVisible = !installed && release != null && g.Game.Status != CatalogGame.State.Planned;
            page.Update.IsVisible = installed && update != null;
            page.Update.Label = update != null ? "Update to version " + update.Version : "Update";
            page.Check.IsVisible = installed;
            page.OwnLauncher.IsVisible = installed && !usable && g.ProgramExe != null && !mine;
            page.Remove.IsVisible = installed;
            foreach (var row in new[] { page.Install, page.Update, page.Check, page.Remove }) row.IsEnabled = !busy;
        }
        if (boards.TryGetValue("games", out var board) && board.IsVisible && board.Selected is { } selected && (!selected.IsEffectivelyVisible || !selected.IsEffectivelyEnabled))
            board.SelectFirst();
    }

    // At start: the repo's catalog, the games' downloads and, when the player wants it, updates of the launcher and the
    // games. Nothing here stops the launcher: a failed look is only not shown.
    async Task StartLibrary()
    {
        var lib = library!;
        if (Environment.GetEnvironmentVariable(GameInstall.SourceVariable) == null &&
            await GameCatalog.Refresh(lib.Settings.Folder, CancellationToken.None) is { } catalog && lib.Replace(catalog))
            RebuildGames();
        if (!hasGame && !lib.Games.Any(g => g.Installed)) ShowBoard("games");  // nothing to play yet: what to install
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
                "Updating keeps your saves, settings, disc and mods. Games has the updates too, and Games > Launcher turns this question off.",
            }, ("Update now", true), ("Not now", false));
        }
        finally { asking = false; }
        if (pick != 0) return;
        foreach (var g in ready) await UpdateGame(g);
    }

    // The Games menu again, for a changed catalog (a game added, or one now out).
    void RebuildGames()
    {
        if (!boards.Remove("games", out var old)) return;
        bool shown = old.IsVisible;
        stage.Children.Remove(old);
        AddBoard("games", "Games", BuildGames);
        if (shown) ShowBoard("games");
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
            RefreshGames();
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
        RefreshGames();
        if (manual && !gameUpdates.ContainsKey(g.Game.Id))
            await Dialogs.Message(this, $"{g.Game.ShortTitle} {g.Version} is the newest version.");
    }

    async Task OpenGame(GameInstall g)
    {
        await SelectGame(g);
        CloseBoards();
    }

    async Task PlayFrom(GameInstall g)
    {
        if (!GameLibrary.Usable(g)) { await OpenOwnLauncher(g); return; }
        if (jobGame == g) return;
        await SelectGame(g);
        CloseBoards();
        await OnSign("play");
    }

    // A release from before the shared launcher: its own launcher has its settings and disc setup.
    async Task OpenOwnLauncher(GameInstall g)
    {
        if (g.ProgramExe is not { } exe) return;
        try { Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false })?.Dispose(); }
        catch (Exception e) { await Dialogs.Message(this, $"{g.Game.ShortTitle} couldn't start: " + e.Message); }
    }

    // ----- Install, update, removal: one at a time, shown on the game's page and (for the selected game) the main screen -----
    async Task RunJob(GameInstall g, string start, Func<IProgress<GameInstall.Progress>, CancellationToken, Task> job)
    {
        if (jobGame != null) { await Dialogs.Message(this, $"Wait until {jobGame.Game.ShortTitle} is done."); return; }
        gameJob = new CancellationTokenSource();
        jobGame = g;
        jobText = start;
        var page = gamePages.GetValueOrDefault(g.Game.Id);
        if (page != null) page.Bar.Value = 0;
        RefreshGames();
        var report = new Progress<GameInstall.Progress>(p =>
        {
            jobText = p.Text;
            if (page != null) { page.Bar.Value = (int)Math.Round(Math.Clamp(p.Fraction, 0, 1) * 1000); page.Status.Text = p.Text; }
            if (g == current) scene.SetStatus($"{g.Game.ShortTitle}: {p.Text}", false);
        });
        try { await job(report, gameJob.Token); }
        finally
        {
            jobGame = null;
            gameJob.Dispose();
            gameJob = null;
            RefreshGames();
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
        RefreshGames();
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
        RefreshGames();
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
        RefreshGames();
        await LookUpReleases();
    }
}
