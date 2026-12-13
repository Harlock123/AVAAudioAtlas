using System.Net;
using System.Text.Json.Nodes;
using AudioAtlas.Core;

namespace AudioAtlas.Tests;

public sealed class StationTests
{
    [Fact]
    public void ReadsRadioBrowserStations()
    {
        var world = FakeRadioBrowser.Load("world.json");
        Assert.Equal(500, world.Count);
        Assert.All(world, s =>
        {
            Assert.True(Station.IsUuid(s.Uuid));
            Assert.StartsWith("http", s.Url);
            Assert.True(s.HasPosition); // the first request asks for stations with positions
            Assert.Matches("^([A-Z]{2})?$", s.CountryCode);
        });
    }

    /// <summary>
    /// The saved Radio Browser answers keep no query strings: some stations publish addresses with
    /// play tokens (JWTs, keys) in them, which secret scanners rightly flag. Refresh them through the
    /// jq filter in AGENTS.md, which strips them.
    /// </summary>
    [Fact]
    public void TheFixturesHoldNoTokens()
    {
        foreach (var file in Directory.GetFiles(FakeRadioBrowser.Fixtures, "*.json"))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("eyJ", text); // the start of every JSON Web Token
            foreach (var node in (JsonNode.Parse(text) as JsonArray) ?? [])
                foreach (var key in new[] { "url", "url_resolved", "favicon", "homepage" })
                    if (node?[key]?.GetValue<string>() is { } url)
                        Assert.False(url.Contains('?') || url.Contains('#'), $"{Path.GetFileName(file)}: {url}");
        }
    }

    [Fact]
    public void SkipsUnusableStationsAndCleansText()
    {
        var json = """
        [
          {"stationuuid":"96062a7b-0601-11e8-ae97-52543be04c81","name":" Jazz​  \n FM ","url":"http://a.example/stream","url_resolved":"",
           "countrycode":"us","geo_lat":"40.7","geo_long":-74.0,"bitrate":128,"codec":"mp3","tags":"jazz,smooth jazz,jazz"},
          {"stationuuid":"not-a-uuid!","name":"Bad","url":"http://b.example/"},
          {"stationuuid":"96062a7b-0601-11e8-ae97-52543be04c82","name":"No address","url":"ftp://c.example/"},
          {"stationuuid":"96062a7b-0601-11e8-ae97-52543be04c83","name":"Null island","url":"https://d.example/","geo_lat":0,"geo_long":0}
        ]
        """;
        var list = Station.ListFromRadioBrowser(json);
        Assert.Equal(2, list.Count);
        var jazz = list[0];
        Assert.Equal("Jazz FM", jazz.Name);
        Assert.Equal("http://a.example/stream", jazz.Url);
        Assert.Equal("US", jazz.CountryCode);
        Assert.Equal(40.7, jazz.Latitude);
        Assert.Equal("US · MP3 · 128 kbps", jazz.Meta);
        Assert.Equal("US · MP3 · 128 kbps · jazz · smooth jazz", jazz.Details);
        Assert.False(list[1].HasPosition); // 0, 0 is no position
    }

    [Fact]
    public void RoundTripsThroughItsOwnJson()
    {
        var s = FakeRadioBrowser.Load("country-US.json")[0];
        var back = Station.FromJson(JsonNode.Parse(s.ToJson().ToJsonString()));
        Assert.Equal(s, back);
        // An estimated position isn't saved: it's made again, the same, when loaded.
        var estimated = s with { Latitude = 1, Longitude = 2, EstimatedLocation = true };
        Assert.Null(Station.FromJson(estimated.ToJson())!.Latitude);
    }

    [Theory]
    [InlineData("Miles Davis - So What", "Jazz FM", "Miles Davis", "So What")]
    [InlineData("Jazz FM - Miles Davis - So What", "Jazz FM", "Miles Davis", "So What")]
    [InlineData("Jazz FM", "Jazz FM", "", "")]
    [InlineData("Rockwell - Somebody's Watching Me", "Rock", "Rockwell", "Somebody's Watching Me")]
    [InlineData(" - Just a title", "X", "", "Just a title")]
    public void SplitsTrackTitles(string raw, string station, string artist, string title) =>
        Assert.Equal((artist, title), StationText.TrackParts(raw, station));

    [Fact]
    public void NowPlayingIgnoresTheStationsOwnName()
    {
        Assert.Equal("", StationText.NowPlaying("Jazz FM", "jazz fm"));
        Assert.Equal("Song", StationText.NowPlaying("Song", "Jazz FM"));
        Assert.Equal("ab", StationText.Clean("a‮b\u0000"));
    }
}

