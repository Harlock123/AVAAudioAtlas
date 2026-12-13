using System.Text.Json;

namespace AudioAtlas.Core;

/// <summary>One polygon of a country: its outline (and any holes) in degrees, and the outline on the unit sphere for drawing.</summary>
public sealed class CountryPolygon
{
    internal CountryPolygon(double[][] rings)
    {
        Rings = rings;
        var outer = rings[0];
        MinLon = MinLat = double.PositiveInfinity;
        MaxLon = MaxLat = double.NegativeInfinity;
        var sphere = new float[outer.Length / 2 * 3];
        for (var i = 0; i < outer.Length / 2; i++)
        {
            var (lon, lat) = (outer[2 * i], outer[2 * i + 1]);
            MinLon = Math.Min(MinLon, lon); MaxLon = Math.Max(MaxLon, lon);
            MinLat = Math.Min(MinLat, lat); MaxLat = Math.Max(MaxLat, lat);
            var v = Vec3.FromLatLon(lat, lon);
            sphere[3 * i] = (float)v.X; sphere[3 * i + 1] = (float)v.Y; sphere[3 * i + 2] = (float)v.Z;
        }
        Outline = sphere;
        Cap = RingCap.Of(sphere);
    }

    /// <summary>The outline first, then holes; each [lon, lat, lon, lat...].</summary>
    public double[][] Rings { get; }
    public double MinLon { get; }
    public double MaxLon { get; }
    public double MinLat { get; }
    public double MaxLat { get; }

    /// <summary>The outline as unit vectors, [x, y, z, x, y, z...].</summary>
    public float[] Outline { get; }
    public RingCap Cap { get; }

    /// <summary>Twice the outline's area in square degrees (for picking a country's main body).</summary>
    public double Area
    {
        get
        {
            var r = Rings[0];
            double sum = 0;
            for (int i = 0, j = r.Length / 2 - 1; i < r.Length / 2; j = i++) sum += r[2 * j] * r[2 * i + 1] - r[2 * i] * r[2 * j + 1];
            return Math.Abs(sum);
        }
    }

    public bool Contains(double latitude, double longitude)
    {
        if (latitude < MinLat || latitude > MaxLat || longitude < MinLon || longitude > MaxLon) return false;
        if (!InRing(Rings[0], latitude, longitude)) return false;
        for (var h = 1; h < Rings.Length; h++)
            if (InRing(Rings[h], latitude, longitude)) return false;
        return true;
    }

    private static bool InRing(double[] ring, double latitude, double longitude)
    {
        var inside = false;
        var n = ring.Length / 2;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            double xi = ring[2 * i], yi = ring[2 * i + 1], xj = ring[2 * j], yj = ring[2 * j + 1];
            var dy = yj - yi;
            if ((yi > latitude) != (yj > latitude) && longitude < (xj - xi) * (latitude - yi) / (dy == 0 ? 1e-12 : dy) + xi) inside = !inside;
        }
        return inside;
    }
}

/// <summary>A country on the map: Radio Browser's two-letter code, its name and its polygons.</summary>
public sealed class Country(string code, string name, IReadOnlyList<CountryPolygon> polygons)
{
    public string Code { get; } = code;
    public string Name { get; } = name;
    public IReadOnlyList<CountryPolygon> Polygons { get; } = polygons;
}

/// <summary>
/// The world's countries from Natural Earth (public domain), as Radio Atlas ships them: a detailed
/// map (1:50m, simplified) drawn when zoomed in, and a lighter one (1:110m) for the whole world.
/// </summary>
public sealed class WorldMap
{
    private static readonly Lazy<WorldMap> s_detailed = new(() => Load("countries.json"));
    private static readonly Lazy<WorldMap> s_world = new(() => Load("countries-world.json"));
    private readonly Dictionary<string, Country> _byCode = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (double Lat, double Lon)> _estimates = [];

    public WorldMap(IReadOnlyList<Country> countries)
    {
        Countries = countries;
        foreach (var c in countries) _byCode.TryAdd(c.Code, c);
    }

    /// <summary>The detailed map, used for hit tests, country centres and estimated positions.</summary>
    public static WorldMap Detailed => s_detailed.Value;

    /// <summary>The world-view map, drawn when zoomed out.</summary>
    public static WorldMap World => s_world.Value;

    public IReadOnlyList<Country> Countries { get; }

    public Country? Find(string? code) => code is { Length: 2 } && _byCode.TryGetValue(code, out var c) ? c : null;

    /// <summary>The country at a point, or null for the sea (and for places Natural Earth leaves without a code).</summary>
    public Country? CountryAt(double latitude, double longitude)
    {
        foreach (var country in Countries)
            foreach (var polygon in country.Polygons)
                if (polygon.Contains(latitude, longitude)) return country;
        return null;
    }

    /// <summary>The middle (area centroid) of a country's largest polygon, to turn the globe to.</summary>
    public (double Latitude, double Longitude)? Centre(string? code)
    {
        if (Find(code) is not { } country) return null;
        (double Area, double Lat, double Lon)? best = null;
        foreach (var polygon in country.Polygons)
        {
            var points = Unwrapped(polygon.Rings[0]);
            double cross = 0, lonSum = 0, latSum = 0;
            for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
            {
                var c = points[j].Lon * points[i].Lat - points[i].Lon * points[j].Lat;
                cross += c;
                lonSum += (points[j].Lon + points[i].Lon) * c;
                latSum += (points[j].Lat + points[i].Lat) * c;
            }
            var area = Math.Abs(cross);
            if (area < 1e-9 || (best is { } b && area <= b.Area)) continue;
            best = (area, latSum / (3 * cross), Globe.WrapLongitude(lonSum / (3 * cross)));
        }
        return best is { } r ? (r.Lat, r.Lon) : null;
    }

