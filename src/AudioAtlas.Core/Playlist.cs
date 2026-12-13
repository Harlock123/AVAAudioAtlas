namespace AudioAtlas.Core;

/// <summary>
/// The audio file types the player can open. (AVAOmarchyAMP's Playlist also keeps its playlist; a
/// radio only needs to know what counts as an audio file when a station turns out to be one.)
/// </summary>
public static class Playlist
{
    /// <summary>File extensions the player can open (lower case, with the dot).</summary>
    public static readonly IReadOnlySet<string> SupportedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".ogg", ".oga", ".wav", ".flac", ".m4a", ".aac", ".opus", ".wma", ".aiff", ".aif",
    };

    public static bool IsSupported(string path) => SupportedExtensions.Contains(System.IO.Path.GetExtension(path));
}
