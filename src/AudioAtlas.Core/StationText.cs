using System.Text;
using System.Text.RegularExpressions;

namespace AudioAtlas.Core;

/// <summary>Station and track text, cleaned for showing: Radio Browser's and stations' text is community supplied.</summary>
public static partial class StationText
{
    /// <summary>Strips control, zero-width and bidi-control characters, collapses spaces and trims.</summary>
    public static string Clean(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c < 0x20 || c is >= '\u007f' and <= '\u009f' || c == '­' || c is >= '​' and <= '‏'
                || c is >= '‪' and <= '‮' || c is >= '⁠' and <= '⁩' || c == '﻿')
            {
                if (c is '\t' or '\n' or '\r') sb.Append(' ');
                continue;
            }
            sb.Append(c);
        }
        return Spaces().Replace(sb.ToString(), " ").Trim();
    }

    /// <summary>The parts that have something in them, each once, joined with " · ".</summary>
    public static string Join(params IEnumerable<string?> parts)
    {
        var output = new List<string>();
        foreach (var raw in parts)
        {
            var part = Edges().Replace(Clean(raw), "");
            if (part.Length > 0 && !output.Contains(part)) output.Add(part);
        }
        return string.Join(" · ", output);
    }

    /// <summary>The first few distinct tags.</summary>
    public static IReadOnlyList<string> CompactTags(string? tags, int maximum)
    {
        var output = new List<string>();
        foreach (var raw in (tags ?? "").Split(','))
        {
            if (output.Count >= maximum) break;
            var tag = Clean(raw);
            if (tag.Length > 0 && !output.Contains(tag, StringComparer.OrdinalIgnoreCase)) output.Add(tag);
        }
        return output;
    }

    /// <summary>
    /// Splits a station's "now playing" text into artist and title. A leading station name is removed
    /// only when it is the whole title or is followed by a separator, so "Rockwell - Somebody" on a
    /// station called "Rock" stays intact (Radio Atlas's rule).
    /// </summary>
    public static (string Artist, string Title) TrackParts(string? rawTitle, string? stationName)
    {
        var title = LeadingJunk().Replace(Clean(rawTitle), "").Trim();
        var station = Clean(stationName);
        if (station.Length > 0 && title.StartsWith(station, StringComparison.OrdinalIgnoreCase))
        {
            var rest = title[station.Length..];
            if (rest.Length == 0) title = "";
            else if (AfterStation().IsMatch(rest)) title = SeparatorRun().Replace(rest, "").Trim();
        }
        var split = ArtistTitle().Match(title);
        return split.Success ? (split.Groups[1].Value.Trim(), split.Groups[2].Value.Trim()) : ("", title);
    }

    /// <summary>What the station says is playing, unless it only repeats the station's name.</summary>
    public static string NowPlaying(string? streamTitle, string? stationName)
    {
        var title = Clean(streamTitle);
        return title.Length > 0 && !title.Equals(Clean(stationName), StringComparison.OrdinalIgnoreCase) ? title : "";
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"^[·|,\-\s]+|[·|,\-\s]+$")]
    private static partial Regex Edges();

    [GeneratedRegex(@"^[\s:|\-–—·]+")]
    private static partial Regex LeadingJunk();

    [GeneratedRegex(@"^(\s+[-–—|·:/]\s+|\s*[:|·]\s*)")]
    private static partial Regex AfterStation();

    [GeneratedRegex(@"^[\s:|\-–—·/]+")]
    private static partial Regex SeparatorRun();

    [GeneratedRegex(@"^(.+?)\s+[-–—]\s+(.+)$")]
    private static partial Regex ArtistTitle();
}
