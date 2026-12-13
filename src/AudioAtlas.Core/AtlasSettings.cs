using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AudioAtlas.Core;

/// <summary>Where the app keeps things: settings (favourites, history, volume...) and caches (station lists, logos).</summary>
public static class AtlasPaths
{
    /// <summary><c>~/.config/AVAAudioAtlas</c> on Linux, <c>%APPDATA%\AVAAudioAtlas</c> on Windows, <c>~/Library/Application Support/AVAAudioAtlas</c> on macOS.</summary>
    public static string ConfigFolder
    {
        get
        {
            if (OperatingSystem.IsLinux() || OperatingSystem.IsFreeBSD())
            {
                var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                return Path.Combine(xdg is { Length: > 0 } ? xdg : Path.Combine(Home, ".config"), AppInfo.Name);
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppInfo.Name);
        }
    }

    /// <summary><c>~/.cache/AVAAudioAtlas</c> on Linux, <c>%LOCALAPPDATA%\AVAAudioAtlas\Cache</c> on Windows, <c>~/Library/Caches/AVAAudioAtlas</c> on macOS.</summary>
    public static string CacheFolder
    {
        get
        {
            if (OperatingSystem.IsWindows()) return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name, "Cache");
            if (OperatingSystem.IsMacOS()) return Path.Combine(Home, "Library", "Caches", AppInfo.Name);
            var xdg = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
            return Path.Combine(xdg is { Length: > 0 } ? xdg : Path.Combine(Home, ".cache"), AppInfo.Name);
        }
    }

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}

/// <summary>
/// What the app remembers: favourites, listening history, volume, mute, the output and the theme.
/// One JSON file, written whole (to a temporary file, then moved into place) so it is never half written.
/// </summary>
public sealed class AtlasSettings
{
    public const int MaximumFavorites = 500;
    public const int MaximumRecent = 50;

    /// <summary>0 to 1.</summary>
    public double Volume { get; set; } = 0.7;
    public bool Muted { get; set; }
    /// <summary>An OpenAL output's name, or null for the system's default.</summary>
    public string? OutputDevice { get; set; }
    /// <summary>"System" or a built-in theme's name.</summary>
    public string Theme { get; set; } = BuiltInThemes.System;
    public List<Station> Favorites { get; set; } = [];
    /// <summary>Most recent first.</summary>
    public List<Station> Recent { get; set; } = [];

    /// <summary>Set when the file couldn't be read: it was kept aside (as <c>.unreadable</c>) and this says so.</summary>
    public string? LoadProblem { get; private set; }

    public static string DefaultPath => Path.Combine(AtlasPaths.ConfigFolder, "settings.json");

    public bool IsFavorite(string uuid) => Favorites.Any(f => f.Uuid == uuid);

    /// <summary>Adds or removes a favourite; true when it is now a favourite.</summary>
    public bool ToggleFavorite(Station station)
    {
        var at = Favorites.FindIndex(f => f.Uuid == station.Uuid);
        if (at >= 0)
        {
            Favorites.RemoveAt(at);
            return false;
        }
        if (Favorites.Count >= MaximumFavorites) throw new InvalidOperationException($"You can keep up to {MaximumFavorites} favourites.");
        Favorites.Insert(0, Saved(station));
        return true;
    }

    /// <summary>Puts a station at the top of the history.</summary>
    public void Played(Station station)
    {
        Recent.RemoveAll(r => r.Uuid == station.Uuid);
        Recent.Insert(0, Saved(station));
        if (Recent.Count > MaximumRecent) Recent.RemoveRange(MaximumRecent, Recent.Count - MaximumRecent);
    }

    /// <summary>A station as it's kept: an estimated position is dropped (it's made again on loading).</summary>
    private static Station Saved(Station s) => s.EstimatedLocation ? s.Unplaced() : s;

    public static AtlasSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path)) return new AtlasSettings();
        try
        {
            var text = File.ReadAllText(path);
            if (text.Length > 8 << 20) throw new InvalidDataException("it is too big");
            if (JsonNode.Parse(text) is not JsonObject o) throw new InvalidDataException("it isn't a settings file");
            return new AtlasSettings
            {
                Volume = Math.Clamp(Number(o["volume"]) ?? 0.7, 0, 1),
                Muted = o["muted"]?.GetValueKind() == JsonValueKind.True,
                OutputDevice = o["outputDevice"] is JsonValue d && d.GetValueKind() == JsonValueKind.String ? d.GetValue<string>() : null,
                Theme = BuiltInThemes.Normalise(o["theme"] is JsonValue t && t.GetValueKind() == JsonValueKind.String ? t.GetValue<string>() : null),
                Favorites = Station.ListFromJson(o["favorites"], MaximumFavorites),
                Recent = Station.ListFromJson(o["recent"], MaximumRecent),
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Keep the unreadable file for the user rather than overwrite their favourites with nothing.
            var aside = path + ".unreadable";
            try { File.Copy(path, aside, overwrite: true); } catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
            return new AtlasSettings { LoadProblem = $"Your settings couldn't be read ({ex.Message}); they were kept as {aside} and the defaults are in use." };
        }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var o = new JsonObject
        {
            ["volume"] = Math.Round(Volume, 3),
            ["muted"] = Muted,
            ["theme"] = Theme,
            ["favorites"] = Station.ToJson(Favorites),
            ["recent"] = Station.ToJson(Recent),
        };
        if (OutputDevice is not null) o["outputDevice"] = OutputDevice;
        var temp = path + ".tmp";
        File.WriteAllText(temp, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        File.Move(temp, path, overwrite: true);
    }

    private static double? Number(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.Number && double.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
}

/// <summary>
/// Station lists kept between runs, so the globe fills at once while fresh lists load: the world's
/// stations and each country browsed. A list younger than <see cref="FreshFor"/> isn't asked for again.
/// </summary>
public sealed class StationCache(string folder)
{
    public static readonly TimeSpan FreshFor = TimeSpan.FromHours(12);

    public string Folder { get; } = folder;

    public static StationCache Default => new(Path.Combine(AtlasPaths.CacheFolder, "stations"));

    /// <summary>The saved list and how old it is, or null.</summary>
    public (List<Station> Stations, TimeSpan Age)? Read(string name)
    {
        var path = PathOf(name);
        try
        {
            if (!File.Exists(path)) return null;
            var info = new FileInfo(path);
            if (info.Length > 16 << 20) return null;
            var list = Station.ListFromJson(JsonNode.Parse(File.ReadAllText(path)), Catalog.MaximumSignals);
            return list.Count > 0 ? (list, DateTime.UtcNow - info.LastWriteTimeUtc) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void Write(string name, IEnumerable<Station> stations)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var path = PathOf(name);
            var temp = path + ".tmp";
            File.WriteAllText(temp, Station.ToJson(stations.Select(s => s.EstimatedLocation ? s.Unplaced() : s)).ToJsonString());
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"Couldn't cache {name}: {ex.Message}");
        }
    }

    /// <summary>"world", or a country's code ("country-DE").</summary>
    private string PathOf(string name) =>
        Path.Combine(Folder, string.Concat(name.Where(c => char.IsAsciiLetterOrDigit(c) || c == '-')) + ".json");
}
