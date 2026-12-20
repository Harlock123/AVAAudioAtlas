using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AudioAtlas.Core;

/// <summary>
/// One radio station, as Radio Browser lists it, cleaned and bounded. <see cref="Latitude"/> and
/// <see cref="Longitude"/> are null when the station publishes no position; the globe then places it
/// somewhere inside its country and marks it <see cref="EstimatedLocation"/>.
/// </summary>
public sealed partial record Station
{
    public required string Uuid { get; init; }
    public required string Name { get; init; }
    /// <summary>The stream (Radio Browser's resolved address when it has one), always http(s).</summary>
    public required string Url { get; init; }
    /// <summary>
    /// The address the station itself published, when Radio Browser resolved it to a different <see cref="Url"/>;
    /// otherwise empty. A resolved address can go stale (a session token, a moved relay) while this one still
    /// works, so it's the one tried when <see cref="Url"/> fails.
    /// </summary>
    public string PublishedUrl { get; init; } = "";

    /// <summary>The addresses to try, in order: <see cref="Url"/>, then <see cref="PublishedUrl"/> when there is one.</summary>
    public IReadOnlyList<string> StreamUrls => PublishedUrl.Length > 0 ? [Url, PublishedUrl] : [Url];
    public string Homepage { get; init; } = "";
    public string Favicon { get; init; } = "";
    public string Country { get; init; } = "";
    /// <summary>Two capital letters ("US"), or empty.</summary>
    public string CountryCode { get; init; } = "";
    public string State { get; init; } = "";
    public string Language { get; init; } = "";
    /// <summary>Comma-separated, as Radio Browser has them.</summary>
    public string Tags { get; init; } = "";
    public string Codec { get; init; } = "";
    public int Bitrate { get; init; }
    public int Clicks { get; init; }
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public bool EstimatedLocation { get; init; }
    /// <summary>Where an estimated position was placed: a state's name ("Louisiana") or the country's. Never saved.</summary>
    public string EstimatedArea { get; init; } = "";
    /// <summary>True when the station published a position that was set aside as far outside its country.</summary>
    public bool PositionDistrusted { get; init; }

    public bool HasPosition => Latitude is not null && Longitude is not null;

    /// <summary>The station without an estimated position (as it's saved; it's placed again, the same, when loaded).</summary>
    public Station Unplaced() => EstimatedLocation
        ? this with { Latitude = null, Longitude = null, EstimatedLocation = false, EstimatedArea = "", PositionDistrusted = false }
        : this;

    /// <summary>"Approximate location · Louisiana", or why a published position was set aside; empty for a real position.</summary>
    public string LocationNote =>
        !EstimatedLocation ? ""
        : PositionDistrusted ? StationText.Join("Listed position is outside its country", EstimatedArea.Length > 0 ? $"shown in {EstimatedArea}" : "")
        : StationText.Join("Approximate location", EstimatedArea);

    /// <summary>"US · MP3 · 128 kbps".</summary>
    public string Meta => StationText.Join(CountryCode, Codec, Bitrate > 0 ? $"{Bitrate} kbps" : "");

    /// <summary>The meta line and the first two tags: "US · MP3 · 128 kbps · jazz · smooth".</summary>
    public string Details => StationText.Join([Meta, .. StationText.CompactTags(Tags, 2)]);

    // ---- Reading -------------------------------------------------------------------------------

    /// <summary>A Radio Browser station object, or null when it has no id, name or playable address.</summary>
    public static Station? FromRadioBrowser(JsonNode? node)
    {
        if (node is not JsonObject o) return null;
        var uuid = Str(o["stationuuid"], 64);
        if (!IsUuid(uuid)) return null;
        var resolved = Str(o["url_resolved"], 2048);
        var published = Str(o["url"], 2048);
        var url = PlaylistFiles.IsUrl(resolved) ? resolved : published;
        if (!PlaylistFiles.IsUrl(url)) return null;
        var name = StationText.Clean(Str(o["name"], 300));
        if (name.Length == 0) return null;
        var code = Str(o["countrycode"], 2).ToUpperInvariant();
        double? lat = Num(o["geo_lat"]), lon = Num(o["geo_long"]);
        // 0,0 is in the sea off Africa: a station that says so has no position.
        if (lat is not { } la || lon is not { } lo || la is < -90 or > 90 || lo is < -180 or > 180 || (la == 0 && lo == 0)) lat = lon = null;
        return new Station
        {
            Uuid = uuid.ToLowerInvariant(),
            Name = name,
            Url = url,
            PublishedUrl = Alternative(url, published),
            Homepage = Http(Str(o["homepage"], 2048)),
            Favicon = Http(Str(o["favicon"], 2048)),
            Country = StationText.Clean(Str(o["country"], 120)),
            CountryCode = CountryCodePattern().IsMatch(code) ? code : "",
            State = StationText.Clean(Str(o["state"], 120)),
            Language = StationText.Clean(Str(o["language"], 120)),
            Tags = StationText.Clean(Str(o["tags"], 500)),
            Codec = StationText.Clean(Str(o["codec"], 16)).ToUpperInvariant(),
            Bitrate = (int)Math.Clamp(Num(o["bitrate"]) ?? 0, 0, 100_000),
            Clicks = (int)Math.Clamp(Num(o["clickcount"]) ?? 0, 0, int.MaxValue),
            Latitude = lat,
            Longitude = lon,
        };
    }