    /// <summary>
    /// A made-up but steady position inside a country for a station that publishes none: the same
    /// key always lands in the same place, so the station doesn't jump about between visits.
    /// </summary>
    public (double Latitude, double Longitude)? Estimate(string? code, string key)
    {
        if (Find(code) is not { } country) return null;
        var cacheKey = country.Code + ":" + key;
        lock (_estimates)
            if (_estimates.TryGetValue(cacheKey, out var known)) return known;

        var found = PointIn(country.Polygons, key);
        found ??= Centre(country.Code);
        if (found is { } f) lock (_estimates) _estimates[cacheKey] = f;
        return found;
    }

    /// <summary>
    /// A steady made-up point inside the largest of some polygons: FNV-1a of the key seeds a small
    /// LCG, and the first of its points that falls inside wins, as Radio Atlas does. Null if none does.
    /// </summary>
    internal static (double Latitude, double Longitude)? PointIn(IReadOnlyList<CountryPolygon> polygons, string key)
    {
        var main = polygons.MaxBy(p => p.Area);
        if (main is null) return null;
        var seed = 2166136261u;
        foreach (var ch in key) { seed ^= ch; seed *= 16777619u; }
        double Next() { seed = seed * 1664525u + 1013904223u; return seed / 4294967296.0; }
        for (var attempt = 0; attempt < 96; attempt++)
        {
            var lon = main.MinLon + Next() * (main.MaxLon - main.MinLon);
            var lat = main.MinLat + Next() * (main.MaxLat - main.MinLat);
            if (main.Contains(lat, lon)) return (lat, Globe.WrapLongitude(lon));
        }
        return null;
    }

    /// <summary>
    /// True when a published position is far from the country it's listed under. On another country's
    /// land, it must be more than <paramref name="margin"/> degrees beyond every part of its own (so a
    /// border town counts as home); in open sea, more than <paramref name="seaMargin"/> degrees, since the
    /// map leaves out small islands (the Azores, say) and the sea near a coast is often a coastal city.
    /// False for a country that isn't on the map.
    /// </summary>
    public bool IsFarOutside(string? code, double latitude, double longitude, double margin = 2, double seaMargin = 20)
    {
        if (Find(code) is not { } country) return false;
        var at = CountryAt(latitude, longitude);
        if (at?.Code == country.Code) return false;
        var allowed = at is null ? seaMargin : margin;
        foreach (var p in country.Polygons)
        {
            // A part that crosses the date line has a box spanning the world: it never rules a point out.
            if (latitude >= p.MinLat - allowed && latitude <= p.MaxLat + allowed
                && longitude >= p.MinLon - allowed && longitude <= p.MaxLon + allowed) return false;
        }
        return true;
    }

    private static List<(double Lon, double Lat)> Unwrapped(double[] ring)
    {
        var points = new List<(double Lon, double Lat)>(ring.Length / 2);
        var previous = ring.Length > 0 ? ring[0] : 0;
        for (var i = 0; i < ring.Length / 2; i++)
        {
            var lon = ring[2 * i];
            while (lon - previous > 180) lon -= 360;
            while (lon - previous < -180) lon += 360;
            points.Add((lon, ring[2 * i + 1]));
            previous = lon;
        }
        return points;
    }

    // ---- Loading -----------------------------------------------------------------------------

    public static WorldMap Load(string resource)
    {
        using var stream = typeof(WorldMap).Assembly.GetManifestResourceStream("AudioAtlas." + resource)
            ?? throw new FileNotFoundException($"The map {resource} is missing from the program.");
        return Parse(stream);
    }

    /// <summary>Reads a GeoJSON FeatureCollection of countries with <c>code</c> and <c>name</c> properties.</summary>
    public static WorldMap Parse(Stream geoJson)
    {
        using var doc = JsonDocument.Parse(geoJson);
        var countries = new List<Country>();
        foreach (var feature in doc.RootElement.GetProperty("features").EnumerateArray())
        {
            if (!feature.TryGetProperty("properties", out var props) || !feature.TryGetProperty("geometry", out var geometry)) continue;
            var code = props.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()!.ToUpperInvariant() : "";
            var name = props.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : code;
            if (code.Length != 2) continue; // "-99": places without a code to browse
            var polygons = ReadPolygons(geometry);
            if (polygons.Count > 0) countries.Add(new Country(code, name, polygons));
        }
        return new WorldMap(countries);
    }

    /// <summary>A GeoJSON Polygon or MultiPolygon's polygons (rings of fewer than three points dropped).</summary>
    internal static List<CountryPolygon> ReadPolygons(JsonElement geometry)
    {
        var type = geometry.GetProperty("type").GetString();
        var coordinates = geometry.GetProperty("coordinates");
        var polygons = new List<CountryPolygon>();
        IEnumerable<JsonElement> polys = type == "Polygon" ? [coordinates] : type == "MultiPolygon" ? coordinates.EnumerateArray() : [];
        foreach (var poly in polys)
        {
            var rings = new List<double[]>();
            foreach (var ring in poly.EnumerateArray())
            {
                var values = new List<double>();
                foreach (var point in ring.EnumerateArray())
                {
                    values.Add(point[0].GetDouble());
                    values.Add(point[1].GetDouble());
                }
                if (values.Count >= 6) rings.Add([.. values]);
                else if (rings.Count == 0) break;
            }
            if (rings.Count > 0) polygons.Add(new CountryPolygon([.. rings]));
        }
        return polygons;
    }
}
