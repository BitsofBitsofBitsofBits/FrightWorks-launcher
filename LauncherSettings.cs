namespace FrightWorks;

// The launcher's own files, apart from any game's: Launcher.toml (its window, the selected game, updates), the catalog it
// last read and, on Linux, the games it installed.
// - Windows: %LOCALAPPDATA%\FrightWorks-Launcher-Data (the install folder, %LOCALAPPDATA%\FrightWorks-Launcher, is
//   Velopack's and goes on uninstall).
// - Linux: $XDG_DATA_HOME/FrightWorks-Launcher (~/.local/share/FrightWorks-Launcher), games in its games/.
// - A portable.txt beside the launcher (a source build, a zip): LauncherData beside it.
// FRIGHTWORKS_LAUNCHER_DATA replaces the folder (the tests, trying an install without touching the real one).
sealed class LauncherSettings
{
    public const string DataVariable = "FRIGHTWORKS_LAUNCHER_DATA";
    public const string Section = "launcher";

    public readonly string Folder;
    public string ConfigPath => Path.Combine(Folder, "Launcher.toml");
    public string GamesFolder => Path.Combine(Folder, "games");      // Linux installs
    public string Downloads => Path.Combine(Folder, "downloads");     // installers and packages while they come in

    public LauncherSettings(string folder) => Folder = folder;

    public static LauncherSettings Find()
    {
        var custom = Environment.GetEnvironmentVariable(DataVariable);
        if (!string.IsNullOrWhiteSpace(custom)) return new LauncherSettings(Path.GetFullPath(custom.Trim()));
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.txt")))
            return new LauncherSettings(Path.Combine(AppContext.BaseDirectory, "LauncherData"));
        if (OperatingSystem.IsWindows())
            return new LauncherSettings(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FrightWorks-Launcher-Data"));
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var data = !string.IsNullOrEmpty(xdg) ? xdg : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return new LauncherSettings(Path.Combine(data, "FrightWorks-Launcher"));
    }

    public string? Get(string key)
    {
        try { return new GameConfig(ConfigPath).Get(Section, key)?.Trim().Trim('"'); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // A quoted text value; null removes the key.
    public void Set(string key, string? value)
    {
        Directory.CreateDirectory(Folder);
        var c = new GameConfig(ConfigPath);
        if (value == null) c.Remove(Section, key); else c.SetString(Section, key, value);
        c.Save();
    }

    // The game shown when the launcher starts: the last one picked.
    public string? SelectedGame { get => Get("game"); set => Set("game", value); }
}
