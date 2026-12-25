using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AudioAtlas.App;
using AudioAtlas.App.Controls;
using AudioAtlas.App.Services;
using AudioAtlas.App.ViewModels;
using AudioAtlas.App.Views;
using AudioAtlas.Audio;
using AudioAtlas.Core;

namespace AudioAtlas.Tests;

/// <summary>
/// The real window on Avalonia's headless platform, drawn with Skia, against the saved Radio Browser
/// snapshot (one test: the UI thread is the thread that set Avalonia up). With MANUAL_SHOTS=folder
/// (docs/manual/build.sh sets it) it also saves the user guide's and README's pictures. Nothing plays
/// aloud: <see cref="ShotPlayer"/> stands in for the sound output, with a made-up song title.
/// </summary>
public sealed class WindowTests
{
    [Fact]
    public void TheWindowWorks()
    {
        var shots = Environment.GetEnvironmentVariable("MANUAL_SHOTS") is { Length: > 0 } d ? d : null;
        if (shots is not null) Directory.CreateDirectory(shots);
        var temp = Directory.CreateTempSubdirectory("atlas-window-").FullName;

        AppBuilder.Configure<App.App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .SetupWithoutStarting();

        var theme = new ThemeService(Application.Current!)
        {
            ReadOmarchyTheme = () => File.ReadAllText(Path.Combine(FakeRadioBrowser.Fixtures, "omarchy-tokyo-night.toml")),
            SystemPrefersDark = () => true,
        };
        theme.Changed += App.App.ApplyAtlasColors;
        theme.Start(BuiltInThemes.System);
        var player = new ShotPlayer();
        var fake = new FakeRadioBrowser();
        var browser = new RadioBrowser(new HttpClient(fake), ["de1.test"]);
        var settings = new AtlasSettings { Volume = 0.72 };
        var unreachable = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(); // addresses that "don't answer"
        List<string> outputNames = ["OpenAL Soft on Built-in Audio Analog Stereo", "OpenAL Soft on HDMI / DisplayPort 1"];
        var vm = new MainViewModel(player, settings, Path.Combine(temp, "settings.json"), browser,
            new StationCache(Path.Combine(temp, "cache")), new Favicons(Path.Combine(temp, "logos"), new HttpClient(new NoLogos())),
            createPlayer: name => new ShotPlayer { CanReopen = true, OutputDevice = name }, listOutputs: () => outputNames,
            openStream: url => unreachable.ContainsKey(url) ? throw new IOException("The station didn't answer.") : new Silence())
        {
            ReconnectStep = TimeSpan.FromMilliseconds(20),
        };
        vm.ThemeChosen += theme.Use;
        var w = new MainWindow { DataContext = vm, ThemeSource = theme, Width = 1180, Height = 760 };
        w.Show();
        var globe = w.FindControl<GlobeControl>("Globe")!;
        try
        {
            // The world fills in: the first 500, then pages of more.
            var load = vm.LoadWorldAsync();
            Until(() => load.IsCompleted);
            Assert.True(load.IsCompletedSuccessfully);
            Assert.InRange(vm.GlobeStations.Count, 1500, Catalog.MaximumSignals);
            Assert.NotEmpty(vm.Rows);
            Assert.Contains(fake.Requests, r => r.Query.Contains("offset=1500"));
            globe.SetView(30, -40, 1);
            Shot(w, shots, "atlas");

            // A country clicked: its stations, outlined, the globe turned to it.
            vm.CountryActivated("US", "United States of America");
            Until(() => vm.ListStatus.Length == 0 && vm.Rows.Count == 150);
            Assert.All(vm.Rows, r => Assert.Equal("US", r.Station.CountryCode));
            Assert.Equal("US", vm.ActiveCountry);
            Animate();
            Shot(w, shots, "country");

            // Playing one: the player panel, the station ringed on the globe.
            var kexp = vm.Rows.First(r => r.Name == "KEXP");
            vm.SelectedRow = kexp;
            vm.PlayRowCommand.Execute(kexp);
            Until(() => player.State == PlaybackState.Playing);
            player.StreamTitle = "Harbour Lights - Night Drive";
            Until(() => vm.TrackLine.Length > 0, 3);
            Assert.Equal("KEXP", vm.Playing?.Name);
            Assert.Equal("Harbour Lights — Night Drive", vm.TrackLine);
            Assert.Contains("Live", vm.PlayerStatus);
            Assert.Equal(kexp.Station.Uuid, settings.Recent[0].Uuid);
            Assert.Contains(fake.Requests, r => r.AbsolutePath == "/json/url/" + kexp.Station.Uuid);
            Animate();
            Shot(w, shots, "playing");

            // Zoomed in on Europe: the detailed map, and a station's name beside its signal.
            vm.ClearFilters();
            Settle();
            globe.SetView(50, 10, 3.4);
            Settle();
            var european = vm.GlobeStations.Where(s => s.CountryCode == "DE" && !s.EstimatedLocation).OrderByDescending(s => s.Clicks).First();
            globe.ShowTip(european);
            Shot(w, shots, "zoom");
            globe.ShowTip(null);

            // A station without a position, placed in the state it names, drawn as a ring.
            var placed = vm.GlobeStations.First(s => s.EstimatedArea == "Florida");
            Assert.Equal("Approximate location · Florida", placed.LocationNote);
            globe.SetView(placed.Latitude!.Value, placed.Longitude!.Value, 3.2);
            Settle();
            globe.ShowTip(placed);
            Shot(w, shots, "estimated");
            globe.ShowTip(null);

            // A search: the instant matches, then Radio Browser's.
            vm.Query = "jazz";
            Until(() => vm.ListStatus.Length == 0 && vm.Rows.Count > 80);
            Assert.All(vm.Rows.Take(20), r => Assert.Contains("jazz", r.Station.Name + r.Station.Tags, StringComparison.OrdinalIgnoreCase));
            globe.SetView(30, -40, 1);
            Shot(w, shots, "search");

            // Favourites and history.
            foreach (var row in vm.Rows.Take(5)) vm.ToggleFavoriteCommand.Execute(row);
            Assert.Equal(5, settings.Favorites.Count);
            Assert.True(vm.Rows[0].IsFavorite);
            Shot(w, shots, "favorite-stars");
            vm.ShowListCommand.Execute(ListMode.Favorites);
            Assert.Equal(5, vm.Rows.Count);
            Shot(w, shots, "favorites");
            vm.ShowListCommand.Execute(ListMode.Recent);
            Assert.Equal("KEXP", vm.Rows[0].Name);
            Shot(w, shots, "recent");

            // Next and previous move through the list it was played from.
            vm.ShowListCommand.Execute(ListMode.World);
            vm.ClearFilters();
            vm.Play(vm.Rows[3].Station, vm.Rows.Select(r => r.Station).ToList());
            var third = vm.Playing!.Uuid;
            vm.NextCommand.Execute(null);
            Until(() => vm.Playing!.Uuid == vm.Rows[4].Station.Uuid);
            vm.PreviousCommand.Execute(null);
            Until(() => vm.Playing!.Uuid == third);

            // Volume, mute, and another output.
            vm.VolumeUpCommand.Execute(null);
            Assert.Equal(0.77, settings.Volume, 3);
            vm.ToggleMuteCommand.Execute(null);
            Assert.Equal(0, vm.Player.Volume);
            vm.ToggleMuteCommand.Execute(null);
            var outputs = vm.Outputs();
            Assert.Equal(["System default", "Built-in Audio Analog Stereo", "HDMI / DisplayPort 1"], outputs.Select(o => o.Label));
            vm.ChooseOutput(outputs[2].Device);
            Assert.Equal("OpenAL Soft on HDMI / DisplayPort 1", settings.OutputDevice);
            Assert.NotSame(player, vm.Player);
            Until(() => vm.Player.State == PlaybackState.Playing); // the station picked up again there
            // A player that can move its sound (OpenAL Soft's reopen) keeps playing, with no reconnect.
            var moving = vm.Player;
            vm.ChooseOutput(outputs[1].Device);
            Assert.Equal("OpenAL Soft on Built-in Audio Analog Stereo", settings.OutputDevice);
            Assert.Same(moving, vm.Player);
            Assert.Equal("OpenAL Soft on Built-in Audio Analog Stereo", vm.Player.OutputDevice);
            Assert.Equal(PlaybackState.Playing, vm.Player.State);
            // The button says where the sound goes, and its menu lists the choices with that one ticked.
            var outputButton = w.FindControl<Button>("OutputButton")!;
            string? ButtonText() => outputButton.GetVisualDescendants().OfType<TextBlock>().Single().Text;
            Settle();
            Assert.Equal("Output: Built-in Audio Analog Stereo", ButtonText());
            if (vm.CanChooseOutput)
            {
                outputButton.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Settle();
                var items = w.GetVisualDescendants().OfType<MenuItem>().ToList();
                Assert.Equal(["AUDIO OUTPUT", "System default", "Built-in Audio Analog Stereo", "HDMI / DisplayPort 1"], items.Select(i => i.Header as string));
                Assert.Equal([false, false, true, false], items.Select(i => i.Icon is not null));
                Shot(w, shots, "output-menu");
                w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                Settle();
                Assert.Empty(w.GetVisualDescendants().OfType<MenuItem>());
            }
            // It's unplugged, and the player moved to the default: the button says so, and the choice is kept for when it's back.
            var builtIn = outputNames[0];
            outputNames.RemoveAt(0);
            ((ShotPlayer)moving).OutputDevice = null;
            Until(() => ButtonText() == "Output: Default");
            Assert.Equal(builtIn, settings.OutputDevice);
            Assert.Equal([new("System default", true, true), new("HDMI / DisplayPort 1", false, true), new("Built-in Audio Analog Stereo (not connected)", false, false)],
                vm.Outputs().Select(o => new ValueTuple<string, bool, bool>(o.Label, o.IsCurrent, o.IsConnected)));
            outputNames.Insert(0, builtIn);
            vm.ChooseOutput(builtIn);
            Assert.Same(moving, vm.Player);
            Assert.Equal(builtIn, vm.Player.OutputDevice);
            vm.ChooseOutput(null);
            Assert.Same(moving, vm.Player);
            Assert.Null(settings.OutputDevice);
            // The button is there everywhere but macOS, where System Settings chooses.
            Assert.Equal(!OperatingSystem.IsMacOS(), vm.CanChooseOutput);
            Assert.Equal(vm.CanChooseOutput, w.FindControl<Button>("OutputButton")!.IsVisible);

            // The controls page, then the themes.
            vm.HelpVisible = true;
            Shot(w, shots, "help");
            vm.HelpVisible = false;

            // A stale resolved address: the station's own published one plays instead.
            var stale = vm.GlobeStations.First(s => s.PublishedUrl.Length > 0);
            unreachable[stale.Url] = true;
            vm.Play(stale, [stale]);
            Until(() => vm.Player.State == PlaybackState.Playing && vm.Player.CurrentPath == stale.PublishedUrl);
            Assert.False(vm.OutageVisible);

            // A station that won't play at all: its retries, then the "out to lunch" card, which has the keyboard.
            var dead = vm.GlobeStations.First(s => s.PublishedUrl.Length == 0 && s.Name.Length is > 6 and < 24 && s.CountryCode == "US");
            unreachable[dead.Url] = true;
            vm.Play(dead, [dead]);
            Until(() => vm.OutageVisible);
            Assert.Equal(dead.Name, vm.Outage!.StationName);
            Assert.Equal("Nobody's home.", vm.Outage.Headline);
            Assert.Contains(vm.Outage.Sign, Outage.Signs);
            Assert.Contains("didn't answer", vm.PlayerStatus);
            Settle();
            Assert.True(w.FindControl<Button>("OutageRetry")!.IsFocused);
            Shot(w, shots, "outage");
            // Escape closes it; the reason stays in the player's status line.
            w.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Settle();
            Assert.False(vm.OutageVisible);
            Assert.Contains("didn't answer", vm.PlayerStatus);
            // Back on the air: Try again plays it.
            unreachable.TryRemove(dead.Url, out _);
            vm.RetryOutageCommand.Execute(null);
            Until(() => vm.Player.State == PlaybackState.Playing && vm.Player.CurrentPath == dead.Url);
            Assert.False(vm.OutageVisible);

            vm.Play(kexp.Station, [kexp.Station]);
            Until(() => vm.Player.State == PlaybackState.Playing);
            ((ShotPlayer)vm.Player).StreamTitle = "Harbour Lights - Night Drive";
            globe.SetView(40, -100, 1.1);
            foreach (var name in new[] { "Catppuccin Latte", "Nord", "Gruvbox Light", "Dracula", "Solarized Dark", "Tokyo Night", "High Contrast Dark", "Sepia", "Light", "Monokai", "One Dark", "High Contrast Light" })
            {
                vm.Theme = name;
                Settle();
                Shot(w, shots, "theme-" + name.ToLowerInvariant().Replace(' ', '-'));
            }
            vm.Theme = BuiltInThemes.System;
            Settle();

            // The theme picker: System first (with what it means here), then the sixteen; choosing one
            // tries it on the whole app, Cancel puts the old one back.
            var picker = new ThemeDialog(theme, vm.Theme);
            picker.Show(w);
            Settle();
            Assert.Equal(17, picker.Options.Count);
            Assert.Equal(BuiltInThemes.System, picker.Options[0].Choice);
            Assert.Equal("Your Omarchy theme, followed when you switch it", picker.Options[0].Note);
            picker.Selected = picker.Options.First(o => o.Choice == "Dracula");
            Settle();
            Assert.Equal("Dracula", theme.Choice);
            Shot(picker, shots, "theme-picker");
            picker.Close();
            Settle();
            Assert.Equal(BuiltInThemes.System, theme.Choice);

            // Any shape of window: a tile as narrow as a Hyprland half-screen stacks the list under the
            // globe; a middling one keeps them side by side with a narrower list; nothing runs off the edge.
            foreach (var (width, height, arrangement, name) in new[]
                     {
                         (637.0, 769.0, MainWindow.Arrangement.Stacked, "narrow"),
                         (900.0, 640.0, MainWindow.Arrangement.SideBySide, "medium"),
                         (420.0, 700.0, MainWindow.Arrangement.Stacked, (string?)null),
                         (1180.0, 760.0, MainWindow.Arrangement.SideBySide, null),
                     })
            {
                w.Width = width;
                w.Height = height;
                Settle();
                Assert.Equal(arrangement, w.CurrentArrangement);
                var side = w.FindControl<Grid>("Side")!;
                var corner = outputButton.TranslatePoint(new Point(outputButton.Bounds.Width, outputButton.Bounds.Height), w)!.Value;
                Assert.True(corner.X <= width + 0.5 && corner.Y <= height + 0.5, $"{width}x{height}: the output button ends at {corner}");
                Assert.True(side.Bounds.Width >= 280, $"{width}x{height}: the list is only {side.Bounds.Width} wide");
                if (name is not null) Shot(w, shots, name);
            }
        }
        finally
        {
            w.Close();
            vm.Dispose();
        }
    }

