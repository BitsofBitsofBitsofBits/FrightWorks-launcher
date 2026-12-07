using System.Text.Json;

namespace FrightWorks;

// The FrightWorks games the launcher shows (games/catalog.json): what it needs to list a game, install it and find its
// install before the game's own profile (GameProfile, shipped in its game folder) is there. docs/catalog.md has the
// fields. The catalog built into the launcher is the fallback: at start the launcher also reads the one on the
// launcher repo's main branch, so a game can go from "coming soon" to installable without a launcher release, and keeps
// the last one it read.
sealed record CatalogGame(string Id, string Title, string ShortTitle, string[] SceneTitle, CatalogGame.State Status, string Repo,
                          string? Page, string PackId, string ExePrefix, string About)
{
    public enum State { Available, ComingSoon, Planned }

    public string RepoUrl => "https://github.com/" + Repo;

    public string StatusText => Status switch
    {
        State.Available => "Available",
        State.ComingSoon => "Coming soon",
        _ => "Planned",
    };
}

static class GameCatalog
{
    public const string ResourceName = "FrightWorks.catalog.json";
    public const string RemoteUrl = "https://raw.githubusercontent.com/FrightWorks/FrightWorks-launcher/main/games/catalog.json";
    const string CacheName = "catalog.json";

    // The built-in catalog, replaced by the last one read from the repo when that one is good.
    public static IReadOnlyList<CatalogGame> Load(string? cacheDir)
    {
        if (cacheDir != null)
        {
            try
            {
                var cached = Path.Combine(cacheDir, CacheName);
                if (File.Exists(cached)) return Parse(File.ReadAllText(cached));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { }
        }
        return BuiltIn();
    }

    public static IReadOnlyList<CatalogGame> BuiltIn()
    {
        using var stream = typeof(GameCatalog).Assembly.GetManifestResourceStream(ResourceName)
                           ?? throw new InvalidOperationException("The launcher was built without its games/catalog.json.");
        return Parse(new StreamReader(stream).ReadToEnd());
    }

    // The repo's catalog, saved for next time; null when it can't be read (offline) or isn't a good one.
    public static async Task<IReadOnlyList<CatalogGame>?> Refresh(string cacheDir, CancellationToken cancel)
    {
        try
        {
            using var http = Http.Client(TimeSpan.FromSeconds(15));
            var text = await http.GetStringAsync(RemoteUrl, cancel);
            var games = Parse(text);
            Directory.CreateDirectory(cacheDir);
            var cached = Path.Combine(cacheDir, CacheName);
            File.WriteAllText(cached + ".new", text);
            File.Move(cached + ".new", cached, true);
            return games;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException
                                      or InvalidDataException or JsonException)
        {
            return null;
        }
    }

    // Throws InvalidDataException naming the first entry that is wrong.
    public static IReadOnlyList<CatalogGame> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (!doc.RootElement.TryGetProperty("games", out var list) || list.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("catalog.json: \"games\" is missing.");
        var games = new List<CatalogGame>();
        foreach (var g in list.EnumerateArray())
        {
            string Text(string name) => g.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } s
                ? s : throw new InvalidDataException($"catalog.json: a game's \"{name}\" is missing.");
            string? Optional(string name) => g.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } s ? s : null;
            var id = Text("id");
            var status = Text("status") switch
            {
                "available" => CatalogGame.State.Available,
                "comingSoon" => CatalogGame.State.ComingSoon,
                "planned" => CatalogGame.State.Planned,
                var other => throw new InvalidDataException($"catalog.json: {id}'s status \"{other}\" is not available, comingSoon or planned."),
            };
            var scene = g.TryGetProperty("sceneTitle", out var t) && t.ValueKind == JsonValueKind.Array
                ? t.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToArray() : Array.Empty<string>();
            if (scene.Length < 2) throw new InvalidDataException($"catalog.json: {id}'s sceneTitle needs a small line and at least one big one.");
            var exePrefix = Text("exePrefix");
            if (exePrefix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || exePrefix.Contains(' '))
                throw new InvalidDataException($"catalog.json: {id}'s exePrefix \"{exePrefix}\" can't be part of a file name.");
            if (games.Any(x => x.Id == id)) throw new InvalidDataException($"catalog.json: {id} is listed twice.");
            games.Add(new CatalogGame(id, Text("title"), Text("shortTitle"), scene, status, Text("repo"), Optional("page"), Text("packId"),
                                      exePrefix, Text("about")));
        }
        if (games.Count == 0) throw new InvalidDataException("catalog.json: no games.");
        return games;
    }
}

static class Http
{
    // GitHub wants a User-Agent; the launcher sends its own name only.
    public static HttpClient Client(TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("FrightWorks-Launcher");
        return http;
    }
}
