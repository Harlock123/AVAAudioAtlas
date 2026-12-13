using System.Text.Json;

namespace AudioAtlas.Core;

/// <summary>Country names and codes people type ("usa", "germany", "de") to Radio Browser's two-letter codes.</summary>
public static class CountryNames
{
    private static readonly Lazy<Dictionary<string, string>> s_names = new(Load);

    /// <summary>The country a query names, or null.</summary>
    public static string? Resolve(string? query) =>
        query?.Trim().ToLowerInvariant() is { Length: > 0 } key && s_names.Value.TryGetValue(key, out var code) ? code : null;

    /// <summary>A country's name for showing: the map's, else Radio Browser's for the station, else the code.</summary>
    public static string NameOf(string code, string? fallback = null) =>
        WorldMap.Detailed.Find(code)?.Name ?? (string.IsNullOrWhiteSpace(fallback) ? code : fallback);

    private static Dictionary<string, string> Load()
    {
        using var stream = typeof(CountryNames).Assembly.GetManifestResourceStream("AudioAtlas.country-search.json")
            ?? throw new FileNotFoundException("The country names are missing from the program.");
        var raw = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
        return raw.Where(p => p.Value.Length == 2).ToDictionary(p => p.Key.ToLowerInvariant(), p => p.Value.ToUpperInvariant());
    }
}

/// <summary>Combining and filtering station lists, as Radio Atlas does.</summary>
public static class Catalog
{
    /// <summary>How many stations the globe shows at most.</summary>
    public const int MaximumSignals = 5500;

    /// <summary>
    /// Every station once (by id), in order, up to <paramref name="maximum"/>; when
    /// <paramref name="replaceDuplicates"/>, a later list's copy of a station replaces the earlier one in place.
    /// </summary>
    public static List<Station> Combine(IEnumerable<IEnumerable<Station>> groups, int maximum, bool replaceDuplicates)
    {
        var output = new List<Station>();
        var seen = new Dictionary<string, int>();
        var first = true;
        foreach (var group in groups)
        {
            foreach (var s in group)
            {
                if (seen.TryGetValue(s.Uuid, out var at))
                {
                    if (replaceDuplicates && !first) output[at] = s;
                    continue;
                }
                if (output.Count >= maximum) continue;
                seen[s.Uuid] = output.Count;
                output.Add(s);
            }
            first = false;
        }
        return output;
    }

    /// <summary>
    /// The stations to put on the globe, each once, earlier lists first (so the list on show and
    /// the countries browsed win over the world's background signals when there are too many), each
    /// with a position: published, or estimated inside its country. Stations with neither are left off.
    /// </summary>
    public static List<Station> OnTheMap(IEnumerable<IEnumerable<Station>> priority, WorldMap map, int maximum = MaximumSignals)
    {
        var output = new List<Station>();
        var seen = new HashSet<string>();
        foreach (var group in priority)
            foreach (var s in group)
            {
                if (output.Count >= maximum) return output;
                if (!seen.Add(s.Uuid)) continue;
                if (Place(s, map) is { } placed) output.Add(placed);
            }
        return output;
    }

    /// <summary>
    /// The station with a position to draw it at: its own, unless that is far outside the country it's
    /// listed under (a wrong entry in the directory); otherwise a steady estimate inside its state or
    /// province (US and Canada, when it says which), else inside its country. Null when it has none of these.
    /// </summary>
    public static Station? Place(Station s, WorldMap map, Regions? regions = null)
    {
        if (s.EstimatedLocation) return s;
        var distrusted = false;
        if (s is { Latitude: { } lat, Longitude: { } lon })
        {
            if (!map.IsFarOutside(s.CountryCode, lat, lon)) return s;
            distrusted = true;
        }
        regions ??= Regions.Default;
        if (regions.Find(s.CountryCode, s.State) is { } region && regions.Estimate(region, s.Uuid) is { } r)
            return s with { Latitude = r.Latitude, Longitude = r.Longitude, EstimatedLocation = true, EstimatedArea = region.Name, PositionDistrusted = distrusted };
        if (map.Estimate(s.CountryCode, s.Uuid) is { } e)
            return s with { Latitude = e.Latitude, Longitude = e.Longitude, EstimatedLocation = true, EstimatedArea = map.Find(s.CountryCode)?.Name ?? s.CountryCode, PositionDistrusted = distrusted };
        return distrusted ? s : null; // a country that isn't on the map: its own position is all there is
    }

    /// <summary>
    /// The instant search over stations already loaded: a country's name or code matches its stations;
    /// otherwise the name, country, state, language, tags and codec are searched for the text.
    /// </summary>
    public static List<Station> Search(IEnumerable<Station> stations, string? query, int maximum = 150)
    {
        var wanted = (query ?? "").Trim();
        if (wanted.Length == 0) return [];
        var code = CountryNames.Resolve(wanted);
        var output = new List<Station>();
        foreach (var s in stations)
        {
            if (output.Count >= maximum) break;
            if (code is not null && s.CountryCode == code) { output.Add(s); continue; }
            string[] fields = [s.Name, code is null ? s.Country : "", code is null ? s.CountryCode : "", s.State, s.Language, s.Tags, s.Codec];
            if (fields.Any(f => f.Contains(wanted, StringComparison.OrdinalIgnoreCase))) output.Add(s);
        }
        return output;
    }

    public static List<Station> ForCountry(IEnumerable<Station> stations, string code, int maximum = 150) =>
        stations.Where(s => s.CountryCode.Equals(code, StringComparison.OrdinalIgnoreCase)).Take(maximum).ToList();

    /// <summary>
    /// The queue Next and Previous move through: up to <paramref name="maximum"/> stations of the list
    /// a station was played from, centred on it and wrapping round (Radio Atlas's 500).
    /// </summary>
    public static List<Station> Window(IReadOnlyList<Station> stations, string uuid, int maximum = 500)
    {
        var index = stations.ToList().FindIndex(s => s.Uuid == uuid);
        if (index < 0) return [];
        var limit = Math.Min(stations.Count, Math.Max(1, maximum));
        var start = (index - (limit - 1) / 2 + stations.Count) % stations.Count;
        var output = new List<Station>(limit);
        for (var i = 0; i < limit; i++) output.Add(stations[(start + i) % stations.Count]);
        return output;
    }
}
