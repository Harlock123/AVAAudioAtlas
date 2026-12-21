using System.Runtime.InteropServices;
using Avalonia;
using AudioAtlas.Core;

namespace AudioAtlas.App;

internal static class Program
{
    /// <summary>"0.4.0", from the project's Version.</summary>
    public static string Version => typeof(Program).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    [STAThread]
    public static int Main(string[] args)
    {
        // Linux: put the atlas in the app launcher, with its icon (or take it out).
        if (DesktopEntry.IsCommand(args)) return DesktopCommand(args[0].ToLowerInvariant());
        // The build's check that a packed program starts (the macOS one is run on the Mac runner).
        if (args is ["--version" or "-v"])
        {
            if (OperatingSystem.IsWindows()) AttachConsole(-1);
            Console.WriteLine($"AVAAudioAtlas {Version}");
            // Loads the packed-in decoder, so the build's check covers it too.
            Console.WriteLine(AudioAtlas.Audio.LibAv.Version is { } ffmpeg ? $"Built-in FFmpeg {ffmpeg}" : "Built-in FFmpeg: missing");
            return 0;
        }

        // Why a station wouldn't play and the like: ~/.cache/AVAAudioAtlas/AVAAudioAtlas.log.
        using var log = LogFile.Start(AtlasPaths.CacheFolder);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static int DesktopCommand(string command)
    {
        if (OperatingSystem.IsWindows()) AttachConsole(-1); // a GUI program: borrow the console it was started from
        if (!OperatingSystem.IsLinux())
        {
            Console.Error.WriteLine($"{command} is for Linux desktops; on Windows and macOS the app has its icon already.");
            return 2;
        }
        var dataHome = DesktopEntry.DataHome(Environment.GetEnvironmentVariable("XDG_DATA_HOME"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        try
        {
            if (command == DesktopEntry.UninstallCommand)
            {
                var removed = DesktopEntry.Uninstall(dataHome);
                Console.WriteLine(removed.Count == 0 ? "There was no desktop entry to remove." : "Removed " + string.Join(" and ", removed) + ".");
                return 0;
            }
            if (Environment.ProcessPath is not { } executable)
            {
                Console.Error.WriteLine("Can't tell where this program is, so there's nothing to point the entry at.");
                return 1;
            }
            using var png = typeof(Program).Assembly.GetManifestResourceStream("AppIcon.png")!;
            using var bytes = new MemoryStream();
            png.CopyTo(bytes);
            var written = DesktopEntry.Install(dataHome, executable, bytes.ToArray());
            Console.WriteLine($"AVAAudioAtlas is in the app launcher now ({written[0]}), with its icon. If you move the program, run install-desktop again.");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't {(command == DesktopEntry.UninstallCommand ? "remove" : "write")} the desktop entry: {ex.Message}");
            return 1;
        }
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int processId);
}