public sealed class GlobeTests
{
    [Fact]
    public void ProjectsTheCentreToTheMiddle()
    {
        var view = new GlobeView(48.85, 2.35);
        var p = view.Project(48.85, 2.35);
        Assert.Equal(0, p.X, 9);
        Assert.Equal(0, p.Y, 9);
        Assert.Equal(1, p.Depth, 9);
        Assert.False(view.Project(-48.85, -177.65).Visible); // the antipode
    }

    [Theory]
    [InlineData(18, -20, 0.3, -0.2)]
    [InlineData(-60, 170, -0.5, 0.6)]
    [InlineData(78, 0, 0.1, 0.9)]
    public void UnprojectUndoesProject(double lat, double lon, double x, double y)
    {
        var view = new GlobeView(lat, lon);
        var place = view.Unproject(x, y)!.Value;
        var back = view.Project(place.Latitude, place.Longitude);
        Assert.Equal(x, back.X, 9);
        Assert.Equal(y, back.Y, 9);
        Assert.Null(view.Unproject(0.9, 0.9)); // off the globe
    }

    [Fact]
    public void EastIsToTheRightAndNorthIsUp()
    {
        var view = new GlobeView(0, 0);
        Assert.True(view.Project(0, 20).X > 0);
        Assert.True(view.Project(20, 0).Y > 0);
    }

    [Fact]
    public void DraggingTurnsAndClampsTheGlobe()
    {
        var (lat, lon) = Globe.Rotate(0, 179, -100, 0, 1);
        Assert.Equal(-159, lon, 6); // wrapped past the date line
        Assert.Equal(Globe.MaximumLatitude, Globe.Rotate(70, 0, 0, 1000, 1).Latitude);
        Assert.Equal(0, lat);
    }

    [Fact]
    public void AFlickCoastsAndStops()
    {
        Assert.Equal((0, 0), Globe.LaunchVelocity(50, 50)); // too slow to coast
        var (vx, vy) = Globe.LaunchVelocity(10000, 0);
        Assert.Equal(Globe.KineticMaximumSpeed, Math.Sqrt(vx * vx + vy * vy), 6);
        double lat = 0, lon = 0;
        var active = true;
        var frames = 0;
        while (active && frames++ < 1000) (lat, lon, vx, vy, active) = Globe.Coast(lat, lon, vx, vy, 1 / 60.0, 1);
        Assert.False(active);
        Assert.InRange(frames, 60, 120); // 2400 px/s at 1800 px/s² stops in 1.33 s

        // A gentle flick to the right: 600 px/s coasts 100 px, turning the centre 22° west.
        (vx, vy, lon, active) = (600, 0, 0, true);
        while (active) (lat, lon, vx, vy, active) = Globe.Coast(lat, lon, vx, vy, 1 / 60.0, 1);
        Assert.Equal(-22, lon, 1);
    }

    [Fact]
    public void ALandingPrefersAnotherStationNearTheMiddle()
    {
        var a = Make("a", 10, 10);
        var b = Make("b", 1, 1);
        var view = new GlobeView(0, 0);
        Assert.Equal("b", Globe.NearestVisible([a, b], view, null, 800, 600, 1)!.Name);
        Assert.Equal("a", Globe.NearestVisible([a, b], view, b.Uuid, 800, 600, 1)!.Name);
    }

    internal static Station Make(string name, double? lat, double? lon, string country = "") => new()
    {
        Uuid = $"00000000-0000-0000-0000-{name.GetHashCode() & 0xFFFFFF:x12}", Name = name, Url = "http://example.com/" + name,
        Latitude = lat, Longitude = lon, CountryCode = country,
    };
}

public sealed class WorldMapTests
{
    [Theory]
    [InlineData(48.85, 2.35, "FR")]
    [InlineData(38.5, -98.0, "US")]
    [InlineData(35.68, 139.69, "JP")]
    [InlineData(-33.87, 151.21, "AU")]
    [InlineData(-1.29, 36.82, "KE")]
    public void FindsTheCountryAtAPlace(double lat, double lon, string code)
    {
        Assert.Equal(code, WorldMap.Detailed.CountryAt(lat, lon)?.Code);
        Assert.Equal(code, WorldMap.World.CountryAt(lat, lon)?.Code);
    }

    [Fact]
    public void TheSeaIsNoCountry() => Assert.Null(WorldMap.Detailed.CountryAt(30, -40));

