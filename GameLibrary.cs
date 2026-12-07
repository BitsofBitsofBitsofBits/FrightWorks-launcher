namespace FrightWorks;

// Every game of the catalog (GameCatalog) and its install on this computer (GameInstall), with the launcher's own
// settings and updater.
sealed class GameLibrary
{
    public readonly LauncherSettings Settings;
    public IReadOnlyList<GameInstall> Games { get; private set; }

    public GameLibrary(LauncherSettings settings, IReadOnlyList<CatalogGame>? catalog = null)
    {
        Settings = settings;
        Games = Wrap(catalog ?? GameCatalog.Load(settings.Folder));
    }

    IReadOnlyList<GameInstall> Wrap(IEnumerable<CatalogGame> catalog) => catalog.Select(g => new GameInstall(g, Settings)).ToList();

    // A newer catalog (the repo's): its games replace these, the same objects kept for games whose entry didn't change.
    public bool Replace(IReadOnlyList<CatalogGame> catalog)
    {
        if (catalog.SequenceEqual(Games.Select(g => g.Game), CatalogComparer.Instance)) return false;
        Games = catalog.Select(g => Games.FirstOrDefault(old => CatalogComparer.Instance.Equals(old.Game, g)) ?? new GameInstall(g, Settings)).ToList();
        return true;
    }

    // A game the launcher can open: installed, with its profile (a release that ships game.json).
    public static bool Usable(GameInstall g) => g.Installed && g.Profile != null;

    // The game to show at start: the one picked last time, else the first usable one; null when there is none.
    public GameInstall? Startup()
    {
        var saved = Settings.SelectedGame;
        return Games.FirstOrDefault(g => g.Game.Id == saved && Usable(g)) ?? Games.FirstOrDefault(Usable);
    }

    public int IndexOf(GameInstall? game) => game == null ? 0 : Math.Max(0, Games.ToList().IndexOf(game));

    // Where the controller library (SDL3) is: the launcher reads pads with the games' own copy, the selected game's or
    // any installed one's.
    public string ControllerFolder(GameInstall? selected)
    {
        foreach (var g in new[] { selected }.Concat(Games))
            if (g != null && g.Installed && File.Exists(Path.Combine(g.GameFolder, Gamepads.LibraryName))) return g.GameFolder;
        return AppContext.BaseDirectory;
    }

    sealed class CatalogComparer : IEqualityComparer<CatalogGame>
    {
        public static readonly CatalogComparer Instance = new();
        public bool Equals(CatalogGame? a, CatalogGame? b) =>
            a == b || (a != null && b != null && a.Id == b.Id && a.Title == b.Title && a.ShortTitle == b.ShortTitle && a.SceneTitle.SequenceEqual(b.SceneTitle) &&
                       a.Status == b.Status && a.Repo == b.Repo && a.Page == b.Page && a.PackId == b.PackId && a.ExePrefix == b.ExePrefix && a.About == b.About);
        public int GetHashCode(CatalogGame g) => g.Id.GetHashCode();
    }
}
