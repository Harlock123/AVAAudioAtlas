using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AudioAtlas.Core;

/// <summary>
/// A page's audio as yt-dlp found it: a direct address ffmpeg can open (with the headers it
/// wants), good for a few hours. Resolve again rather than keeping it.
/// </summary>
public sealed record WebMedia(string StreamUrl, string Title)
{
    public string? Artist { get; init; }
    public TimeSpan? Duration { get; init; }
    public bool IsLive { get; init; }
    /// <summary>"OPUS", "AAC", "MP3"...</summary>
    public string? Codec { get; init; }
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
}

/// <summary>yt-dlp failed, or isn't there. The message is meant for the user.</summary>
public sealed class YtDlpException(string message) : IOException(message);

/// <summary>
/// Audio from YouTube, SoundCloud, Bandcamp and the many other sites yt-dlp knows, through the
/// <c>yt-dlp</c> program (copied from AVAOmarchyAMP, trimmed to playing).
/// A page's audio address is only looked up when it's played, since those addresses expire.
/// </summary>
public sealed class YtDlp
{
    /// <summary>Runs yt-dlp with these arguments and returns what it printed (tests pass a fake).</summary>
    public delegate Task<string> Runner(IReadOnlyList<string> args, CancellationToken ct);

    public const string NotInstalled = "This needs yt-dlp, which isn't installed (or isn't on the PATH).";

    /// <summary>The yt-dlp on this computer.</summary>
    public static YtDlp Default { get; } = new();

    private readonly Runner? _run;
    private string? _program;

    public YtDlp(Runner? run = null) => _run = run;

    /// <summary>True when yt-dlp can be run (looked for again each time until it's found, so installing it works without a restart).</summary>
    public bool IsAvailable => _run is not null || Program is not null;

    private string? Program => _program ??= Programs.Find("yt-dlp");

    // Sites whose pages are worth handing straight to yt-dlp (anything else is tried only when it turns out to be a web page).
    private static readonly string[] Hosts =
    [
        "youtube.com", "youtu.be", "youtube-nocookie.com", "soundcloud.com", "bandcamp.com", "mixcloud.com", "vimeo.com",
        "bilibili.com", "dailymotion.com", "twitch.tv", "audiomack.com", "nicovideo.jp", "odysee.com",
    ];

    /// <summary>True for a page on a site yt-dlp is for (YouTube, SoundCloud, Bandcamp...), rather than a stream or file.</summary>
    public static bool Handles(string location)
    {
        if (!PlaylistFiles.IsUrl(location) || !Uri.TryCreate(location, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host.ToLowerInvariant();
        return Hosts.Any(h => host == h || host.EndsWith("." + h, StringComparison.Ordinal));
    }

    /// <summary>The audio behind a page, ready to play now.</summary>
    public async Task<WebMedia> ResolveAsync(string url, CancellationToken ct = default)
    {
        var json = await RunAsync(["-J", "-f", "bestaudio/best", "--no-playlist", "--no-warnings", url], ct);
        return ParseMedia(json);
    }

    // ---- Reading yt-dlp's JSON ----------------------------------------------------------------

    internal static WebMedia ParseMedia(string json)
    {
        var root = Parse(json);
        // An album or playlist despite --no-playlist: its first track.
        if (Str(root["_type"]) == "playlist")
            root = (root["entries"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault()
                   ?? throw new YtDlpException("That list is empty.");

        // A format yt-dlp would merge (video + audio) lists its parts; take the audio one.
        var format = (root["requested_formats"] as JsonArray ?? []).OfType<JsonObject>()
                         .FirstOrDefault(f => Str(f["acodec"]) is { } a && a != "none")
                     ?? root;
        var stream = Str(format["url"]) ?? Str(root["url"]) ?? throw new YtDlpException("yt-dlp found no audio there.");
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if ((format["http_headers"] ?? root["http_headers"]) is JsonObject h)
            foreach (var (key, value) in h)
                if (Str(value) is { } v) headers[key] = v;

        var live = root["is_live"]?.GetValueKind() == JsonValueKind.True || Str(root["live_status"]) == "is_live";
        var youTube = (Str(root["extractor_key"]) ?? "").StartsWith("Youtube", StringComparison.Ordinal);
        var title = Str(root["track"]) ?? Str(root["title"]) ?? stream;
        // yt-dlp stamps a live stream's title with the time it was asked ("... 2026-12-13 00:17").
        if (live) title = Regex.Replace(title, @"\s+\d{4}-\d{2}-\d{2} \d{2}:\d{2}$", "");
        return new WebMedia(stream, title)
        {
            Artist = Str(root["artist"]) ?? (youTube ? null : Str(root["creator"]) ?? Str(root["uploader"]) ?? Str(root["channel"])),
            Duration = !live && Num(root["duration"]) is { } s && s > 0 ? TimeSpan.FromSeconds(s) : null,
            IsLive = live,
            Codec = CodecName(Str(format["acodec"]), Str(format["ext"]) ?? Str(root["ext"])),
            Headers = headers,
        };
    }

    private static string? CodecName(string? acodec, string? ext)
    {
        var codec = acodec?.Split('.')[0].ToLowerInvariant();
        return codec switch
        {
            null or "none" or "" => ext?.ToUpperInvariant(),
            "mp4a" or "aac" => "AAC",
            "mp3" => "MP3",
            "opus" => "OPUS",
            "vorbis" => "OGG",
            "flac" => "FLAC",
            _ => codec.Length <= 5 ? codec.ToUpperInvariant() : ext?.ToUpperInvariant(),
        };
    }

    private static JsonObject Parse(string json)
    {
        try
        {
            return JsonNode.Parse(json) as JsonObject ?? throw new YtDlpException("yt-dlp gave an answer this app can't read.");
        }
        catch (JsonException)
        {
            throw new YtDlpException("yt-dlp gave an answer this app can't read.");
        }
    }

    private static string? Str(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() is { Length: > 0 } s ? s : null;

    private static double? Num(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.Number ? v.GetValue<double>() : null;

    // ---- Running it -------------------------------------------------------------------------

    private async Task<string> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        if (_run is not null) return await _run(args, ct);
        var program = Program ?? throw new YtDlpException(NotInstalled);
        var info = new ProcessStartInfo(program)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);

        Process process;
        try
        {
            process = Process.Start(info) ?? throw new YtDlpException("yt-dlp didn't start.");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new YtDlpException($"yt-dlp didn't start: {ex.Message}");
        }

        using (process)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
                var text = await output;
                // A list with an unavailable video in it still prints the rest, with a failing exit code.
                if (process.ExitCode == 0 || text.TrimStart().StartsWith('{')) return text;
                throw new YtDlpException(ErrorMessage(await errors));
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                ct.ThrowIfCancellationRequested();
                throw new YtDlpException("yt-dlp took too long to answer.");
            }
        }
    }

    /// <summary>yt-dlp's last "ERROR: [site] id: why", as just the why.</summary>
    internal static string ErrorMessage(string stderr)
    {
        var line = stderr.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("ERROR:", StringComparison.Ordinal));
        if (line is null) return "yt-dlp couldn't read that.";
        line = line["ERROR:".Length..].Trim();
        line = Regex.Replace(line, @"^\[[^\]]+\]\s*(\S+:\s+)?", "");
        return line.Length > 0 ? line : "yt-dlp couldn't read that.";
    }
}