    [Fact]
    public void CentresAreInsideTheirCountry()
    {
        var (lat, lon) = WorldMap.Detailed.Centre("US")!.Value; // the mainland, not Alaska or Hawaii
        Assert.InRange(lat, 35, 42);
        Assert.InRange(lon, -105, -95);
        Assert.Equal("FR", WorldMap.Detailed.CountryAt(WorldMap.Detailed.Centre("FR")!.Value.Latitude, WorldMap.Detailed.Centre("FR")!.Value.Longitude)?.Code);
    }

    [Fact]
    public void EstimatesAreSteadyAndInsideTheCountry()
    {
        var map = WorldMap.Detailed;
        var a = map.Estimate("DE", "some-station")!.Value;
        Assert.Equal(a, map.Estimate("DE", "some-station"));
        Assert.Equal("DE", map.CountryAt(a.Latitude, a.Longitude)?.Code);
        Assert.NotEqual(a, map.Estimate("DE", "another-station"));
        Assert.Null(map.Estimate("ZZ", "x"));
    }

    [Fact]
    public void EveryCountryHasATwoLetterCodeAndADrawableOutline()
    {
        Assert.InRange(WorldMap.Detailed.Countries.Count, 170, 180);
        Assert.All(WorldMap.World.Countries, c =>
        {
            Assert.Matches("^[A-Z]{2}$", c.Code);
            Assert.All(c.Polygons, p => Assert.Equal(p.Rings[0].Length / 2 * 3, p.Outline.Length));
        });
    }

    [Theory]
    [InlineData("usa", "US")]
    [InlineData("United Kingdom", "GB")]
    [InlineData("UK", "GB")]
    [InlineData("germany", "DE")]
    [InlineData("jp", "JP")]
    [InlineData("jazz", null)]
    public void ResolvesCountryNames(string query, string? code) => Assert.Equal(code, CountryNames.Resolve(query));
}

public sealed class RegionTests
{
    [Theory]
    [InlineData("US", "Louisiana", "LA")]
    [InlineData("US", "New Orleans, LA", "LA")]
    [InlineData("US", "new york city", "NY")]
    [InlineData("US", "West Virginia", "WV")]
    [InlineData("US", "Virginia", "VA")]
    [InlineData("US", "Washington, D.C.", "DC")]
    [InlineData("US", "District of Columbia", "DC")]
    [InlineData("CA", "Québec", "QC")]
    [InlineData("CA", "Quebec", "QC")]
    [InlineData("CA", "Toronto, ON", "ON")]
    [InlineData("US", "Somewhere", null)]
    [InlineData("DE", "Bavaria", null)]
    [InlineData("CA", "Louisiana", null)]
    public void FindsStatesAndProvinces(string country, string text, string? code) =>
        Assert.Equal(code, Regions.Default.Find(country, text)?.Code);

    [Fact]
    public void HasEveryStateAndProvince()
    {
        Assert.Equal(51, Regions.Default.All.Count(r => r.Country == "US")); // with DC
        Assert.Equal(13, Regions.Default.All.Count(r => r.Country == "CA"));
    }

    [Fact]
    public void AStationThatNamesItsStateLandsInIt()
    {
        var wwoz = GlobeTests.Make("WWOZ", null, null, "US") with { State = "Louisiana" };
        var placed = Catalog.Place(wwoz, WorldMap.Detailed)!;
        Assert.True(placed.EstimatedLocation);
        Assert.Equal("Louisiana", placed.EstimatedArea);
        Assert.Equal("Approximate location · Louisiana", placed.LocationNote);
        var la = Regions.Default.All.Single(r => r.Code == "LA");
        Assert.Contains(la.Polygons, p => p.Contains(placed.Latitude!.Value, placed.Longitude!.Value));
        Assert.Equal(placed, Catalog.Place(wwoz, WorldMap.Detailed)); // the same spot every time
    }

    [Fact]
    public void APositionFarOutsideItsCountryIsSetAside()
    {
        var map = WorldMap.Detailed;
        // Listed in Germany, published in the middle of the Atlantic.
        var sea = Catalog.Place(GlobeTests.Make("Schwarzwald", 18.8, -38.9, "DE"), map)!;
        Assert.True(sea.PositionDistrusted);
        Assert.Equal("DE", map.CountryAt(sea.Latitude!.Value, sea.Longitude!.Value)?.Code);
        Assert.StartsWith("Listed position is outside its country", sea.LocationNote);
        // Listed in the US, published in Germany.
        Assert.True(Catalog.Place(GlobeTests.Make("x", 51.3, 10.1, "US"), map)!.PositionDistrusted);
        // Near misses stay: a border town, a coastal city just offshore, an island the map leaves out.
        Assert.False(map.IsFarOutside("FR", 47.6, 7.59)); // Basel, by France
        Assert.False(map.IsFarOutside("SG", 1.27, 103.85));
        Assert.False(map.IsFarOutside("PT", 37.8, -25.5)); // the Azores
        var paris = GlobeTests.Make("Paris", 48.85, 2.35, "FR");
        Assert.Same(paris, Catalog.Place(paris, map));
    }
}

