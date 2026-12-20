using System.Text.Json.Nodes;
using AudioAtlas.Audio;
using AudioAtlas.Core;

namespace AudioAtlas.Tests;

/// <summary>Stations that won't play: the second address, the stall watchdog, ffmpeg's reasons, and the card's words.</summary>
public sealed class OutageTests
{
    private const string Uuid = "96062a7b-0601-11e8-ae97-52543be04c81";

    [Fact]
    public void KeepsThePublishedAddressWhenItDiffersFromTheResolvedOne()
    {
        var list = Station.ListFromRadioBrowser($$"""
            [{"stationuuid":"{{Uuid}}","name":"Two Ways","url":"http://a.example/listen.pls","url_resolved":"http://relay.example/stream"},
             {"stationuuid":"96062a7b-0601-11e8-ae97-52543be04c82","name":"One Way","url":"http://b.example/stream","url_resolved":"http://b.example/stream"},
             {"stationuuid":"96062a7b-0601-11e8-ae97-52543be04c83","name":"Unresolved","url":"http://c.example/stream","url_resolved":""},
             {"stationuuid":"96062a7b-0601-11e8-ae97-52543be04c84","name":"Odd","url":"javascript:alert(1)","url_resolved":"http://d.example/stream"}]
            """);
        Assert.Equal(["http://relay.example/stream", "http://a.example/listen.pls"], list[0].StreamUrls);
        Assert.Equal("", list[1].PublishedUrl);
        Assert.Equal(["http://b.example/stream"], list[1].StreamUrls);
        Assert.Equal(["http://c.example/stream"], list[2].StreamUrls);
        Assert.Equal(["http://d.example/stream"], list[3].StreamUrls); // only http(s) is ever tried

        // Saved (favourites, recent, caches) and read back with both.
        var again = Station.FromJson(JsonNode.Parse(list[0].ToJson().ToJsonString()));
        Assert.Equal(list[0].StreamUrls, again!.StreamUrls);
        Assert.Null(list[1].ToJson()["publishedUrl"]);
    }

    [Theory]
    [InlineData("The station didn't answer.", "Nobody's home.")]
    [InlineData("Can't connect: Name or service not known", "Nobody's home.")]
    [InlineData("The server said 403 Forbidden.", "The door's shut.")]
    [InlineData("The server said 404 Not Found.", "Moved out, no forwarding address.")]
    [InlineData("The server said 503 Service Unavailable.", "Closed for repairs.")]
    [InlineData("The station answered but sent no audio for 20 seconds.", "The lights are on, but nobody's talking.")]
    [InlineData("The station stopped sending (Server returned 403 Forbidden (access denied)).", "The lights are on, but nobody's talking.")]
    [InlineData("The connection was lost.", "Gone missing mid-sentence.")]
    [InlineData("Something nobody planned for.", "Missing in action.")]
    public void DescribesWhyAStationIsOutToLunch(string reason, string headline)
    {
        var outage = Outage.For("Radio Nowhere", Uuid, reason);
        Assert.Equal(headline, outage.Headline);
        Assert.Equal(reason, outage.Reason);
        Assert.Equal("Radio Nowhere", outage.StationName);
        Assert.NotEmpty(outage.Explanation);
    }

    [Fact]
    public void AStationAlwaysHangsTheSameSign()
    {
        var sign = Outage.For("A", Uuid, "x").Sign;
        Assert.Contains(sign, Outage.Signs);
        Assert.All(Enumerable.Range(0, 5), _ => Assert.Equal(sign, Outage.For("A", Uuid, "y").Sign));
        // Different stations get different signs, so it isn't always lunch.
        var signs = Enumerable.Range(0, 40).Select(i => Outage.For("A", $"96062a7b-0601-11e8-ae97-52543be04c{i:00}", "x").Sign).ToHashSet();
        Assert.True(signs.Count > 1);
    }

    [Theory]
    [InlineData("[https @ 0x55d0c2a3f1c0] HTTP error 403 Forbidden", "HTTP error 403 Forbidden")]
    [InlineData("https://radio.example/live.aac: Server returned 404 Not Found", "Server returned 404 Not Found")]
    [InlineData("Connection timed out", "Connection timed out")]
    [InlineData("   ", null)]
    public void TidiesFfmpegErrorLines(string line, string? tidy) => Assert.Equal(tidy, FfmpegDecoder.Tidy(line));

    [Fact]
    public async Task AStationThatSendsNothingStallsIntoAnError()
    {
        using var inner = new Silent();
        using var buffered = new BufferedDecoder(inner, endless: true, stallTimeout: TimeSpan.FromMilliseconds(150));
        var buf = new float[1024];
        Assert.Equal(0, buffered.Read(buf));
        Assert.False(buffered.EndOfStream); // a moment of nothing isn't the end
        for (var i = 0; i < 100 && !buffered.EndOfStream; i++)
        {
            buffered.Read(buf);
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.True(buffered.EndOfStream);
        Assert.Contains("sent no audio", buffered.Error);
        Assert.Equal(0, buffered.Read(buf));
    }

    [Fact]
    public async Task AFileOnAServerNeverStalls()
    {
        using var inner = new Silent();
        using var buffered = new BufferedDecoder(inner, endless: false, stallTimeout: TimeSpan.FromMilliseconds(50));
        var buf = new float[1024];
        for (var i = 0; i < 20; i++)
        {
            buffered.Read(buf);
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.False(buffered.EndOfStream);
        Assert.Null(buffered.Error);
    }

    /// <summary>A connection that's open and says nothing: Read waits until it's closed.</summary>
    private sealed class Silent : IAudioDecoder
    {
        private readonly ManualResetEventSlim _closed = new();
        public int Channels => 2;
        public int SampleRate => 44100;
        public long? TotalFrames => null;
        public int Read(Span<float> buffer) { _closed.Wait(); return 0; }
        public void Seek(long frame) { }
        public void Dispose() => _closed.Set();
    }
}
