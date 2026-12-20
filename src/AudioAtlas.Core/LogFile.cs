using System.Diagnostics;
using System.Globalization;

namespace AudioAtlas.Core;

/// <summary>
/// The app's log (<c>AVAAudioAtlas.log</c> in <see cref="AtlasPaths.CacheFolder"/>): everything written with
/// <see cref="Trace"/>, such as why a station couldn't be opened and ffmpeg's own error lines, each with the time.
/// One earlier log is kept as <c>.old</c> once it passes <see cref="MaximumBytes"/>. Logging never stops the app.
/// </summary>
public sealed class LogFile : TraceListener
{
    public const long MaximumBytes = 1 << 20;
    public const string FileName = AppInfo.Name + ".log";

    private readonly StreamWriter _writer;
    private bool _lineStarted;

    private LogFile(StreamWriter writer) => _writer = writer;

    /// <summary>Starts logging to the folder; null (and no log) when it can't be written.</summary>
    public static LogFile? Start(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, FileName);
            if (File.Exists(path) && new FileInfo(path).Length > MaximumBytes) File.Move(path, path + ".old", overwrite: true);
            var writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
            var log = new LogFile(writer);
            Trace.Listeners.Add(log);
            log.WriteLine($"{AppInfo.Name} {AppInfo.Version} started");
            return log;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public override void Write(string? message)
    {
        if (message is null) return;
        lock (_writer)
        {
            try
            {
                if (!_lineStarted) _writer.Write(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ", CultureInfo.InvariantCulture));
                _writer.Write(message);
                _lineStarted = !message.EndsWith('\n');
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        }
    }

    public override void WriteLine(string? message) => Write((message ?? "") + Environment.NewLine);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Trace.Listeners.Remove(this);
            lock (_writer) _writer.Dispose();
        }
        base.Dispose(disposing);
    }
}
