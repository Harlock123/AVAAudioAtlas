namespace AudioAtlas.Core;

/// <summary>
/// What the "out to lunch" card says when a station can't be played: a sign for the tower, a headline and
/// a plain explanation chosen from the reason, and the reason itself. Built from our own error messages
/// (HttpSource, BufferedDecoder); an unknown one still gets a card, with the reason shown as it is.
/// </summary>
public sealed record Outage(string StationName, string Sign, string Headline, string Explanation, string Reason)
{
    /// <summary>The signs hung on the tower; a station always gets the same one.</summary>
    public static readonly IReadOnlyList<string> Signs = ["OUT TO LUNCH", "GONE FISHING", "MISSING IN ACTION", "BACK IN 5 MINUTES"];

    public static Outage For(Station station, string reason) => For(station.Name, station.Uuid, reason);

    public static Outage For(string stationName, string key, string reason)
    {
        reason = reason.Trim();
        var (headline, explanation) = Describe(reason);
        return new Outage(stationName, Signs[Pick(key, Signs.Count)], headline, explanation, reason);
    }

    private static (string Headline, string Explanation) Describe(string reason)
    {
        bool Has(string text) => reason.Contains(text, StringComparison.OrdinalIgnoreCase);

        if (Has("sent no audio") || Has("went quiet") || Has("stopped sending"))
            return ("The lights are on, but nobody's talking.",
                "The station picked up, but no sound came through. It may be overloaded, between programmes, or not streaming to your part of the world.");
        if (Has("didn't answer") || Has("Can't connect"))
            return ("Nobody's home.", "The station's server didn't pick up. It may be down for a while, or gone for good.");
        if (Has("server said 403") || Has("server said 451") || Has("403 Forbidden"))
            return ("The door's shut.", "The station's server turned us away. Some stations only stream to listeners in their own country.");
        if (Has("server said 404") || Has("server said 410") || Has("404 Not Found"))
            return ("Moved out, no forwarding address.", "The stream isn't at its listed address any more.");
        if (Has("server said 5"))
            return ("Closed for repairs.", "The station's server is having trouble of its own. It's worth another try later.");
        if (Has("web page"))
            return ("That's a shop window, not a radio.", "The station's address leads to a web page rather than a stream.");
        if (Has("connection was lost"))
            return ("Gone missing mid-sentence.", "The station was playing, then the connection dropped and wouldn't come back.");
        return ("Missing in action.", "The station couldn't be played.");
    }

    /// <summary>A steady choice from the station's id (string.GetHashCode changes from run to run).</summary>
    private static int Pick(string key, int count)
    {
        var hash = 0u;
        foreach (var c in key) hash = hash * 31 + c;
        return (int)(hash % (uint)count);
    }
}
