using System.Diagnostics;
using System.Net.Http.Headers;

namespace AudioAtlas.Core;

/// <summary>A search's stations, and whether any of its requests failed (the rest still count).</summary>
public sealed record SearchResult(IReadOnlyList<Station> Stations, bool Incomplete);

/// <summary>
/// The community-run Radio Browser directory (radio-browser.info): the stations, never the audio.
/// Requests go to one server and fall back to the next when it's down or slow, as Radio Browser asks.
/// </summary>
public sealed class RadioBrowser
{
    public static readonly string[] DefaultServers = ["de1.api.radio-browser.info", "de2.api.radio-browser.info", "fi1.api.radio-browser.info"];

    /// <summary>How many of the world's stations the first, quick request brings (those with published positions).</summary>
    public const int WorldFirst = 500;
    /// <summary>Each later request adds this many more of the world's most-listened stations.</summary>
    public const int WorldPage = 500;
    public const int CountryLimit = 150;
    public const int SearchLimit = 80;

    private readonly HttpClient _http;
    private readonly IReadOnlyList<string> _servers;
    private int _preferred;

    public RadioBrowser(HttpClient http, IReadOnlyList<string>? servers = null)
    {
        _http = http;
        _servers = servers ?? DefaultServers;
        // Spread clients across the servers, as Radio Browser asks.
        _preferred = Random.Shared.Next(_servers.Count);
    }

    /// <summary>An HttpClient with the app's User-Agent and no overall timeout (each request has its own).</summary>
    public static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(6), AutomaticDecompression = System.Net.DecompressionMethods.All })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(AppInfo.Name, AppInfo.Version));
        return client;
    }

    /// <summary>The world's most-listened stations that publish a position: the first view of the globe.</summary>
    public Task<List<Station>> WorldAsync(CancellationToken ct = default) =>
        GetStationsAsync("/json/stations/search", ct, ("has_geo_info", "true"), ("hidebroken", "true"), ("order", "clickcount"),
            ("reverse", "true"), ("limit", WorldFirst.ToString()));

    /// <summary>The next page of the world's most-listened stations, positions or not (those without are placed in their country).</summary>
    public Task<List<Station>> WorldPageAsync(int offset, CancellationToken ct = default) =>
        GetStationsAsync("/json/stations/search", ct, ("hidebroken", "true"), ("order", "clickcount"), ("reverse", "true"),
            ("offset", offset.ToString()), ("limit", WorldPage.ToString()));

    /// <summary>A country's most-listened stations.</summary>
    public Task<List<Station>> CountryAsync(string code, CancellationToken ct = default) =>
        GetStationsAsync($"/json/stations/bycountrycodeexact/{Uri.EscapeDataString(code.ToUpperInvariant())}", ct,
            ("hidebroken", "true"), ("order", "clickcount"), ("reverse", "true"), ("limit", CountryLimit.ToString()));

    /// <summary>
    /// Searches station names, countries (a country's name or code finds its stations) and tags at
    /// once, most-listened first. Throws only when every request fails.
    /// </summary>
    public async Task<SearchResult> SearchAsync(string query, CancellationToken ct = default)
    {
        query = query.Trim();
        var code = CountryNames.Resolve(query);
        (string, string)[] common = [("hidebroken", "true"), ("order", "clickcount"), ("reverse", "true"), ("limit", SearchLimit.ToString())];
        var requests = new[]
        {
            GetStationsAsync("/json/stations/search", ct, [("name", query), .. common]),
            GetStationsAsync("/json/stations/search", ct, [code is null ? ("country", query) : ("countrycode", code), .. common]),
            GetStationsAsync("/json/stations/search", ct, [("tag", query), .. common]),
        };
        try { await Task.WhenAll(requests); }
        catch (Exception) when (!ct.IsCancellationRequested) { }
        ct.ThrowIfCancellationRequested();
        var answered = requests.Where(r => r.IsCompletedSuccessfully).Select(r => r.Result).ToList();
        if (answered.Count == 0) throw requests.Select(r => r.Exception?.GetBaseException()).OfType<HttpRequestException>().FirstOrDefault()
                                        ?? new HttpRequestException("Radio Browser is unavailable.");
        var merged = Catalog.Combine(answered, 3 * SearchLimit, replaceDuplicates: false).OrderByDescending(s => s.Clicks).ToList();
        return new SearchResult(merged, answered.Count < requests.Length);
    }

    /// <summary>Random stations that can go on the map, leaving out the ones in <paramref name="exclude"/> when others are left.</summary>
    public async Task<List<Station>> RandomAsync(IReadOnlySet<string> exclude, WorldMap map, CancellationToken ct = default)
    {
        var stations = await GetStationsAsync("/json/stations/search", ct, ("hidebroken", "true"), ("order", "random"), ("limit", "60"));
        var mappable = stations.Where(s => s.HasPosition || map.Find(s.CountryCode) is not null).ToList();
        var fresh = mappable.Where(s => !exclude.Contains(s.Uuid)).ToList();
        return fresh.Count > 0 ? fresh : mappable;
    }

    /// <summary>Tells Radio Browser a station was played (its popularity count). Never throws.</summary>
    public async Task CountClickAsync(string uuid)
    {
        if (!Station.IsUuid(uuid)) return;
        try
        {
            await GetAsync($"/json/url/{Uri.EscapeDataString(uuid)}", [], CancellationToken.None);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            Trace.WriteLine($"Radio Browser click count failed: {ex.Message}");
        }
    }

    private async Task<List<Station>> GetStationsAsync(string path, CancellationToken ct, params (string Key, string Value)[] query) =>
        Station.ListFromRadioBrowser(await GetAsync(path, query, ct));

    /// <summary>One request, tried on each server in turn (starting with the one that last answered).</summary>
    private async Task<string> GetAsync(string path, (string Key, string Value)[] query, CancellationToken ct)
    {
        var qs = query.Length == 0 ? "" : "?" + string.Join("&", query.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
        Exception? last = null;
        for (var attempt = 0; attempt < _servers.Count; attempt++)
        {
            var index = (_preferred + attempt) % _servers.Count;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                using var response = await _http.GetAsync($"https://{_servers[index]}{path}{qs}", HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > 16 << 20) throw new HttpRequestException("Radio Browser's answer was too big.");
                var text = await response.Content.ReadAsStringAsync(timeout.Token);
                _preferred = index;
                return text;
            }
            catch (HttpRequestException ex) { last = ex; }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { last = new HttpRequestException($"{_servers[index]} took too long to answer."); }
        }
        throw last as HttpRequestException ?? new HttpRequestException("Radio Browser is unavailable.", last);
    }
}
