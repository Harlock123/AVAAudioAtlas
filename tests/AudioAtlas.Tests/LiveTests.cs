using AudioAtlas.Audio;
using AudioAtlas.Core;

namespace AudioAtlas.Tests;

/// <summary>
/// The real Radio Browser and a real station, for checking by hand: skipped unless
/// AUDIOATLAS_LIVE=1. Decodes a few seconds of a stream; nothing is played aloud.
/// </summary>
public sealed class LiveTests
{
    [Fact]
    public async Task FindsAndDecodesARealStation()
    {
        if (Environment.GetEnvironmentVariable("AUDIOATLAS_LIVE") != "1") Assert.Skip("Set AUDIOATLAS_LIVE=1 to use the network.");
        var ct = TestContext.Current.CancellationToken;
        var browser = new RadioBrowser(RadioBrowser.CreateClient());
        var world = await browser.WorldAsync(ct);
        Assert.Equal(RadioBrowser.WorldFirst, world.Count);
        var search = await browser.SearchAsync("jazz", ct);
        Assert.NotEmpty(search.Stations);
        var country = await browser.CountryAsync("NL", ct);
        Assert.All(country, s => Assert.Equal("NL", s.CountryCode));

        // The most-listened MP3 stations, until one plays: real decoding through AVAOmarchyAMP's stream code.
        var errors = new List<string>();
        foreach (var station in world.Where(s => s.Codec == "MP3").Take(5))
        {
            try
            {
                using var decoder = await Task.Run(() => AudioDecoders.Open(station.Url), ct);
                var buffer = new float[4096 * decoder.Channels];
                var frames = 0L;
                var until = DateTime.UtcNow.AddSeconds(15);
                while (frames < decoder.SampleRate * 2 && DateTime.UtcNow < until)
                {
                    var read = decoder.Read(buffer);
                    if (read == 0) await Task.Delay(50, ct);
                    frames += read / decoder.Channels;
                }
                Assert.True(frames >= decoder.SampleRate * 2, $"{station.Name}: only {frames} frames");
                await browser.CountClickAsync(station.Uuid);
                return;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException)
            {
                errors.Add($"{station.Name}: {ex.Message}");
            }
        }
        Assert.Fail("No station played: " + string.Join("; ", errors));
    }

    [Fact]
    public void ListsAndOpensTheOutputs()
    {
        if (Environment.GetEnvironmentVariable("AUDIOATLAS_LIVE") != "1") Assert.Skip("Set AUDIOATLAS_LIVE=1 to use the sound outputs.");
        var outputs = OpenAlPlayer.OutputDevices();
        Assert.NotEmpty(outputs);
        TestContext.Current.SendDiagnosticMessage("Outputs: " + string.Join(" | ", outputs));
        using var player = OpenAlPlayer.CreateOrSilent(outputs[^1]);
        Assert.True(player.IsAvailable, player.Problem);
        using var fallback = OpenAlPlayer.CreateOrSilent("No such output");
        Assert.True(fallback.IsAvailable, fallback.Problem); // a vanished output falls back to the default
        Assert.Null(fallback.OutputDevice);
        // Moving the sound in place (OpenAL Soft's reopen), there and back.
        Assert.True(fallback.SetOutputDevice(outputs[0]));
        Assert.Equal(outputs[0], fallback.OutputDevice);
        Assert.True(fallback.SetOutputDevice(null));
        Assert.Null(fallback.OutputDevice);
    }
}
