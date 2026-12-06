using System.Security.Cryptography;
using System.Text.Json;

namespace FrightWorks;

// The game this launcher is built for. Every FrightWorks game builds its own copy of this launcher from its own launcher/
// submodule, and everything that differs between the games lives in the game repo's launcher-game/game.json, embedded at
// build time (the csproj reads it from GameRepo, like version.props): the names of the programs, folders and installer,
// the disc it takes, where it looks for updates, its Discord status, its texture packs and which game-only pages it has.
// docs/game-profile.md describes every field.
sealed class GameProfile
{
    // Pages and options only some games have. A game lists the ones it has in "features".
    public const string DiscExtras = "discExtras";      // Extras > Discs: PS2 and Xbox extras (and the --extras jobs)
    public const string XboxLayout = "xboxLayout";      // Settings > Controls: GameCube or Original Xbox button layout
    public const string Holidays = "holidays";          // Extras > Game: holiday events
    public const string ModPatches = "modPatches";      // Mods: patch.json mods, which add to levels from the disc
    static readonly string[] KnownFeatures = { DiscExtras, XboxLayout, Holidays, ModPatches };

    public sealed record DiscInfo(string Id, int? Revision, string Name, string Region, string Help);
    public sealed record DiscordInfo(string AppId, string LargeImage, string LargeText, string? SmallImage, string? SmallText,
                                     string? Url, (string Label, string Url)[] Buttons, string Help);

    public required string Id { get; init; }
    public required string Name { get; init; }        // what players call the program ("FrightWorks"): dialogs, the installer
    public required string Title { get; init; }       // the window title and Discord's activity name
    public required string ShortTitle { get; init; }  // the game alone ("Night of 100 Frights")
    public required string[] SceneTitle { get; init; } // the launcher's title in the sky: a small first line, then big ones
    public required string ExePrefix { get; init; }   // <ExePrefix>-Launcher and <ExePrefix>-Game
    public required string Repo { get; init; }        // owner/name on GitHub: updates and the project page
    public string? Page { get; init; }                // the game's web page, if any
    public required DiscInfo Disc { get; init; }
    public required string DataFolder { get; init; }  // installed: %LOCALAPPDATA%\<DataFolder> (the runtime's kInstalledDataDirectoryName)
    public required string UserFolder { get; init; }  // installed: Saved Games, Pictures and Videos\<UserFolder> (kInstalledUserFolderName)
    public required string LinuxFolder { get; init; } // without the portable marker on Linux: $XDG_DATA_HOME/<LinuxFolder> (kApplicationDirectoryName)
    public required string PackId { get; init; }      // Velopack's package id: the install folder and the uninstall entry's name
    public string[] OldGameExeNames { get; init; } = Array.Empty<string>();      // earlier names of the game exe, without .exe
    public string[] OldLauncherExeNames { get; init; } = Array.Empty<string>();  // and of the launcher
    public string[] ConfigMatch { get; init; } = Array.Empty<string>();  // text that marks a Config.toml as this game's
    public DiscordInfo? Discord { get; init; }
    public TexturePacks.Pack[] TexturePacks { get; init; } = Array.Empty<TexturePacks.Pack>();
    public bool Achievements { get; init; }           // the build embedded an achievement catalog
    public IReadOnlySet<string> Features { get; init; } = new HashSet<string>();
    public required string Credits { get; init; }

    public bool Has(string feature) => Features.Contains(feature);
    public string RepoUrl => "https://github.com/" + Repo;
    string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;
    public string LauncherExe => Exe(ExePrefix + "-Launcher");
    public string GameExe => Exe(ExePrefix + "-Game");
    public string[] OldGameExes => OldGameExeNames.Select(Exe).ToArray();
    // Process names of this game's programs, now and before (no .exe).
    public string[] ProcessNames => new[] { ExePrefix + "-Launcher", ExePrefix + "-Game" }.Concat(OldLauncherExeNames).Concat(OldGameExeNames).Distinct().ToArray();

    // The game this copy was built for. Tests swap it with Use.
    public static GameProfile Current { get; private set; } = Load();
    internal static void Use(GameProfile profile) => Current = profile;

    public const string ResourceName = "FrightWorks.game.json";

    static GameProfile Load()
    {
        using var stream = typeof(GameProfile).Assembly.GetManifestResourceStream(ResourceName)
                           ?? throw new InvalidOperationException("The launcher was built without its game.json.");
        using var reader = new StreamReader(stream);
        bool achievements = typeof(GameProfile).Assembly.GetManifestResourceInfo("FrightWorks.achievement_catalog") != null;
        return Parse(reader.ReadToEnd(), achievements);
    }