    /// <summary>Radio Browser's answer (an array of stations), skipping anything unusable.</summary>
    public static List<Station> ListFromRadioBrowser(string json)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(json); }
        catch (JsonException) { throw new InvalidDataException("Radio Browser sent something that isn't a station list."); }
        if (root is not JsonArray array) throw new InvalidDataException("Radio Browser sent something that isn't a station list.");
        var seen = new HashSet<string>();
        var list = new List<Station>(array.Count);
        foreach (var item in array)
            if (FromRadioBrowser(item) is { } s && seen.Add(s.Uuid)) list.Add(s);
        return list;
    }

    // ---- Saving (favourites, recent, caches) -------------------------------------------------------

    public JsonObject ToJson()
    {
        var o = new JsonObject
        {
            ["uuid"] = Uuid, ["name"] = Name, ["url"] = Url,
        };
        if (PublishedUrl.Length > 0) o["publishedUrl"] = PublishedUrl;
        void Add(string key, string value) { if (value.Length > 0) o[key] = value; }
        Add("homepage", Homepage); Add("favicon", Favicon); Add("country", Country); Add("countryCode", CountryCode);
        Add("state", State); Add("language", Language); Add("tags", Tags); Add("codec", Codec);
        if (Bitrate > 0) o["bitrate"] = Bitrate;
        if (Clicks > 0) o["clicks"] = Clicks;
        // Only a published position is saved: an estimate is made again, the same, when it's loaded.
        if (!EstimatedLocation && Latitude is { } lat && Longitude is { } lon) { o["lat"] = lat; o["lon"] = lon; }
        return o;
    }

    public static Station? FromJson(JsonNode? node)
    {
        if (node is not JsonObject o) return null;
        var uuid = Str(o["uuid"], 64);
        var url = Str(o["url"], 2048);
        var name = StationText.Clean(Str(o["name"], 300));
        if (!IsUuid(uuid) || !PlaylistFiles.IsUrl(url) || name.Length == 0) return null;
        var code = Str(o["countryCode"], 2).ToUpperInvariant();
        double? lat = Num(o["lat"]), lon = Num(o["lon"]);
        if (lat is not { } la || lon is not { } lo || la is < -90 or > 90 || lo is < -180 or > 180) lat = lon = null;
        return new Station
        {
            Uuid = uuid.ToLowerInvariant(), Name = name, Url = url, PublishedUrl = Alternative(url, Str(o["publishedUrl"], 2048)),
            Homepage = Http(Str(o["homepage"], 2048)), Favicon = Http(Str(o["favicon"], 2048)),
            Country = StationText.Clean(Str(o["country"], 120)), CountryCode = CountryCodePattern().IsMatch(code) ? code : "",
            State = StationText.Clean(Str(o["state"], 120)), Language = StationText.Clean(Str(o["language"], 120)),
            Tags = StationText.Clean(Str(o["tags"], 500)), Codec = StationText.Clean(Str(o["codec"], 16)),
            Bitrate = (int)Math.Clamp(Num(o["bitrate"]) ?? 0, 0, 100_000), Clicks = (int)Math.Clamp(Num(o["clicks"]) ?? 0, 0, int.MaxValue),
            Latitude = lat, Longitude = lon,
        };
    }

    public static JsonArray ToJson(IEnumerable<Station> stations) => new([.. stations.Select(s => (JsonNode)s.ToJson())]);

    public static List<Station> ListFromJson(JsonNode? node, int limit)
    {
        var list = new List<Station>();
        var seen = new HashSet<string>();
        if (node is JsonArray array)
            foreach (var item in array)
            {
                if (list.Count >= limit) break;
                if (FromJson(item) is { } s && seen.Add(s.Uuid)) list.Add(s);
            }
        return list;
    }

    // ---- Helpers ---------------------------------------------------------------------------------

    public static bool IsUuid(string s) => s.Length is >= 20 and <= 64 && UuidPattern().IsMatch(s);

    private static string Http(string s) => PlaylistFiles.IsUrl(s) ? s : "";

    /// <summary>A second address worth trying: an http(s) one that isn't <paramref name="url"/>, else empty.</summary>
    private static string Alternative(string url, string other) =>
        PlaylistFiles.IsUrl(other) && !string.Equals(other, url, StringComparison.Ordinal) ? other : "";

    private static string Str(JsonNode? node, int limit) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() is { } s
            ? (s.Length > limit ? s[..limit] : s).Trim()
            : "";

    /// <summary>A number, or a number written as text (Radio Browser has both); parsed from the text so any JSON number works.</summary>
    private static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        var text = v.GetValueKind() switch
        {
            JsonValueKind.Number => v.ToJsonString(),
            JsonValueKind.String => v.GetValue<string>(),
            _ => null,
        };
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;
    }

    [GeneratedRegex("^[0-9A-Fa-f-]+$")]
    private static partial Regex UuidPattern();

    [GeneratedRegex("^[A-Z]{2}$")]
    private static partial Regex CountryCodePattern();
}
