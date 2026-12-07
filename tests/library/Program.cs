using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrightWorks;

// The launcher's games: the catalog, finding installs and their profiles, and the Games menu on the real window
// (Avalonia's headless platform), with made-up games installed in a scratch folder (GameInstall.RootOverride, the
// launcher's own files in LauncherData there). Never touches the player's games, settings or the network.
// With --velopack <vpk.exe> (Windows) it also installs, updates and removes a made-up game for real through Velopack:
// that game's helper is built from helper/ (dotnet), packed twice with vpk into a local feed (FRIGHTWORKS_GAMES_SOURCE),
// installed to %LOCALAPPDATA%\FrightWorks-LibraryTest (with a Start menu entry and an Apps entry while it runs) and
// uninstalled at the end.
static class LauncherLibraryTests
{
    static int checks;

    static void Check(bool condition, string message)
    {
        checks++;
        if (!condition) throw new InvalidOperationException(message);
    }

    static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    // Runs a task on the UI thread to its end (5 minutes at most: a stuck installer fails the test, not hangs it).
    static T Wait<T>(Task<T> task)
    {
        var until = DateTime.UtcNow.AddMinutes(5);
        while (!task.IsCompleted)
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("A task didn't finish in 5 minutes.");
            Pump(); Thread.Sleep(5);
        }
        return task.GetAwaiter().GetResult();
    }

    static void Wait(Task task) => Wait(task.ContinueWith(t => { t.GetAwaiter().GetResult(); return 0; }, TaskScheduler.Default));

    static List<string> Texts(Visual v) => v.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "")
        .Concat(v.GetVisualDescendants().OfType<MenuRow>().Where(r => r.IsEffectivelyVisible).Select(r => r.Label)).ToList();

    static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    static int Main(string[] args)
    {
        string? vpk = null;
        var rest = new List<string>();
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--velopack" && i + 1 < args.Length) vpk = args[++i];
            else rest.Add(args[i]);
        if (rest.Count != 1)
        {
            Console.Error.WriteLine("Usage: LauncherLibraryTests <scratch-output-directory> [--velopack <vpk.exe>]");
            return 2;
        }
        string output = Path.GetFullPath(rest[0]);
        string fixture = Path.Combine(output, "fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                  .WithInterFont().SetupWithoutStarting();
        try
        {
            CheckCatalog(fixture);
            CheckInstalls(fixture);
            CheckWindow(fixture, output);
            if (OperatingSystem.IsLinux()) CheckTarball(fixture);
            if (vpk != null)
            {
                if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("--velopack is for Windows.");
                CheckVelopack(fixture, vpk);
            }
            Console.WriteLine($"PASS {checks} library assertions" +
                              (OperatingSystem.IsLinux() ? ", with a .tar.gz install, update and removal." :
                               vpk == null ? " (no Velopack install: --velopack <vpk.exe> adds it)." : ", with a real Velopack install, update and removal."));
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 1;
        }
        finally
        {
            GameInstall.RootOverride = null;
            try { Directory.Delete(fixture, true); } catch (Exception) { }
        }
    }

    // ----- The catalog -----
    static void CheckCatalog(string fixture)
    {
        var built = GameCatalog.BuiltIn();
        Check(built.Select(g => g.Id).SequenceEqual(new[] { "no100f", "unmasked", "mayhem" }), "The built-in catalog isn't no100f, unmasked, mayhem");
        Check(built[0].Status == CatalogGame.State.Available && built[1].Status == CatalogGame.State.ComingSoon && built[2].Status == CatalogGame.State.Planned,
              "The built-in catalog's statuses are wrong");
        Check(built[0].PackId == "FrightWorks" && built[0].ExePrefix == "FrightWorks-No100F" && built[1].PackId == "FrightWorks-Unmasked",
              "The built-in catalog's install names don't match the games' (game.json installer.packId, exePrefix)");
        Check(built[2].Title == "FrightWorks: Mystery Mayhem", "Mayhem's title");

        const string good = """{ "games": [ { "id": "a", "title": "A", "shortTitle": "A", "sceneTitle": ["X", "A"], "status": "available", "repo": "o/a", "packId": "A", "exePrefix": "A", "about": "." } ] }""";
        Check(GameCatalog.Parse(good).Single().Page == null, "An optional page isn't null");
        foreach (var (bad, why) in new[]
                 {
                     (good.Replace("\"available\"", "\"soon\""), "an unknown status"),
                     (good.Replace("\"sceneTitle\": [\"X\", \"A\"], ", ""), "no sceneTitle"),
                     (good.Replace("\"exePrefix\": \"A\"", "\"exePrefix\": \"A B\""), "an exePrefix with a space"),
                     (good.Replace("\"repo\": \"o/a\", ", ""), "no repo"),
                     (good.Replace("] }", ", " + good[(good.IndexOf('[') + 1)..good.LastIndexOf(']')] + "] }"), "a game twice"),
                     ("""{ "games": [] }""", "no games"),
                 })
        {
            bool refused = false;
            try { GameCatalog.Parse(bad); } catch (InvalidDataException) { refused = true; }
            Check(refused, "A catalog with " + why + " was accepted");
        }

        // The last catalog read from the repo wins over the built-in one; a broken one doesn't.
        var cache = Path.Combine(fixture, "catalog-cache");
        Directory.CreateDirectory(cache);
        File.WriteAllText(Path.Combine(cache, "catalog.json"), good);
        Check(GameCatalog.Load(cache).Single().Id == "a", "The saved catalog isn't used");
        File.WriteAllText(Path.Combine(cache, "catalog.json"), "{ \"games\": 3 }");
        Check(GameCatalog.Load(cache).Count == 3, "A broken saved catalog wasn't replaced by the built-in one");

        // A new catalog keeps the installs of the games it didn't change.
        var library = new GameLibrary(new LauncherSettings(cache), built);
        var first = library.Games[0];
        Check(!library.Replace(built), "The same catalog counted as new");
        var changed = built.Select(g => g.Id == "unmasked" ? g with { Status = CatalogGame.State.Available } : g).ToList();
        Check(library.Replace(changed) && library.Games[0] == first && library.Games[1].Game.Status == CatalogGame.State.Available,
              "A changed catalog didn't replace only the changed game");

        Check(GameInstall.Newer("1.3.0", "1.2.1") && GameInstall.Newer("v1.10.0", "1.9.9") && !GameInstall.Newer("1.2.1", "1.2.1") &&
              !GameInstall.Newer("1.2.0", "1.2.1") && GameInstall.Newer("1.0.0", null) && !GameInstall.Newer("junk", "1.0.0"),
              "Version comparison is wrong");
    }

    // ----- Made-up games -----
    static string Profile(string id, string prefix, string title, params string[] scene) => $$"""
        {
          "id": "{{id}}", "name": "FrightWorks", "title": "{{title}}", "shortTitle": "{{title}}",
          "sceneTitle": [{{string.Join(", ", scene.Select(s => "\"" + s + "\""))}}],
          "exePrefix": "{{prefix}}", "repo": "FrightWorks/{{prefix}}",
          "disc": { "id": "GTST78", "name": "Test Disc", "region": "USA", "help": "Your own test disc." },
          "folders": { "data": "{{prefix}}-Data", "user": "{{prefix}}", "linux": "{{prefix}}" },
          "installer": { "packId": "{{prefix}}" },
          "features": [],
          "credits": "Made for the library tests."
        }
        """;

    static CatalogGame Entry(string id, string prefix, CatalogGame.State status = CatalogGame.State.Available) =>
        new(id, "FrightWorks: " + id, id, new[] { "FRIGHTWORKS", id.ToUpperInvariant() }, status, "FrightWorks/" + prefix, null, prefix, prefix, "About " + id + ".");

    // A game's install as its installer leaves it: the helper (or an old launcher) on top, the game and its game.json in
    // data/, the version. The portable marker keeps its settings in the fixture.
    static void FakeInstall(string root, CatalogGame game, string version, string? profile, bool oldLauncher = false)
    {
        string program = OperatingSystem.IsWindows() ? Path.Combine(root, game.PackId, "current") : Path.Combine(root, game.Id);
        string data = Path.Combine(program, "data");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, Exe(game.ExePrefix + "-Game")), "not a real game");
        File.WriteAllText(Path.Combine(data, "portable.txt"), "");
        File.WriteAllText(Path.Combine(program, Exe(game.ExePrefix + (oldLauncher ? "-Launcher" : ""))), "not a real helper");
        if (profile != null) File.WriteAllText(Path.Combine(data, GameProfile.FileName), profile);
        if (OperatingSystem.IsWindows())
            File.WriteAllText(Path.Combine(program, "sq.version"),
                $"<?xml version=\"1.0\"?><package xmlns=\"http://schemas.microsoft.com/packaging/2010/07/nuspec.xsd\"><metadata><id>{game.PackId}</id><version>{version}</version></metadata></package>");
        else File.WriteAllText(Path.Combine(program, "version.txt"), version + "\n");
    }

    static void CheckInstalls(string fixture)
    {
        var root = Path.Combine(fixture, "installs-a");
        GameInstall.RootOverride = root;
        var settings = new LauncherSettings(Path.Combine(fixture, "LauncherData-a"));
        var a = Entry("gamea", "FrightWorks-GameA");
        var b = Entry("gameb", "FrightWorks-GameB");
        var c = Entry("gamec", "FrightWorks-GameC");
        FakeInstall(root, a, "1.2.3", Profile("gamea", "FrightWorks-GameA", "Game A", "FRIGHTWORKS", "GAME A"));
        FakeInstall(root, b, "1.0.0", null, oldLauncher: true);
        var library = new GameLibrary(settings, new[] { a, b, c });
        var (ia, ib, ic) = (library.Games[0], library.Games[1], library.Games[2]);
        Check(ia.Installed && ia.Version == "1.2.3" && ia.Profile?.Id == "gamea" && GameLibrary.Usable(ia) &&
              ia.ProgramExe == Path.Combine(ia.ProgramFolder, Exe("FrightWorks-GameA")), "An installed game with its game.json isn't found as one");
        Check(ib.Installed && ib.Profile == null && !GameLibrary.Usable(ib) && ib.ProgramExe?.EndsWith(Exe("FrightWorks-GameB-Launcher")) == true,
              "A release with its own launcher isn't found as one");
        Check(!ic.Installed && ic.Version == null && ic.Profile == null, "A game that isn't installed counts as installed");
        Check(!ia.Running && !ib.Running, "A made-up install counts as running");
        Check(library.Startup() == ia, "The first usable game isn't the one shown at start");
        settings.SelectedGame = "gameb";
        Check(library.Startup() == ia, "A game with its own launcher was chosen at start");
        Check(settings.SelectedGame == "gameb" && File.Exists(settings.ConfigPath), "Launcher.toml didn't keep the selected game");

        // The controller library: none installed, the launcher's own folder. On Windows a copy outside the game's folder
        // (the launcher keeps it loaded, which would block that game's update and removal), refreshed when the game's changes.
        Check(library.ControllerFolder(ia) == AppContext.BaseDirectory, "With no SDL3 in any game the controller folder isn't the launcher's");
        var sdl = Path.Combine(ib.GameFolder, Gamepads.LibraryName);
        File.WriteAllText(sdl, "sdl one");
        var pads = library.ControllerFolder(ia);
        if (OperatingSystem.IsWindows())
        {
            Check(pads == Path.Combine(settings.Folder, "controllers", "gameb") && File.ReadAllText(Path.Combine(pads, Gamepads.LibraryName)) == "sdl one",
                  "The controller library isn't a copy in the launcher's folder: " + pads);
            File.WriteAllText(sdl, "sdl two, a newer one");
            library.ControllerFolder(ia);
            Check(File.ReadAllText(Path.Combine(pads, Gamepads.LibraryName)) == "sdl two, a newer one", "The controller library copy wasn't refreshed");
        }
        else Check(pads == ib.GameFolder, "On Linux the controller library isn't the game's own: " + pads);
        File.Delete(sdl);

        File.WriteAllText(Path.Combine(ia.GameFolder, GameProfile.FileName), "{ broken");
        ia.Forget();
        Check(ia.Profile == null && ia.ProfileError != null && !GameLibrary.Usable(ia), "A broken game.json counts as usable");
    }

    // ----- The window -----
    static void CheckWindow(string fixture, string output)
    {
        var root = Path.Combine(fixture, "installs-w");
        GameInstall.RootOverride = root;
        var settings = new LauncherSettings(Path.Combine(fixture, "LauncherData-w"));
        var a = Entry("gamea", "FrightWorks-GameA");
        var d = Entry("gamed", "FrightWorks-GameD");
        var soon = Entry("soon", "FrightWorks-Soon", CatalogGame.State.ComingSoon);
        var planned = Entry("planned", "FrightWorks-Planned", CatalogGame.State.Planned);
        var catalog = new[] { a, d, soon, planned };
        var library = new GameLibrary(settings, catalog);

        // Nothing installed: the launcher's own title, only Games, and every sign opens it.
        var empty = new MainWindow(null, enableServices: false, library: library);
        empty.Show();
        Pump();
        Check(!empty.HasGame && empty.SelectedGame == null && empty.boards.Keys.SequenceEqual(new[] { "games" }), "With no game the window has other menus than Games");
        Check(empty.scene.TitleLines.SequenceEqual(new[] { "FRIGHTWORKS", "LAUNCHER" }), "With no game the title isn't the launcher's");
        Check(empty.Title == MainWindow.LauncherTitle, "The window title isn't the launcher's");
        Wait(empty.OnSign("settings"));
        Check(empty.boards["games"].IsVisible, "Settings with no game didn't open Games");
        var games = empty.boards["games"];
        Check(games.TabCount == 5, $"Games has {games.TabCount} tabs, not one per game and the launcher's");
        var texts = new List<string>();
        for (int tab = 0; tab < games.TabCount; tab++)
        {
            games.SelectTab(tab);
            Pump();
            texts.AddRange(Texts(games));
            empty.SaveShot(Path.Combine(output, $"library-empty-{tab}.png"));
        }
        Check(texts.Count(t => t == "Not out yet: follow its project page.") == 2 && texts.Contains("Not installed. Looking for its download..."),
              "Games doesn't say which games are coming, planned or not installed: " + string.Join(" | ", texts));
        Check(!texts.Contains("Install") && !texts.Contains("Uninstall") && !texts.Contains("Play"), "Games offers Install, Uninstall or Play with nothing to do it with");
        Check(texts.Contains("Quit the launcher") && texts.Contains("Launcher window"), "Games > Launcher is missing its rows");
        empty.CloseBoards();
        Wait(empty.OnSign("exit"));
        Check(games.IsVisible, "The Games sign didn't open Games");
        empty.Close();
        Pump();

        // Two games installed: the one picked last time is shown, with its menus.
        FakeInstall(root, a, "1.2.3", Profile("gamea", "FrightWorks-GameA", "Game A", "FRIGHTWORKS", "GAME A"));
        FakeInstall(root, d, "2.0.0", Profile("gamed", "FrightWorks-GameD", "Game D", "FRIGHTWORKS", "GAME", "D"));
        settings.SelectedGame = "gamed";
        library = new GameLibrary(settings, catalog);
        var window = new MainWindow(null, enableServices: false, library: library);
        window.Show();
        Pump();
        Check(window.HasGame && window.SelectedGame?.Game.Id == "gamed" && GameProfile.Current.Id == "gamed", "The game picked last time isn't shown");
        Check(window.scene.TitleLines.SequenceEqual(new[] { "FRIGHTWORKS", "GAME", "D" }), "The title isn't the selected game's");
        Check(new[] { "games", "settings", "mods", "extras" }.All(window.boards.ContainsKey), "The selected game's menus aren't built");
        Check(window.paths.Game == library.Games[1].GameFolder && window.paths.Portable, "The window doesn't use the selected game's folders");
        var extras = window.boards["extras"];
        extras.SelectTab(4);
        window.ShowBoard("extras");
        Pump();
        Check(Texts(extras).Contains("FrightWorks v2.0.0"), "Extras > About doesn't show the installed version: " + string.Join(" | ", Texts(extras)));
        window.ShowBoard("games");
        window.boards["games"].SelectTab(1);
        Pump();
        var page = window.gamePages["gamed"];
        Check(page.Status.Text == "Installed: version 2.0.0. This is the launcher's game.", "Game D's status: " + page.Status.Text);
        Check(page.Play.IsVisible && !page.Select.IsVisible && page.Check.IsVisible && page.Remove.IsVisible && !page.Install.IsVisible && !page.Update.IsVisible,
              "Game D's rows aren't those of the installed, selected game");
        var pageA = window.gamePages["gamea"];
        Check(pageA.Select.IsVisible && pageA.Status.Text == "Installed: version 1.2.3.", "Game A isn't offered as another game to choose: " + pageA.Status.Text);
        window.SaveShot(Path.Combine(output, "library-two-games.png"));

        // Switching: game A's title, profile, folders and menus, and Launcher.toml remembers it.
        Wait(window.SelectGame(library.Games[0]));
        Pump();
        Check(window.SelectedGame?.Game.Id == "gamea" && GameProfile.Current.Id == "gamea" && settings.SelectedGame == "gamea", "Switching to game A didn't");
        Check(window.scene.TitleLines.SequenceEqual(new[] { "FRIGHTWORKS", "GAME A" }) && window.paths.Game == library.Games[0].GameFolder,
              "After the switch the title or folders are still game D's");
        Check(window.boards["settings"].Parent != null && window.boards.Count == 4, "The menus weren't rebuilt once for game A");
        Check(window.gamePages["gamed"].Select.IsVisible && !window.gamePages["gamea"].Select.IsVisible, "Games didn't follow the switch");

        // The selected game removed: back to Games only, until another is chosen.
        window.ClearGame();
        Pump();
        Check(!window.HasGame && window.boards.Keys.SequenceEqual(new[] { "games" }) && window.scene.TitleLines[1] == "LAUNCHER", "Clearing the game left its menus");
        Wait(window.SelectGame(library.Games[1]));
        Check(window.HasGame && window.boards.Count == 4, "Choosing a game after none didn't build its menus");
        window.Close();
        Pump();
        MainWindow.Library = null;
    }

    // ----- An install, update and removal from a release's .tar.gz (Linux) -----
    // All in the fixture: the launcher's games folder is in its data folder there.
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    static void CheckTarball(string fixture)
    {
        GameInstall.RootOverride = null;
        const string prefix = "FrightWorks-TarTest";
        var game = Entry("tartest", prefix);
        var install = new GameInstall(game, new LauncherSettings(Path.Combine(fixture, "LauncherData-t")));
        var feed = Path.Combine(fixture, "tar-source", game.Id);
        Directory.CreateDirectory(feed);
        Environment.SetEnvironmentVariable(GameInstall.SourceVariable, Path.GetDirectoryName(feed));
        const UnixFileMode exec = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                  UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
        // The portable folder as the game's package script makes it: the helper on top, the game, its profile, the
        // portable marker and an empty UserData in data/.
        void Release(string version)
        {
            foreach (var old in Directory.GetFiles(feed)) File.Delete(old);
            var stage = Path.Combine(fixture, "tar-stage-" + version);
            var top = Path.Combine(stage, "FrightWorks");
            Directory.CreateDirectory(Path.Combine(top, "data", "UserData", "mods"));
            File.WriteAllText(Path.Combine(top, prefix), "#!/bin/sh\necho helper " + version + "\n");
            File.WriteAllText(Path.Combine(top, "data", prefix + "-Game"), "#!/bin/sh\necho game\n");
            File.SetUnixFileMode(Path.Combine(top, prefix), exec);
            File.SetUnixFileMode(Path.Combine(top, "data", prefix + "-Game"), exec);
            File.WriteAllText(Path.Combine(top, "data", "portable.txt"), "portable");
            File.WriteAllText(Path.Combine(top, "data", GameProfile.FileName), Profile(game.Id, prefix, "Tar Test", "FRIGHTWORKS", "TAR TEST"));
            using var file = File.Create(Path.Combine(feed, $"FrightWorks-{version}-Linux-x64.tar.gz"));
            using var gz = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionLevel.Fastest);
            System.Formats.Tar.TarFile.CreateFromDirectory(stage, gz, includeBaseDirectory: false);
        }
        try
        {
            Release("1.0.0");
            var release = Wait(install.Latest(CancellationToken.None));
            Check(release?.Version == "1.0.0" && release.LocalFile != null, "The local .tar.gz release wasn't found: " + release);
            Wait(install.Install(release!, new Progress<GameInstall.Progress>(_ => { }), CancellationToken.None));
            install.Forget();
            Check(install.Installed && install.Version == "1.0.0" && install.Profile?.Id == game.Id && GameLibrary.Usable(install),
                  "After unpacking, the game isn't there with its version and profile");
            Check(install.InstallRoot == Path.Combine(fixture, "LauncherData-t", "games", game.Id), "The game isn't in the launcher's games folder: " + install.InstallRoot);
            Check(!File.Exists(Path.Combine(install.GameFolder, "portable.txt")) && !Directory.Exists(Path.Combine(install.GameFolder, "UserData")),
                  "The install kept the portable marker or the empty UserData (the player's files would go into the install)");
            Check(install.ProgramExe == Path.Combine(install.ProgramFolder, prefix) &&
                  File.GetUnixFileMode(install.ProgramExe).HasFlag(UnixFileMode.UserExecute) &&
                  File.GetUnixFileMode(install.GameExe).HasFlag(UnixFileMode.UserExecute), "The helper or the game lost its executable bit");
            Check(Wait(install.CheckUpdate(CancellationToken.None)) == null, "The installed version has an update");
            Check(!Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(install.InstallRoot)!).Any(e => e != install.InstallRoot),
                  "Unpacking left a staging folder beside the install");

            Release("1.0.1");
            var found = Wait(install.CheckUpdate(CancellationToken.None));
            Check(found?.Version == "1.0.1", "Version 1.0.1 wasn't found as an update: " + found?.Version);
            Wait(install.Update(found!, new Progress<GameInstall.Progress>(_ => { }), CancellationToken.None));
            install.Forget();
            Check(install.Installed && install.Version == "1.0.1" && File.ReadAllText(install.ProgramExe!).Contains("helper 1.0.1"),
                  "After the update the version is " + install.Version);
            Check(!Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(install.InstallRoot)!).Any(e => e != install.InstallRoot),
                  "The update left the old copy or a staging folder beside the install");

            Wait(install.Uninstall(CancellationToken.None));
            install.Forget();
            Check(!install.Installed && !Directory.Exists(install.InstallRoot), "After uninstalling the game is still there");
        }
        finally
        {
            Environment.SetEnvironmentVariable(GameInstall.SourceVariable, null);
        }
    }

    // ----- A real install, update and removal through Velopack (Windows) -----
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static void CheckVelopack(string fixture, string vpk)
    {
        GameInstall.RootOverride = null;  // Velopack installs where it always does
        const string prefix = "FrightWorks-LibraryTest";
        var game = Entry("librarytest", prefix);
        var install = new GameInstall(game, new LauncherSettings(Path.Combine(fixture, "LauncherData-v")));
        if (Directory.Exists(install.InstallRoot)) throw new InvalidOperationException($"{install.InstallRoot} is already there: remove it first.");
        string launcherRepo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        if (!File.Exists(Path.Combine(launcherRepo, "helper", "FrightWorks.Helper.csproj")))
            throw new InvalidOperationException("Run the tests from the launcher repo's tests/library (its helper/ is two folders up): " + launcherRepo);

        // A made-up game repo, its helper, and two releases of it in a local feed.
        var repo = Path.Combine(fixture, "game-repo");
        Directory.CreateDirectory(Path.Combine(repo, "launcher-game"));
        File.WriteAllText(Path.Combine(repo, "launcher-game", "game.json"), Profile(game.Id, prefix, "Library Test", "FRIGHTWORKS", "LIBRARY TEST"));
        var source = Path.Combine(fixture, "source");
        var feed = Path.Combine(source, game.Id);
        Directory.CreateDirectory(feed);
        Environment.SetEnvironmentVariable(GameInstall.SourceVariable, source);
        void Release(string version)
        {
            File.WriteAllText(Path.Combine(repo, "version.props"), $"<Project><PropertyGroup><Version>{version}</Version></PropertyGroup></Project>");
            var stage = Path.Combine(fixture, "stage-" + version);
            Run("dotnet", "publish", Path.Combine(launcherRepo, "helper", "FrightWorks.Helper.csproj"), "-c", "Release", "-r", "win-x64", "--self-contained", "true",
                "-p:PublishSingleFile=true", "-p:GameRepo=" + repo, "-o", stage);
            var data = Path.Combine(stage, "data");
            Directory.CreateDirectory(data);
            File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(data, prefix + "-Game.exe"), true);  // a stand-in game
            File.Copy(Path.Combine(repo, "launcher-game", "game.json"), Path.Combine(data, GameProfile.FileName), true);
            Run(vpk, "pack", "--packId", prefix, "--packVersion", version, "--packDir", stage, "--mainExe", prefix + ".exe", "--packTitle", "FrightWorks Library Test",
                "--outputDir", feed, "--yes");
        }
        try
        {
            Release("1.0.0");
            var release = Wait(install.Latest(CancellationToken.None));
            Check(release?.Version == "1.0.0" && release.LocalFile != null, "The local feed's release wasn't found: " + release);
            var steps = new List<string>();
            Wait(install.Install(release!, new Progress<GameInstall.Progress>(p => steps.Add(p.Text)), CancellationToken.None));
            install.Forget();
            Check(install.Installed && install.Version == "1.0.0" && install.Profile?.Id == game.Id && GameLibrary.Usable(install),
                  "After installing, the game isn't there with its version and profile");
            Check(File.Exists(Path.Combine(install.InstallRoot, "Update.exe")), "The install has no Update.exe");
            Thread.Sleep(1500);
            Check(!install.Running, "The installer started the game (the helper should stop for FRIGHTWORKS_INSTALLED_BY_LAUNCHER)");

            Release("1.0.1");
            var found = Wait(install.CheckUpdate(CancellationToken.None));
            Check(found?.Version == "1.0.1", "Version 1.0.1 wasn't found as an update: " + found?.Version);
            Wait(install.Update(found!, new Progress<GameInstall.Progress>(_ => { }), CancellationToken.None));
            install.Forget();
            Check(install.Installed && install.Version == "1.0.1", "After the update the version is " + install.Version);
            Check(Wait(install.CheckUpdate(CancellationToken.None)) == null, "The newest version still has an update");
        }
        finally
        {
            if (File.Exists(Path.Combine(install.InstallRoot, "Update.exe")))
            {
                Wait(install.Uninstall(CancellationToken.None));
                Check(!install.Installed, "After uninstalling the game is still there");
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + prefix);
                Check(key == null, "The uninstall left its Apps entry");
            }
            Environment.SetEnvironmentVariable(GameInstall.SourceVariable, null);
        }
    }

    static void Run(string exe, params string[] args)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"{Path.GetFileName(exe)} {string.Join(' ', args)} failed ({p.ExitCode}):\n{stdout.Result}\n{stderr.Result}");
    }
}