    // A game.json; throws InvalidDataException naming the first field that is missing or wrong.
    public static GameProfile Parse(string json, bool achievements = false)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = doc.RootElement;
        var disc = Object(root, "disc");
        var folders = Object(root, "folders");
        var features = Strings(root, "features");
        foreach (var f in features)
            if (!KnownFeatures.Contains(f)) throw new InvalidDataException($"game.json: unknown feature \"{f}\".");
        DiscordInfo? discord = null;
        if (root.TryGetProperty("discord", out var d) && d.ValueKind == JsonValueKind.Object)
        {
            var buttons = new List<(string, string)>();
            if (d.TryGetProperty("buttons", out var b) && b.ValueKind == JsonValueKind.Array)
                foreach (var button in b.EnumerateArray()) buttons.Add((Text(button, "label"), Text(button, "url")));
            if (buttons.Count > 2) throw new InvalidDataException("game.json: Discord shows at most two buttons.");
            discord = new DiscordInfo(Text(d, "appId"), Text(d, "largeImage"), Text(d, "largeText"), Optional(d, "smallImage"),
                                      Optional(d, "smallText"), Optional(d, "url"), buttons.ToArray(),
                                      Optional(d, "help") ?? "With the Discord app running, your status shows the launcher, or what you're doing in the game. " +
                                                             "Discord's Activity Privacy settings decide who sees it.");
        }
        var packs = new List<TexturePacks.Pack>();
        if (root.TryGetProperty("texturePacks", out var p) && p.ValueKind == JsonValueKind.Array)
            foreach (var pack in p.EnumerateArray())
            {
                var hash = Text(pack, "hash");
                int colon = hash.IndexOf(':');
                var kind = colon < 0 ? "" : hash[..colon].ToLowerInvariant();
                HashAlgorithmName hashKind = kind switch
                {
                    "sha1" => HashAlgorithmName.SHA1,
                    "sha256" => HashAlgorithmName.SHA256,
                    _ => throw new InvalidDataException($"game.json: texture pack hash \"{hash}\" is not sha1:<hex> or sha256:<hex>."),
                };
                var archive = Text(pack, "archive");
                if (archive != "zip" && archive != "rar") throw new InvalidDataException($"game.json: texture pack archive \"{archive}\" is not zip or rar.");
                var folder = Text(pack, "folder");
                if (!System.Text.RegularExpressions.Regex.IsMatch(folder, @"^\d+-[a-z0-9-]+$"))
                    throw new InvalidDataException($"game.json: texture pack folder \"{folder}\" is not <number>-<name>.");
                if (!pack.TryGetProperty("bytes", out var bytes) || !bytes.TryGetInt64(out long size) || size <= 0)
                    throw new InvalidDataException($"game.json: texture pack {folder} needs its size in bytes.");
                packs.Add(new TexturePacks.Pack(folder, Text(pack, "name"), Text(pack, "credit"), Text(pack, "about"), size,
                                                Text(pack, "url"), hashKind, hash[(colon + 1)..].ToUpperInvariant(), archive));
            }
        var sceneTitle = Strings(root, "sceneTitle");
        if (sceneTitle.Length == 0) sceneTitle = new[] { Text(root, "name").ToUpperInvariant(), Text(root, "shortTitle").ToUpperInvariant() };
        if (sceneTitle.Length < 2) throw new InvalidDataException("game.json: sceneTitle needs a small line and at least one big one.");
        int? revision = disc.TryGetProperty("revision", out var r) && r.ValueKind == JsonValueKind.Number ? r.GetInt32() : null;
        var exePrefix = Text(root, "exePrefix");
        if (exePrefix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || exePrefix.Contains(' '))
            throw new InvalidDataException($"game.json: exePrefix \"{exePrefix}\" can't be part of a file name.");
        return new GameProfile
        {
            Id = Text(root, "id"),
            Name = Text(root, "name"),
            Title = Text(root, "title"),
            ShortTitle = Text(root, "shortTitle"),
            SceneTitle = sceneTitle,
            ExePrefix = exePrefix,
            Repo = Text(root, "repo"),
            Page = Optional(root, "page"),
            Disc = new DiscInfo(Text(disc, "id"), revision, Text(disc, "name"), Text(disc, "region"), Text(disc, "help")),
            DataFolder = Text(folders, "data"),
            UserFolder = Text(folders, "user"),
            LinuxFolder = Text(folders, "linux"),
            PackId = Text(Object(root, "installer"), "packId"),
            OldGameExeNames = Strings(root, "oldGameExes"),
            OldLauncherExeNames = Strings(root, "oldLauncherExes"),
            ConfigMatch = Strings(root, "configMatch"),
            Discord = discord,
            TexturePacks = packs.ToArray(),
            Achievements = achievements,
            Features = new HashSet<string>(features),
            Credits = Text(root, "credits"),
        };
    }

    static JsonElement Object(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Object ? e
            : throw new InvalidDataException($"game.json: \"{name}\" is missing.");

    static string Text(JsonElement parent, string name) =>
        Optional(parent, name) ?? throw new InvalidDataException($"game.json: \"{name}\" is missing or empty.");

    static string? Optional(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } s ? s : null;

    static string[] Strings(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Array
            ? e.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToArray()
            : Array.Empty<string>();
}
