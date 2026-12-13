using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AudioAtlas.Core;

/// <summary>A state or province: its country, postal code ("LA", "QC"), name and outline.</summary>
public sealed class Region(string country, string code, string name, IReadOnlyList<CountryPolygon> polygons)
{
    public string Country { get; } = country;
    public string Code { get; } = code;
    public string Name { get; } = name;
    public IReadOnlyList<CountryPolygon> Polygons { get; } = polygons;
}

/// <summary>
/// The states of the United States (and DC) and the provinces and territories of Canada, from
/// Natural Earth's 1:50m admin-1 map (public domain), so a station that publishes no position but
/// says where it is ("Louisiana", "New Orleans, LA", "Québec") lands in its state, not anywhere in
/// its country.
/// </summary>
public sealed class Regions
{
    private static readonly Lazy<Regions> s_default = new(Load);
    private readonly List<Region> _all;
    private readonly Dictionary<string, Region> _byKey = [];
    private readonly Dictionary<string, (double, double)> _estimates = [];

    public Regions(IEnumerable<Region> regions)
    {
        _all = [.. regions];
        foreach (var r in _all)
        {
            _byKey.TryAdd(r.Country + ":" + Normalise(r.Name), r);
            _byKey.TryAdd(r.Country + ":" + r.Code.ToLowerInvariant(), r);
        }
        // The capital goes by other names too.
        if (_all.FirstOrDefault(r => r is { Country: "US", Code: "DC" }) is { } dc)
            foreach (var alias in new[] { "washington dc", "washington d c", "d c", "washington district of columbia" })
                _byKey.TryAdd("US:" + alias, dc);
    }

    public static Regions Default => s_default.Value;

    public IReadOnlyList<Region> All => _all;

    /// <summary>
    /// The state a station's "state" text names, in its country, or null. It tries the whole text,
    /// then each comma-separated part from the last ("New Orleans, LA"), then a state's name inside it
    /// ("New York City"), the longest first so "West Virginia" isn't taken for "Virginia".
    /// </summary>
    public Region? Find(string? countryCode, string? stateText)
    {
        if (countryCode is not ("US" or "CA") || string.IsNullOrWhiteSpace(stateText)) return null;
        var whole = Normalise(stateText);
        if (Lookup(countryCode, whole) is { } exact) return exact;
        foreach (var part in stateText.Split(',', ';', '/').Reverse())
            if (Lookup(countryCode, Normalise(part)) is { } r) return r;
        return _all.Where(r => r.Country == countryCode && r.Name.Length > 4 && $" {whole} ".Contains($" {Normalise(r.Name)} ", StringComparison.Ordinal))
                   .MaxBy(r => r.Name.Length);
    }

    private Region? Lookup(string country, string key) => key.Length > 0 && _byKey.TryGetValue(country + ":" + key, out var r) ? r : null;

    /// <summary>A steady made-up point inside the state, for a station with this key (its id).</summary>
    public (double Latitude, double Longitude)? Estimate(Region region, string key)
    {
        var cacheKey = region.Country + region.Code + ":" + key;
        lock (_estimates)
            if (_estimates.TryGetValue(cacheKey, out var known)) return known;
        var found = WorldMap.PointIn(region.Polygons, key);
        if (found is { } f) lock (_estimates) _estimates[cacheKey] = f;
        return found;
    }

    /// <summary>Lower case, no accents, letters and digits separated by single spaces ("Québec" → "quebec", "D.C." → "d c").</summary>
    public static string Normalise(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static Regions Load()
    {
        using var stream = typeof(Regions).Assembly.GetManifestResourceStream("AudioAtlas.states.json")
            ?? throw new FileNotFoundException("The state map is missing from the program.");
        using var doc = JsonDocument.Parse(stream);
        var regions = new List<Region>();
        foreach (var feature in doc.RootElement.GetProperty("features").EnumerateArray())
        {
            var props = feature.GetProperty("properties");
            var polygons = WorldMap.ReadPolygons(feature.GetProperty("geometry"));
            if (polygons.Count > 0)
                regions.Add(new Region(props.GetProperty("country").GetString()!, props.GetProperty("code").GetString()!, props.GetProperty("name").GetString()!, polygons));
        }
        return new Regions(regions);
    }
}
