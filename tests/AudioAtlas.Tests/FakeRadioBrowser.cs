using System.Net;
using System.Web;

namespace AudioAtlas.Tests;

/// <summary>
/// Radio Browser's API answered from a saved snapshot (Fixtures/, real stations as Radio Browser
/// listed them in December 2026): the world's most-listened stations, a few pages more, the United
/// States and Japan, and a search for "jazz". Anything else is an empty list.
/// </summary>
public sealed class FakeRadioBrowser : HttpMessageHandler
{
    public static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    /// <summary>Servers that refuse every request (to test falling back to the next).</summary>
    public HashSet<string> Down { get; } = [];
    /// <summary>Query keys (name, tag, country) whose searches fail.</summary>
    public HashSet<string> FailingSearches { get; } = [];
    public List<Uri> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri = request.RequestUri!;
        lock (Requests) Requests.Add(uri);
        if (Down.Contains(uri.Host)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var q = HttpUtility.ParseQueryString(uri.Query);
        string? file = null;
        var path = uri.AbsolutePath;
        if (path.StartsWith("/json/url/", StringComparison.Ordinal)) return Json("""{"ok":true}""");
        if (path.StartsWith("/json/stations/bycountrycodeexact/", StringComparison.Ordinal)) file = $"country-{path[^2..]}.json";
        else if (path == "/json/stations/search")
        {
            var key = new[] { "name", "tag", "country", "countrycode" }.FirstOrDefault(k => q[k] is not null);
            if (key is not null && FailingSearches.Contains(key)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            if (q["has_geo_info"] == "true") file = "world.json";
            else if (q["order"] == "random") file = "world-500.json";
            else if (q["offset"] is { } offset) file = $"world-{offset}.json";
            else if (key is "name" or "tag" or "country" && q[key]!.Equals("jazz", StringComparison.OrdinalIgnoreCase)) file = $"search-jazz-{key}.json";
            else if (key == "countrycode") file = $"country-{q[key]}.json";
        }
        var full = file is null ? null : Path.Combine(Fixtures, file);
        return Json(full is not null && File.Exists(full) ? File.ReadAllText(full) : "[]");
    }

    private static Task<HttpResponseMessage> Json(string text) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text, System.Text.Encoding.UTF8, "application/json") });

    public static List<Core.Station> Load(string file) => Core.Station.ListFromRadioBrowser(File.ReadAllText(Path.Combine(Fixtures, file)));
}
