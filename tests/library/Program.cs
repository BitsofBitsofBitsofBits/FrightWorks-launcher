using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FrightWorks;

// The launcher's games: the catalog, finding installs and their profiles, and the home screen on the real window, driven
// with made-up controller input, the keyboard and the mouse
// (Avalonia's headless platform), with made-up games installed in a scratch folder (GameInstall.RootOverride, the
// launcher's own files in LauncherData there). Never touches the player's games, settings or the network.
// With --velopack <vpk.exe> (Windows) it also installs, updates and removes a made-up game for real through Velopack:
// that game's helper is built from helper/ (dotnet), packed twice with vpk into a local feed (FRIGHTWORKS_GAMES_SOURCE),
// installed to %LOCALAPPDATA%\FrightWorks-LibraryTest (with a Start menu entry and an Apps entry while it runs) and
// uninstalled at the end.
// With --sdl <folder> it also starts the real controller library from that folder (a packaged launcher's: SDL3.dll or
// libSDL3.so.0), the way the launcher does. It reads whatever controllers are connected, and sends them nothing.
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

    // Made-up controller input, as tests/controller feeds it: never SDL, never the operating system's keys.
    static long time;
    static void Feed(MainWindow w, LauncherButtons buttons)
    {
        w.navigation.Feed(w.navigation.Modal ?? w, new[] { new ControllerSample(1, buttons) }, time += 20, false);
        Pump();
    }
    static void Press(MainWindow w, LauncherButtons buttons)
    {
        Feed(w, LauncherButtons.None);
        Feed(w, buttons);
        Feed(w, LauncherButtons.None);
    }
    static void Key(MainWindow w, Avalonia.Input.PhysicalKey key)
    {
        w.KeyPressQwerty(key, Avalonia.Input.RawInputModifiers.None);
        w.KeyReleaseQwerty(key, Avalonia.Input.RawInputModifiers.None);
        Pump();
    }
    static string Ids(IEnumerable<HomeItem> items) => string.Join(",", items.Select(i => i.Id));

    static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    // The real SDL3 from a folder: it loads, starts and keeps reading (no controller is needed for that).
    static void CheckSdl(string folder)
    {
        Check(File.Exists(Path.Combine(folder, Gamepads.LibraryName)), "No " + Gamepads.LibraryName + " in " + folder);
        using var gamepads = new Gamepads(folder);
        gamepads.Start();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!gamepads.Loaded && gamepads.Available && watch.ElapsedMilliseconds < 10000) Thread.Sleep(20);
        Thread.Sleep(500);  // past SDL_Init and a few rounds of reading
        Check(gamepads.Loaded && gamepads.Available && gamepads.Error == null, "The controller library didn't start: " + gamepads.Error);
        Console.WriteLine($"SDL from {folder}: {gamepads.Connected.Count} controller(s) connected");
    }

    static int Main(string[] args)
    {
        string? vpk = null, sdl = null;
        var rest = new List<string>();
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--velopack" && i + 1 < args.Length) vpk = args[++i];
            else if (args[i] == "--sdl" && i + 1 < args.Length) sdl = args[++i];
            else rest.Add(args[i]);
        if (rest.Count != 1)
        {
            Console.Error.WriteLine("Usage: LauncherLibraryTests <scratch-output-directory> [--velopack <vpk.exe>] [--sdl <folder>]");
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
            if (sdl != null) CheckSdl(Path.GetFullPath(sdl));
            Console.WriteLine($"PASS {checks} library assertions" + (sdl == null ? "" : ", with the real controller library") +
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
        // A release has its own beside the launcher: that one, whatever the games have.
        var own = Path.Combine(AppContext.BaseDirectory, Gamepads.LibraryName);
        bool hadOwn = File.Exists(own);
        if (!hadOwn) File.WriteAllText(own, "the launcher's own");
        try { Check(library.ControllerFolder(ia) == AppContext.BaseDirectory, "The controller library beside the launcher isn't the one used"); }
        finally { if (!hadOwn) File.Delete(own); }
        File.Delete(sdl);
        // The button prompts' pictures are built in, for the keyboard and every kind of controller.
        var missing = Prompts.Missing();
        Check(missing.Count == 0, "Button pictures aren't built in: " + string.Join(", ", missing));
        // A launcher that started with no controller library looks again when a game brings one (it used to stay
        // without a controller until it was started again).
        var without = Path.Combine(fixture, "no-sdl");
        var gamepads = new Gamepads(without);
        typeof(Gamepads).GetProperty(nameof(Gamepads.Available))!.SetValue(gamepads, false);  // as after a failed start
        gamepads.Use(ib.GameFolder);
        Check(gamepads.Available && gamepads.Error == null && !gamepads.Polling, "A new controller library folder didn't make the controllers available again");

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

        // Nothing installed: every game of the catalog and the launcher are in the rail, and nothing offers what can't be done.
        var empty = new MainWindow(null, enableServices: false, library: library);
        empty.Show();
        Pump();
        Check(!empty.HasGame && empty.SelectedGame == null && empty.boards.Keys.SequenceEqual(new[] { "launcher" }), "With no game the window has a game's menus");
        Check(empty.Title == MainWindow.LauncherTitle, "The window title isn't the launcher's");
        var home = empty.home;
        Check(Ids(home.Rail) == "game:gamea,game:gamed,game:soon,game:planned,game:launcher", "The rail isn't every game and the launcher: " + Ids(home.Rail));
        Check(home.ShownId == "gamea" && home.TitleLines.SequenceEqual(new[] { "GAMEA" }), "With no game the first one isn't shown: " + home.ShownId);
        var statuses = new List<string>();
        var offered = new List<string>();
        foreach (var entry in home.Rail.ToList())
        {
            empty.ShowEntry(entry.Id[HomeScreen.GamePrefix.Length..]);
            Pump();
            statuses.Add(home.StatusText);
            if (home.ShownId != MainWindow.LauncherEntry) offered.AddRange(home.PaneItems.Select(i => i.Id));
            empty.SaveShot(Path.Combine(output, $"library-empty-{home.ShownId}.png"));
        }
        Check(statuses.Count(t => t == "Not out yet: follow its project page.") == 2 && statuses.Contains("Not installed. Looking for its download..."),
              "The home screen doesn't say which games are coming, planned or not installed: " + string.Join(" | ", statuses));
        Check(offered.All(id => id == "page"), "A game that isn't installed offers more than its project page: " + string.Join(",", offered));
        Check(home.ShownId == MainWindow.LauncherEntry && home.TitleLines.SequenceEqual(new[] { "LAUNCHER" }) && home.Primary == null &&
              Ids(home.Tiles) == "settings,page,quit", "The launcher's pane isn't its settings, page and Quit: " + Ids(home.Tiles));
        empty.ShowBoard("launcher");
        Pump();
        Check(Texts(empty.boards["launcher"]).Contains("Launcher window"), "Launcher > Settings is missing the window row");
        empty.CloseBoards();
        empty.ShowEntry("gamea");
        Pump();

        // The controller on that screen: B goes to the rail, up and down pick a game (the pane follows), a pane with nothing
        // to select keeps the selection in the rail, A and right go into the pane, left comes back.
        Check(home.SelectedId == "page" && !home.InRail, "The home screen doesn't start on the shown game's first item: " + home.SelectedId);
        Press(empty, LauncherButtons.Back);
        Check(home.SelectedId == "game:gamea" && home.Selected!.IsFocused, "B in the pane didn't go to the rail: " + home.SelectedId);
        Press(empty, LauncherButtons.Up);
        Check(home.SelectedId == "game:gamea", "Up on the first game left it");
        Press(empty, LauncherButtons.Down); Press(empty, LauncherButtons.Down);
        Check(home.SelectedId == "game:soon" && home.ShownId == "soon" && home.TitleLines.SequenceEqual(new[] { "SOON" }), "Down in the rail didn't show the next games: " + home.ShownId);
        Press(empty, LauncherButtons.Down);
        Check(home.ShownId == "planned" && !home.PaneItems.Any(), "A planned game has something to select");
        Press(empty, LauncherButtons.Right); Press(empty, LauncherButtons.Confirm);
        Check(home.SelectedId == "game:planned" && home.Selected!.IsFocused, "Right or A on a game with nothing to open left the rail");
        // The keyboard on that game too (the old Games menu lost its keys on a page with no rows).
        Key(empty, Avalonia.Input.PhysicalKey.E);
        Check(home.ShownId == MainWindow.LauncherEntry && home.SelectedId == "game:launcher", "E on a game with nothing to open didn't go to the next entry");
        Key(empty, Avalonia.Input.PhysicalKey.ArrowUp);
        Check(home.ShownId == "planned", "The up arrow in the rail didn't pick the game above");
        Press(empty, LauncherButtons.Down);
        Press(empty, LauncherButtons.Down);
        Check(home.SelectedId == "game:launcher", "Down on the last entry left it");
        Press(empty, LauncherButtons.Confirm);
        Check(home.SelectedId == "settings" && home.Selected!.IsFocused, "A on the launcher's entry didn't go into its pane: " + home.SelectedId);
        Press(empty, LauncherButtons.Confirm);
        Check(empty.OpenMenu == empty.boards["launcher"] && empty.OpenMenu.Selected is { IsFocused: true }, "A on the launcher's Settings didn't open its menu with a row selected");
        Press(empty, LauncherButtons.Back);
        Check(empty.OpenMenu == null && home.SelectedId == "settings" && home.Selected!.IsFocused, "B in the launcher's menu didn't come back to its tile");
        Press(empty, LauncherButtons.Right); Press(empty, LauncherButtons.Right); Press(empty, LauncherButtons.Right);
        Check(home.SelectedId == "quit", "Right didn't walk the launcher's tiles to Quit: " + home.SelectedId);
        Press(empty, LauncherButtons.Up); Press(empty, LauncherButtons.Down);
        Check(home.SelectedId == "quit", "Up or down moved off a single row of tiles");
        Press(empty, LauncherButtons.Left); Press(empty, LauncherButtons.Left); Press(empty, LauncherButtons.Left);
        Check(home.SelectedId == "game:launcher", "Left from the first tile didn't go back to the rail: " + home.SelectedId);
        for (int i = 0; i < 6; i++) Press(empty, LauncherButtons.Previous);
        Check(home.SelectedId == "game:gamea" && home.ShownId == "gamea", "LB in the rail didn't go up the games and stop at the first");
        // A held bumper doesn't run through the games, and a controller in the background does nothing.
        Feed(empty, LauncherButtons.None); Feed(empty, LauncherButtons.Next);
        for (int i = 0; i < 40; i++) Feed(empty, LauncherButtons.Next);
        Check(home.ShownId == "gamed", "A held RB moved more than one game");
        empty.navigation.Feed(null, new[] { new ControllerSample(1, LauncherButtons.None) }, time += 20, false);
        empty.navigation.Feed(null, new[] { new ControllerSample(1, LauncherButtons.Next) }, time += 20, false);
        Pump();
        Check(home.ShownId == "gamed", "A controller moved the home screen while the launcher was in the background");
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
        home = window.home;
        Check(window.HasGame && window.SelectedGame?.Game.Id == "gamed" && GameProfile.Current.Id == "gamed", "The game picked last time isn't the launcher's");
        Check(home.ShownId == "gamed" && home.TitleLines.SequenceEqual(new[] { "GAMED" }), "The game picked last time isn't shown: " + home.ShownId);
        Check(new[] { "launcher", "settings", "mods", "extras" }.All(window.boards.ContainsKey), "The selected game's menus aren't built");
        Check(window.paths.Game == library.Games[1].GameFolder && window.paths.Portable, "The window doesn't use the selected game's folders");
        var extras = window.boards["extras"];
        extras.SelectTab(4);
        window.ShowBoard("extras");
        Pump();
        Check(Texts(extras).Contains("FrightWorks v2.0.0"), "Extras > About doesn't show the installed version: " + string.Join(" | ", Texts(extras)));
        extras.SelectTab(0);
        window.CloseBoards();
        Pump();
        Check(home.StatusText.StartsWith("Installed: version 2.0.0.", StringComparison.Ordinal), "Game D's status: " + home.StatusText);
        Check(home.Primary?.Id == "play" && Ids(home.Tiles) == "settings,mods,extras,updates,uninstall,page", "Game D's pane isn't an installed game's: " + Ids(home.PaneItems));
        Check(home.Rail[0].Badge == "Installed 1.2.3" && home.Rail[1].Badge == "Installed 2.0.0" && home.Rail[2].Badge == "Coming soon" && home.Rail[3].Badge == "Planned",
              "The rail's badges: " + string.Join(" | ", home.Rail.Select(i => i.Badge)));
        window.SaveShot(Path.Combine(output, "library-two-games.png"));

        // The controller over an installed game's pane: Play first, the tiles in rows of three under it.
        Check(home.SelectedId == "play" && home.Selected!.IsFocused, "The home screen doesn't start on Play: " + home.SelectedId);
        Press(window, LauncherButtons.Up);
        Check(home.SelectedId == "play", "Up on Play left it");
        Press(window, LauncherButtons.Down);
        Check(home.SelectedId == "settings", "Down from Play didn't reach the first tile: " + home.SelectedId);
        Press(window, LauncherButtons.Right); Press(window, LauncherButtons.Right); Press(window, LauncherButtons.Right);
        Check(home.SelectedId == "extras", "Right didn't stop at the end of the row: " + home.SelectedId);
        Press(window, LauncherButtons.Down);
        Check(home.SelectedId == "page", "Down didn't reach the second row: " + home.SelectedId);
        Press(window, LauncherButtons.Down);
        Check(home.SelectedId == "page", "Down on the last row left it");
        Press(window, LauncherButtons.Left); Press(window, LauncherButtons.Up);
        Check(home.SelectedId == "mods", "Left then up didn't reach Mods: " + home.SelectedId);
        Press(window, LauncherButtons.Up); Press(window, LauncherButtons.Down);
        Check(home.SelectedId == "mods", "Down from Play didn't go back to the column it was left from: " + home.SelectedId);
        window.SaveShot(Path.Combine(output, "library-focus-mods.png"));
        Press(window, LauncherButtons.Left); Press(window, LauncherButtons.Left);
        Check(home.SelectedId == "game:gamed" && home.ShownId == "gamed", "Left from the first column didn't go to the game's rail entry: " + home.SelectedId);
        window.SaveShot(Path.Combine(output, "library-focus-rail.png"));
        Press(window, LauncherButtons.Right);
        Check(home.SelectedId == "play", "Right from the rail didn't go into the pane");
        Press(window, LauncherButtons.Down);
        Press(window, LauncherButtons.Confirm);
        Check(window.OpenMenu == window.boards["settings"] && window.OpenMenu.Selected is { IsFocused: true }, "A on Settings didn't open the menu with a row selected: " + window.OpenMenu?.Title);
        Press(window, LauncherButtons.Next);
        Check(window.OpenMenu?.SelectedTab == 1 && home.ShownId == "gamed", "RB in an open menu changed the game instead of the page");
        Press(window, LauncherButtons.Back);
        Check(window.OpenMenu == null && home.SelectedId == "settings" && home.Selected!.IsFocused, "B in Settings didn't come back to its tile");

        // RB / LB show the other games from inside the pane, and only opening something makes a game the launcher's.
        Press(window, LauncherButtons.Next);
        Check(home.ShownId == "soon" && home.SelectedId == "page", "RB in the pane didn't show the next game's pane: " + home.ShownId + " " + home.SelectedId);
        Press(window, LauncherButtons.Previous); Press(window, LauncherButtons.Previous);
        Check(home.ShownId == "gamea" && home.SelectedId == "play" && window.SelectedGame?.Game.Id == "gamed", "LB didn't show game A, or showing it switched the launcher's game");
        Check(home.StatusText == "Installed: version 1.2.3.", "Game A's status: " + home.StatusText);
        Press(window, LauncherButtons.Down); Press(window, LauncherButtons.Right); Press(window, LauncherButtons.Right);
        Press(window, LauncherButtons.Confirm);
        Pump();
        Check(window.SelectedGame?.Game.Id == "gamea" && GameProfile.Current.Id == "gamea" && settings.SelectedGame == "gamea" &&
              window.OpenMenu == window.boards["extras"] && window.paths.Game == library.Games[0].GameFolder,
              "A on game A's Extras didn't make it the launcher's game and open its Extras");
        Check(window.boards["settings"].Parent != null && window.boards.Count == 4, "The menus weren't rebuilt once for game A");
        Press(window, LauncherButtons.Back);
        Check(home.ShownId == "gamea" && home.SelectedId == "extras" && home.TitleLines.SequenceEqual(new[] { "GAMEA" }), "Back from game A's Extras isn't its pane");

        // The keyboard and the mouse on the same screen: the arrows and Enter as the pad, Q / E for the games, a click on a
        // game shows it, the pointer over a tile selects it and a click opens it.
        Key(window, Avalonia.Input.PhysicalKey.ArrowLeft); Key(window, Avalonia.Input.PhysicalKey.ArrowLeft);
        Check(home.SelectedId == "settings", "The left arrow didn't move over the tiles: " + home.SelectedId);
        Key(window, Avalonia.Input.PhysicalKey.Enter);
        Check(window.OpenMenu == window.boards["settings"], "Enter on Settings didn't open it");
        Key(window, Avalonia.Input.PhysicalKey.Escape);
        Check(window.OpenMenu == null && home.SelectedId == "settings", "Esc didn't close Settings back to its tile");
        Key(window, Avalonia.Input.PhysicalKey.E);
        Check(home.ShownId == "gamed", "E didn't show the next game");
        Key(window, Avalonia.Input.PhysicalKey.Escape);
        Check(home.SelectedId == "game:gamed", "Esc in the pane didn't go to the rail");
        Point Middle(Control c) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), window)!.Value;
        var click = Middle(home.Item("game:gamea")!);
        window.MouseMove(click);
        Pump();
        Check(home.ShownId == "gamed", "The pointer over a game in the rail showed it without a click");
        window.MouseDown(click, Avalonia.Input.MouseButton.Left); window.MouseUp(click, Avalonia.Input.MouseButton.Left);
        Pump();
        Check(home.ShownId == "gamea" && home.SelectedId == "game:gamea", "A click on a game in the rail didn't show it: " + home.ShownId + " / " + home.SelectedId);
        var over = Middle(home.Item("mods")!);
        window.MouseMove(over);
        Pump();
        Check(home.SelectedId == "mods" && window.OpenMenu == null, "The pointer over a tile didn't select it (or opened it)");
        window.MouseDown(over, Avalonia.Input.MouseButton.Left); window.MouseUp(over, Avalonia.Input.MouseButton.Left);
        Pump();
        Check(window.OpenMenu == window.boards["mods"], "A click on the Mods tile didn't open Mods");
        window.CloseBoards();
        Pump();

        // Screen readers and UI automation: every item is a button that can be invoked.
        var peers = home.Rail.Concat(home.PaneItems).Select(i => Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(i)).ToList();
        Check(peers.All(p => p is Avalonia.Automation.Provider.IInvokeProvider && p.GetAutomationControlType() == Avalonia.Automation.Peers.AutomationControlType.Button &&
                             p.GetName().Length > 0), "A home screen item has no accessible button");

        // Switching by code (the launcher's start, an install): game D's profile, folders and menus again.
        Wait(window.SelectGame(library.Games[1]));
        Pump();
        Check(window.SelectedGame?.Game.Id == "gamed" && GameProfile.Current.Id == "gamed" && settings.SelectedGame == "gamed" &&
              window.paths.Game == library.Games[1].GameFolder, "Switching to game D didn't");

        // The selected game removed: its menus go, the home screen stays, until another is chosen.
        window.ClearGame();
        Pump();
        Check(!window.HasGame && window.boards.Keys.SequenceEqual(new[] { "launcher" }) && home.Rail.Count == 5, "Clearing the game left its menus");
        Wait(window.SelectGame(library.Games[1]));
        Check(window.HasGame && window.boards.Count == 4, "Choosing a game after none didn't build its menus");

        // Small windows: every item stays inside the window and none overlaps another.
        window.MinWidth = window.MinHeight = 0;
        foreach (var size in new[] { new Size(960, 680), new Size(820, 600), new Size(500, 547), new Size(1180, 830) })
        {
            window.Width = size.Width;
            window.Height = size.Height;
            foreach (var id in new[] { "gamed", "soon", MainWindow.LauncherEntry })
            {
                window.ShowEntry(id);
                Pump();
                var boxes = home.Rail.Concat(home.PaneItems).Select(i => (i.Id, Box: new Rect(i.TranslatePoint(default, window)!.Value, i.Bounds.Size))).ToList();
                var all = new Rect(window.ClientSize);
                foreach (var (id1, box) in boxes)
                {
                    Check(box.Width >= 40 && box.Height >= 30 && all.Contains(box), $"{size.Width}x{size.Height} {id}: {id1} is outside the window or too small: {box}");
                    foreach (var (id2, other) in boxes)
                        Check(id1 == id2 || !box.Intersects(other), $"{size.Width}x{size.Height} {id}: {id1} overlaps {id2}");
                }
                window.SaveShot(Path.Combine(output, $"library-{size.Width:0}x{size.Height:0}-{id}.png"));
            }
        }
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