public sealed class CatalogTests
{
    [Fact]
    public void CombineKeepsOrderAndReplacesInPlace()
    {
        var a = GlobeTests.Make("a", 1, 1);
        var b = GlobeTests.Make("b", 2, 2);
        var a2 = a with { Name = "a again" };
        Assert.Equal(["a again", "b"], Catalog.Combine([[a, b], [a2]], 10, replaceDuplicates: true).Select(s => s.Name));
        Assert.Equal(["a", "b"], Catalog.Combine([[a, b], [a2]], 10, replaceDuplicates: false).Select(s => s.Name));
        Assert.Single(Catalog.Combine([[a, b]], 1, false));
    }

    [Fact]
    public void TheMapPlacesStationsWithoutPositionsAndPutsPriorityFirst()
    {
        var known = GlobeTests.Make("known", 10, 10);
        var german = GlobeTests.Make("german", null, null, "DE");
        var nowhere = GlobeTests.Make("nowhere", null, null);
        var map = Catalog.OnTheMap([[german], [known, nowhere]], WorldMap.Detailed, maximum: 2);
        Assert.Equal(["german", "known"], map.Select(s => s.Name));
        Assert.True(map[0].EstimatedLocation);
        Assert.Equal("DE", WorldMap.Detailed.CountryAt(map[0].Latitude!.Value, map[0].Longitude!.Value)?.Code);
    }

    [Fact]
    public void SearchFindsCountriesByNameAndOtherwiseText()
    {
        var stations = FakeRadioBrowser.Load("world.json");
        var german = Catalog.Search(stations, "germany");
        Assert.NotEmpty(german);
        Assert.All(german, s => Assert.Equal("DE", s.CountryCode));
        var jazz = Catalog.Search(stations, "jazz");
        Assert.All(jazz, s => Assert.Contains("jazz", s.Name + s.Tags, StringComparison.OrdinalIgnoreCase));
        Assert.Empty(Catalog.Search(stations, "   "));
    }

    [Fact]
    public void TheQueueIsCentredOnTheStationAndWraps()
    {
        var list = Enumerable.Range(0, 10).Select(i => GlobeTests.Make("s" + i, i, i)).ToList();
        var window = Catalog.Window(list, list[0].Uuid, 5);
        Assert.Equal(["s8", "s9", "s0", "s1", "s2"], window.Select(s => s.Name));
        Assert.Empty(Catalog.Window(list, "missing", 5));
    }
}

public sealed class RadioBrowserTests
{
    private static (RadioBrowser Browser, FakeRadioBrowser Fake) Make()
    {
        var fake = new FakeRadioBrowser();
        return (new RadioBrowser(new HttpClient(fake), ["a.test", "b.test"]), fake);
    }

    [Fact]
    public async Task FallsBackToAnotherServer()
    {
        var (browser, fake) = Make();
        fake.Down.Add("a.test");
        fake.Down.Add("b.test");
        await Assert.ThrowsAsync<HttpRequestException>(() => browser.WorldAsync(TestContext.Current.CancellationToken));
        fake.Down.Remove("b.test");
        Assert.Equal(500, (await browser.WorldAsync(TestContext.Current.CancellationToken)).Count);
        Assert.Contains(fake.Requests, r => r.Host == "b.test");
    }

    [Fact]
    public async Task SearchesNamesCountriesAndTagsTogether()
    {
        var (browser, fake) = Make();
        var result = await browser.SearchAsync("jazz", TestContext.Current.CancellationToken);
        Assert.False(result.Incomplete);
        Assert.InRange(result.Stations.Count, 81, 160); // names and tags, without repeats
        Assert.Equal(result.Stations.OrderByDescending(s => s.Clicks).Select(s => s.Uuid), result.Stations.Select(s => s.Uuid));

        fake.FailingSearches.Add("tag");
        var partial = await browser.SearchAsync("jazz", TestContext.Current.CancellationToken);
        Assert.True(partial.Incomplete);
        Assert.Equal(80, partial.Stations.Count);
    }

    [Fact]
    public async Task ACountryNameSearchesByCode()
    {
        var (browser, fake) = Make();
        var result = await browser.SearchAsync("USA", TestContext.Current.CancellationToken);
        Assert.Contains(fake.Requests, r => r.Query.Contains("countrycode=US"));
        Assert.Contains(result.Stations, s => s.CountryCode == "US");
    }

