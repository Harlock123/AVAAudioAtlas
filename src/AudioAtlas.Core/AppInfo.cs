using System.Reflection;

namespace AudioAtlas.Core;

/// <summary>The name and version the app gives servers (Radio Browser, stations) in its User-Agent.</summary>
public static class AppInfo
{
    public const string Name = "AVAAudioAtlas";

    /// <summary>"0.1.0", from the app's Version (the entry assembly; this library's when there is none).</summary>
    public static string Version { get; } =
        (Assembly.GetEntryAssembly()?.GetName().Name == Name ? Assembly.GetEntryAssembly() : typeof(AppInfo).Assembly)!
        .GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    public static string UserAgent => $"{Name}/{Version}";
}