    private static void Settle(int times = 30)
    {
        for (var i = 0; i < times; i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }

    private static void Until(Func<bool> done, double seconds = 20)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!done() && DateTime.UtcNow < until) Settle(1);
        Assert.True(done());
    }

    /// <summary>Lets the globe's glide finish (it moves on render frames).</summary>
    private static void Animate()
    {
        var until = DateTime.UtcNow.AddSeconds(0.8);
        while (DateTime.UtcNow < until)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Settle(1);
            Thread.Sleep(10);
        }
    }

    private static void Shot(TopLevel w, string? dir, string name)
    {
        Settle();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Settle(5);
        var frame = w.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (dir is not null) frame.Save(Path.Combine(dir, name + ".png"), new global::Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    /// <summary>No station logos in the pictures (they're the stations' own artwork).</summary>
    private sealed class NoLogos : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    /// <summary>What the stand-in "opens" for a station: nothing at all.</summary>
    private sealed class Silence : IAudioDecoder
    {
        public int Channels => 2;
        public int SampleRate => 44100;
        public long? TotalFrames => null;
        public int Read(Span<float> buffer) { buffer.Clear(); return buffer.Length; }
        public void Seek(long frame) { }
        public void Dispose() { }
    }

    /// <summary>Plays nothing aloud: takes the decoder it's given (none is opened here) and reports a live stream.</summary>
    private sealed class ShotPlayer : IPlayer
    {
        public bool IsAvailable => true;
        public string? Problem => null;
        public PlaybackState State { get; private set; }
        public string? CurrentPath { get; private set; }
        public TimeSpan Position => TimeSpan.Zero;
        public TimeSpan? Duration => null;
        public int SampleRate => 44100;
        public int Channels => 2;
        public float Volume { get; set; }
        public bool Mono { get; set; }
        public double Speed { get; set; } = 1;
        public Equalizer Equalizer { get; } = new();
        public bool IsLive => true;
        public bool IsBuffering => false;
        public string? StreamTitle { get; set; }
        public string? StationName => null;
        public int? BitRateKbps => 128;
        public string? LastError => null;
        public void Play(string path) { CurrentPath = path; State = PlaybackState.Playing; }
        public void Play(IAudioDecoder decoder, string path) { decoder.Dispose(); Play(path); }
        public void Pause() => State = PlaybackState.Paused;
        public void Resume() => State = PlaybackState.Playing;
        public void Stop() { State = PlaybackState.Stopped; StreamTitle = null; }
        public void Seek(TimeSpan position) { }
        public int ReadVisualizerSamples(Span<float> destination) { destination.Clear(); return 0; }
#pragma warning disable CS0067 // nothing ends or changes title in a picture
        public event Action<string>? StreamTitleChanged;
        public event Action? TrackEnded;
#pragma warning restore CS0067
        public void Dispose() { }

        /// <summary>True to move outputs in place, as OpenAlPlayer does with OpenAL Soft's reopen.</summary>
        public bool CanReopen { get; init; }
        public string? OutputDevice { get; set; }
        public bool SetOutputDevice(string? name)
        {
            if (!CanReopen) return false;
            OutputDevice = name;
            return true;
        }
    }
}