    [Fact]
    public async Task RandomAvoidsRecentStations()
    {
        var (browser, _) = Make();
        var first = await browser.RandomAsync(new HashSet<string>(), WorldMap.Detailed, TestContext.Current.CancellationToken);
        var exclude = first.Take(10).Select(s => s.Uuid).ToHashSet();
        var next = await browser.RandomAsync(exclude, WorldMap.Detailed, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(next, s => exclude.Contains(s.Uuid));
    }
}

public sealed class SettingsTests
{
    [Fact]
    public void RoundTripsAndKeepsLimits()
    {
        var dir = Directory.CreateTempSubdirectory("atlas-settings-").FullName;
        var path = Path.Combine(dir, "settings.json");
        var stations = FakeRadioBrowser.Load("world.json");
        var settings = new AtlasSettings { Volume = 0.42, Muted = true, OutputDevice = "Speakers", Theme = "Nord" };
        Assert.True(settings.ToggleFavorite(stations[0]));
        Assert.True(settings.ToggleFavorite(stations[1]));
        Assert.False(settings.ToggleFavorite(stations[0]));
        foreach (var s in stations.Take(60)) settings.Played(s);
        settings.Played(stations[5]);
        settings.Save(path);

        var back = AtlasSettings.Load(path);
        Assert.Equal(0.42, back.Volume);
        Assert.True(back.Muted);
        Assert.Equal("Speakers", back.OutputDevice);
        Assert.Equal("Nord", back.Theme);
        Assert.Equal([stations[1].Uuid], back.Favorites.Select(f => f.Uuid));
        Assert.Equal(AtlasSettings.MaximumRecent, back.Recent.Count);
        Assert.Equal(stations[5].Uuid, back.Recent[0].Uuid);
        Assert.Null(back.LoadProblem);
    }

    [Fact]
    public void AnUnreadableFileIsKeptAside()
    {
        var dir = Directory.CreateTempSubdirectory("atlas-settings-").FullName;
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "{ not json");
        var settings = AtlasSettings.Load(path);
        Assert.NotNull(settings.LoadProblem);
        Assert.Equal("{ not json", File.ReadAllText(path + ".unreadable"));
        Assert.Empty(settings.Favorites);
    }

    [Fact]
    public void TheCacheKeepsStationLists()
    {
        var cache = new StationCache(Directory.CreateTempSubdirectory("atlas-cache-").FullName);
        Assert.Null(cache.Read("world"));
        var stations = FakeRadioBrowser.Load("country-JP.json");
        cache.Write("country-JP", stations);
        var (back, age) = cache.Read("country-JP")!.Value;
        Assert.Equal(stations.Select(s => s.Uuid), back.Select(s => s.Uuid));
        Assert.True(age < TimeSpan.FromMinutes(1));
    }
}

public sealed class FaviconTests
{
    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.20.0.1", false)]
    [InlineData("192.168.1.10", false)]
    [InlineData("169.254.1.1", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("198.18.0.5", false)]
    [InlineData("::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("::ffff:192.168.0.1", false)]
    [InlineData("93.184.216.34", true)]
    [InlineData("2606:2800:220:1::1", true)]
    public void OnlyPublicAddressesAreFetched(string address, bool expected) =>
        Assert.Equal(expected, Favicons.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public void OnlyImagesAreKept()
    {
        Assert.True(Favicons.LooksLikeImage([0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10, 0, 0, 0, 13, 1]));
        Assert.True(Favicons.LooksLikeImage([0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.False(Favicons.LooksLikeImage("<!DOCTYPE html><html>"u8));
    }

    [Fact]
    public async Task LogosAreCachedAndRefusalsRemembered()
    {
        var calls = 0;
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10, 0, 0, 0, 13, 1, 2, 3 };
        var handler = new Handler(request =>
        {
            calls++;
            return request.RequestUri!.AbsolutePath == "/logo.png"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(png) }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>not an image</html>") };
        });
        var dir = Directory.CreateTempSubdirectory("atlas-logos-").FullName;
        var logos = new Favicons(dir, new HttpClient(handler));
        Assert.Equal(png, await logos.GetAsync("https://example.com/logo.png"));
        Assert.Null(await logos.GetAsync("https://example.com/page"));
        Assert.Null(await logos.GetAsync("not a url"));
        var again = new Favicons(dir, new HttpClient(handler));
        Assert.Equal(png, await again.GetAsync("https://example.com/logo.png"));
        Assert.Null(await again.GetAsync("https://example.com/page"));
        Assert.Equal(2, calls);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
    }
}
