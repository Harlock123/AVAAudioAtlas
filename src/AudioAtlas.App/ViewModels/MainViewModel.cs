using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AudioAtlas.Audio;
using AudioAtlas.Core;

namespace AudioAtlas.App.ViewModels;

/// <summary>Which list the right-hand panel shows.</summary>
public enum ListMode { World, Favorites, Recent }

/// <summary>
/// The whole app's state: the stations on the globe, the list beside it (the world, a country, a
/// search, favourites or history), and the player. Network work runs off the UI thread; anything that
/// changes what's shown comes back to it. Playback opens stations the way AVAOmarchyAMP does
/// (<see cref="AudioDecoders"/> on a worker, then <see cref="IPlayer.Play(IAudioDecoder, string)"/>),
/// with the same three reconnects when a stream drops.
/// </summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private const int MaxReconnects = 3;
    private const int ListLimit = 1000;

    private readonly AtlasSettings _settings;
    private readonly string _settingsPath;
    private readonly RadioBrowser _browser;
    private readonly StationCache _cache;
    private readonly Favicons _favicons;
    private readonly Func<string?, IPlayer> _createPlayer;
    private readonly Func<IReadOnlyList<string>> _listOutputs;
    private readonly Func<string, IAudioDecoder> _openStream;
    private int _saveRequest;
    private int _searchRequest;
    private IPlayer _player;

    private List<Station> _world = [];
    /// <summary>Stations met this session (countries browsed, searches, random picks): kept on the globe ahead of the world's.</summary>
    private readonly List<Station> _session = [];
    private List<Station> _shown = [];
    private List<Station> _queue = [];
    private int _generation;
    private int _reconnects;
    private bool _connecting;
    private string? _error;
    private CancellationTokenSource? _listCts;
    private bool _suppressSearch;
    private readonly CancellationTokenSource _lifetime = new();

    public MainViewModel(IPlayer player, AtlasSettings settings, string? settingsPath = null, RadioBrowser? browser = null,
        StationCache? cache = null, Favicons? favicons = null, Func<string?, IPlayer>? createPlayer = null, Func<IReadOnlyList<string>>? listOutputs = null,
        Func<string, IAudioDecoder>? openStream = null)
    {
        _player = player;
        _settings = settings;
        _settingsPath = settingsPath ?? AtlasSettings.DefaultPath;
        _browser = browser ?? new RadioBrowser(RadioBrowser.CreateClient());
        _cache = cache ?? StationCache.Default;
        _favicons = favicons ?? Favicons.Default;
        _createPlayer = createPlayer ?? (_ => new NullPlayer("No audio output."));
        _listOutputs = listOutputs ?? (() => []);
        _openStream = openStream ?? AudioDecoders.Open;
        Volume = Math.Round(settings.Volume * 100);
        IsMuted = settings.Muted;
        _saveRequest++; // loading the settings isn't a change to save
        TickLoop();
        ApplyVolume();
        Attach(_player);
        _shownOutput = _player.OutputDevice;
        if (settings.LoadProblem is { } problem) ListStatus = problem;
        if (!player.IsAvailable) PlayerStatus = player.Problem ?? "No sound output.";
    }

    // ---- What's shown ------------------------------------------------------------------------

    public ObservableCollection<StationRow> Rows { get; } = [];

    [ObservableProperty] public partial StationRow? SelectedRow { get; set; }
    [ObservableProperty] public partial ListMode Mode { get; set; }
    [ObservableProperty] public partial string Query { get; set; } = "";
    /// <summary>Loading, failures and empty lists, shown above (or instead of) the rows.</summary>
    [ObservableProperty] public partial string ListStatus { get; set; } = "";
    [ObservableProperty] public partial bool ListStatusIsError { get; set; }
    [ObservableProperty] public partial bool IsLoading { get; set; }

    /// <summary>Every signal on the globe.</summary>
    [ObservableProperty] public partial IReadOnlyList<Station> GlobeStations { get; set; } = [];
    /// <summary>The country being browsed (outlined on the globe), or null.</summary>
    [ObservableProperty] public partial string? ActiveCountry { get; set; }
    [ObservableProperty] public partial string ActiveCountryName { get; set; } = "";
    [ObservableProperty] public partial string MapHint { get; set; } = "Drag to turn · scroll to zoom · click a signal or a country";
    [ObservableProperty] public partial string SignalCount { get; set; } = "";

    public bool IsWorld => Mode == ListMode.World;
    public bool IsFavorites => Mode == ListMode.Favorites;
    public bool IsRecent => Mode == ListMode.Recent;

    /// <summary>Asks the globe to turn to a place (latitude, longitude).</summary>
    public event Action<double, double>? FocusRequested;

    // ---- The player --------------------------------------------------------------------------

    [ObservableProperty] public partial Station? Playing { get; set; }
    [ObservableProperty] public partial string TrackLine { get; set; } = "";
    [ObservableProperty] public partial string PlayerStatus { get; set; } = "Pick a signal on the globe, a country, or a station in the list";
    [ObservableProperty] public partial bool PlayerStatusIsError { get; set; }
    [ObservableProperty] public partial bool IsPlaying { get; set; }
    [ObservableProperty] public partial bool IsPlayingFavorite { get; set; }
    [ObservableProperty] public partial Bitmap? Logo { get; set; }
    /// <summary>0 to 100.</summary>
    [ObservableProperty] public partial double Volume { get; set; }
    [ObservableProperty] public partial bool IsMuted { get; set; }
    [ObservableProperty] public partial bool HelpVisible { get; set; }
    /// <summary>The "out to lunch" card: set when a station can't be played after its retries, cleared by any next step.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(OutageVisible))] public partial Outage? Outage { get; set; }
    public bool OutageVisible => Outage is not null;

    /// <summary>The wait before the first reconnect; each later one waits one step longer (2 s, 4 s, 6 s).</summary>
    public TimeSpan ReconnectStep { get; init; } = TimeSpan.FromSeconds(2);

    public string PlayingName => Playing?.Name ?? "Nothing playing";
    public bool HasPlaying => Playing is not null;
    public string VolumeText => IsMuted ? "Muted" : $"{Volume:0}%";

    /// <summary>The globe's ringed station: the one playing, else the one picked in the list.</summary>
    public string? GlobeSelectedUuid => Playing?.Uuid ?? SelectedRow?.Station.Uuid;

    /// <summary>The theme chosen (for the window, which owns the theme service).</summary>
    public string Theme
    {
        get => _settings.Theme;
        set
        {
            if (_settings.Theme == value) return;
            _settings.Theme = value;
            OnPropertyChanged();
            ThemeChosen?.Invoke(value);
            RequestSave();
        }
    }

    public event Action<string>? ThemeChosen;

    public IPlayer Player => _player;

    /// <summary>The controls page (?), Radio Atlas's list with this app's additions.</summary>
    public static IReadOnlyList<HelpRow> HelpRows { get; } =
    [
        new("Drag or flick the globe", "Turn it; a flick coasts and highlights a nearby station"),
        new("Wheel, or the + / − buttons", "Zoom in and out"),
        new("Click a signal", "Play that station"),
        new("Click a country", "Browse its stations"),
        new("/", "Search stations, countries and tags"),
        new("Up / Down", "Move through the stations"),
        new("Enter, or click a station", "Play it"),
        new("Space", "Play or pause"),
        new("R", "Tune a random station"),
        new("F", "Favourite the chosen station"),
        new("+ / −", "Raise or lower the volume"),
        new("M", "Mute or unmute"),
        new("T", "Next theme"),
        new("Output button", "Choose the audio output"),
        new("Click the track title", "Copy it"),
        new("Tab / Shift+Tab", "Move between controls, including World / Favorites / Recent"),
        new("?", "Show or hide this page"),
        new("Escape", "Close this page, clear the search, or go back to the whole world"),
    ];

    // ---- Starting up -------------------------------------------------------------------------

    /// <summary>
    /// Fills the globe: the saved world list at once, then a fresh one, then more of the world's
    /// stations a page at a time (Radio Atlas's "progressively adds thousands of stations").
    /// </summary>
    public async Task LoadWorldAsync()
    {
        var ct = _lifetime.Token;
        var cached = _cache.Read("world");
        if (cached is { } c)
        {
            _world = c.Stations;
            RefreshGlobe();
            if (Mode == ListMode.World && Query.Length == 0 && ActiveCountry is null) ShowWorld();
        }
        else
        {
            IsLoading = true;
            ListStatus = "LOADING STATIONS";
        }

        if (cached is { } fresh && fresh.Age < StationCache.FreshFor && fresh.Stations.Count >= Catalog.MaximumSignals / 2) return;

        try
        {
            var first = await _browser.WorldAsync(ct);
            _world = Catalog.Combine([first, _world], Catalog.MaximumSignals, replaceDuplicates: false);
            RefreshGlobe();
            if (Mode == ListMode.World && Query.Length == 0 && ActiveCountry is null) ShowWorld();
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException)
        {
            if (_world.Count == 0) SetListStatus($"Radio Browser is unavailable ({ex.Message}). Favourites and history still play.", error: true);
            IsLoading = false;
            return;
        }
        catch (OperationCanceledException) { return; }
        IsLoading = false;

        // More of the world, most-listened first; stop after three pages that add nothing.
        var empty = 0;
        for (var offset = 0; _world.Count < Catalog.MaximumSignals && empty < 3 && offset < 10 * RadioBrowser.WorldPage; offset += RadioBrowser.WorldPage)
        {
            try
            {
                var page = await _browser.WorldPageAsync(offset, ct);
                var before = _world.Count;
                _world = Catalog.Combine([_world, page], Catalog.MaximumSignals, replaceDuplicates: false);
                empty = _world.Count > before ? 0 : empty + 1;
                RefreshGlobe();
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException) { empty++; }
            catch (OperationCanceledException) { return; }
        }
        _cache.Write("world", _world);
        if (Mode == ListMode.World && Query.Length == 0 && ActiveCountry is null) ShowWorld();
    }

    private void RefreshGlobe()
    {
        var map = WorldMap.Detailed;
        // The list on show first, then stations met this session, then the world's: Radio Atlas's priority.
        GlobeStations = Catalog.OnTheMap([_shown, _session, _world], map);
        SignalCount = $"{GlobeStations.Count:N0} signals";
    }

    // ---- Lists -------------------------------------------------------------------------------

    private void Show(IEnumerable<Station> stations, string? status = null, bool error = false)
    {
        var placed = stations.Take(ListLimit).Select(s => Catalog.Place(s, WorldMap.Detailed) ?? s).ToList();
        var keep = SelectedRow?.Station.Uuid;
        _shown = placed;
        Rows.Clear();
        foreach (var s in placed)
            Rows.Add(new StationRow(s) { IsFavorite = _settings.IsFavorite(s.Uuid), IsPlaying = s.Uuid == Playing?.Uuid });
        // Keep the chosen station chosen when it's still listed.
        SelectedRow = keep is null ? null : Rows.FirstOrDefault(r => r.Station.Uuid == keep);
        SetListStatus(status ?? (placed.Count == 0 ? EmptyText() : ""), error);
        RefreshGlobe();
    }

    private string EmptyText() => Mode switch
    {
        ListMode.Favorites => "No favourites yet: press ☆ on a station (or F) to keep it here.",
        ListMode.Recent => "Stations you play are listed here.",
        _ when Query.Length > 0 => $"No stations match “{Query}”.",
        _ when ActiveCountry is not null => $"Radio Browser lists no stations for {ActiveCountryName}.",
        _ => IsLoading ? "LOADING STATIONS" : "No stations yet.",
    };

    private void SetListStatus(string text, bool error = false)
    {
        ListStatus = text;
        ListStatusIsError = error;
    }

    private void ShowWorld()
    {
        _listCts?.Cancel();
        Show(_world);
    }

    partial void OnModeChanged(ListMode value)
    {
        OnPropertyChanged(nameof(IsWorld));
        OnPropertyChanged(nameof(IsFavorites));
        OnPropertyChanged(nameof(IsRecent));
        _listCts?.Cancel();
        switch (value)
        {
            case ListMode.Favorites: Show(_settings.Favorites); break;
            case ListMode.Recent: Show(_settings.Recent); break;
            default:
                if (Query.Trim().Length > 0) RunSearch(Query);
                else if (ActiveCountry is { } code) _ = BrowseCountryAsync(code, ActiveCountryName, focus: false);
                else ShowWorld();
                break;
        }
    }

    [RelayCommand]
    private void ShowList(ListMode mode)
    {
        if (Mode == mode && mode == ListMode.World && (ActiveCountry is not null || Query.Length > 0))
        {
            ClearFilters(); // World again: back to the whole world
            return;
        }
        Mode = mode;
    }

    /// <summary>Back to the whole world: no search, no country.</summary>
    public void ClearFilters()
    {
        _suppressSearch = true;
        Query = "";
        _suppressSearch = false;
        SetCountry(null, "");
        if (Mode != ListMode.World) Mode = ListMode.World;
        else ShowWorld();
    }

    private void SetCountry(string? code, string name)
    {
        ActiveCountry = code;
        ActiveCountryName = name;
        MapHint = code is null
            ? "Drag to turn · scroll to zoom · click a signal or a country"
            : $"{name} · click another country to browse";
    }

    // ---- Searching ---------------------------------------------------------------------------

    partial void OnQueryChanged(string value)
    {
        if (_suppressSearch) return;
        if (Mode != ListMode.World)
        {
            _suppressSearch = true;
            Mode = ListMode.World;
            _suppressSearch = false;
        }
        RunSearch(value);
    }

    private void RunSearch(string value)
    {
        var request = ++_searchRequest;
        _listCts?.Cancel();
        var query = value.Trim();
        if (query.Length == 0)
        {
            _searchRequest++;
            SetCountry(null, "");
            ShowWorld();
            return;
        }
        // A country's name or code outlines it and turns the globe to it.
        if (CountryNames.Resolve(query) is { } code && WorldMap.Detailed.Find(code) is { } country)
        {
            SetCountry(country.Code, country.Name);
            if (WorldMap.Detailed.Centre(country.Code) is { } c) FocusRequested?.Invoke(c.Latitude, c.Longitude);
        }
        else SetCountry(null, "");
        // At once, from what's already loaded; Radio Browser's answer follows.
        var known = Catalog.Combine([_session, _world, _settings.Favorites, _settings.Recent], int.MaxValue, false);
        Show(Catalog.Search(known, query), "Searching Radio Browser…");
        // Radio Browser is asked once typing pauses.
        DelayThen(TimeSpan.FromMilliseconds(350), () => { if (request == _searchRequest) _ = SearchRemoteAsync(Query); });
    }

    /// <summary>Runs <paramref name="then"/> on the UI thread after a pause (unless the app is closing).</summary>
    private async void DelayThen(TimeSpan delay, Action then)
    {
        try { await Task.Delay(delay, _lifetime.Token); }
        catch (OperationCanceledException) { return; }
        then();
    }

    /// <summary>The player panel follows the player four times a second.</summary>
    private async void TickLoop()
    {
        while (!_lifetime.IsCancellationRequested)
        {
            try { await Task.Delay(250, _lifetime.Token); }
            catch (OperationCanceledException) { return; }
            UpdatePlayer();
        }
    }

    private async Task SearchRemoteAsync(string query)
    {
        query = query.Trim();
        if (query.Length == 0) return;
        _listCts?.Cancel();
        var cts = _listCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var local = _shown;
        try
        {
            var result = await _browser.SearchAsync(query, cts.Token);
            if (cts.IsCancellationRequested || Query.Trim() != query) return;
            Remember(result.Stations);
            Show(Catalog.Combine([result.Stations, local], ListLimit, false),
                result.Incomplete ? "Some of Radio Browser didn't answer: these are the matches it gave." : null, result.Incomplete);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException)
        {
            if (Query.Trim() == query) SetListStatus($"Radio Browser is unavailable: showing the matches already loaded. ({ex.Message})", error: true);
        }
    }

    // ---- Countries ---------------------------------------------------------------------------

    /// <summary>A country clicked on the globe: its stations, from the cache at once, then fresh.</summary>
    public void CountryActivated(string code, string name)
    {
        _suppressSearch = true;
        Query = "";
        if (Mode != ListMode.World) Mode = ListMode.World;
        _suppressSearch = false;
        _ = BrowseCountryAsync(code, name, focus: true);
    }

    private async Task BrowseCountryAsync(string code, string name, bool focus)
    {
        _listCts?.Cancel();
        var cts = _listCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        SetCountry(code, name);
        if (focus && WorldMap.Detailed.Centre(code) is { } c) FocusRequested?.Invoke(c.Latitude, c.Longitude);
        var cached = _cache.Read("country-" + code);
        var known = cached?.Stations ?? Catalog.ForCountry(Catalog.Combine([_session, _world], int.MaxValue, false), code);
        Show(known, cached is { Age: var age } && age < StationCache.FreshFor ? null : $"Loading {name}'s stations…");
        if (cached is { } fresh && fresh.Age < StationCache.FreshFor) { Remember(fresh.Stations); return; }
        try
        {
            var stations = await _browser.CountryAsync(code, cts.Token);
            if (cts.IsCancellationRequested || ActiveCountry != code) return;
            _cache.Write("country-" + code, stations);
            Remember(stations);
            Show(stations);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException)
        {
            if (ActiveCountry == code) SetListStatus($"Radio Browser is unavailable: {(known.Count > 0 ? "these are the stations saved earlier" : "try again later")}. ({ex.Message})", error: true);
        }
    }

    /// <summary>Keeps stations met this session on the globe (most recent first, within the limit).</summary>
    private void Remember(IEnumerable<Station> stations)
    {
        var list = Catalog.Combine([stations, _session], Catalog.MaximumSignals, false);
        _session.Clear();
        _session.AddRange(list);
    }

    // ---- Playing -----------------------------------------------------------------------------

    /// <summary>Plays a station, with the list it came from as the queue Next and Previous move through.</summary>
    public void Play(Station station, IReadOnlyList<Station>? from = null)
    {
        from ??= _shown.Any(s => s.Uuid == station.Uuid) ? _shown : [station];
        _queue = Catalog.Window(from, station.Uuid, 500);
        if (_queue.Count == 0) _queue = [station];
        _reconnects = 0;
        Start(station);
    }

    /// <summary>A signal clicked on the globe.</summary>
    public void StationActivated(Station station)
    {
        var from = _shown.Any(s => s.Uuid == station.Uuid) ? _shown : (IReadOnlyList<Station>)GlobeStations;
        SelectedRow = Rows.FirstOrDefault(r => r.Station.Uuid == station.Uuid) ?? SelectedRow;
        Play(station, from);
    }

    [RelayCommand]
    private void PlayRow(StationRow? row)
    {
        if ((row ?? SelectedRow) is { } r) Play(r.Station, _shown);
    }

    private void Start(Station station)
    {
        Playing = station;
        _error = null;
        _settings.Played(station);
        RequestSave();
        if (Mode == ListMode.Recent) Show(_settings.Recent);
        MarkRows();
        _ = _browser.CountClickAsync(station.Uuid);
        _ = LoadLogoAsync(station);
        // The globe turns to the station and outlines its country.
        if (station.CountryCode.Length == 2 && WorldMap.Detailed.Find(station.CountryCode) is { } country && Mode == ListMode.World && Query.Length == 0)
            SetCountry(country.Code, country.Name);
        if (Catalog.Place(station, WorldMap.Detailed) is { Latitude: { } lat, Longitude: { } lon }) FocusRequested?.Invoke(lat, lon);
        Open(station);
    }

    /// <summary>Opens the stream off the UI thread (a station can take seconds), then plays it, unless something else was chosen meanwhile.</summary>
    private async void Open(Station station)
    {
        var generation = ++_generation;
        _player.Stop();
        Outage = null;
        _connecting = true;
        IsPlaying = false;
        TrackLine = "";
        SetPlayerStatus(_reconnects > 0 ? $"Reconnecting ({_reconnects}/{MaxReconnects})…" : "Connecting…");
        IAudioDecoder? decoder = null;
        var url = station.Url;
        Exception? failure = null;
        // Radio Browser's resolved address first, then the one the station published (resolved ones go stale).
        foreach (var candidate in station.StreamUrls)
        {
            try
            {
                decoder = await Task.Run(() => _openStream(candidate));
                url = candidate;
                break;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (generation != _generation) return;
                Trace.WriteLine($"Could not open {candidate}: {ex}");
                failure ??= ex; // the first address's reason is the one to show
            }
        }
        if (decoder is null)
        {
            _connecting = false;
            if (failure is not YtDlpException && await TryReconnect(generation, station)) return;
            Fail(failure?.Message ?? "The station couldn't be opened.");
            return;
        }
        if (generation != _generation)
        {
            _ = Task.Run(decoder.Dispose); // too late: something else was chosen
            return;
        }
        _connecting = false;
        try
        {
            _player.Play(decoder, url);
        }
        catch (InvalidOperationException ex)
        {
            Fail(ex.Message);
            return;
        }
        IsPlaying = true;
        UpdatePlayer();
    }

    private async Task<bool> TryReconnect(int generation, Station station)
    {
        if (_reconnects >= MaxReconnects) return false;
        _reconnects++;
        SetPlayerStatus($"The stream dropped. Reconnecting ({_reconnects}/{MaxReconnects})…");
        await Task.Delay(ReconnectStep * _reconnects);
        if (generation != _generation || Playing?.Uuid != station.Uuid) return true; // moved on
        Open(station);
        return true;
    }

    /// <summary>The station stays chosen, with what went wrong: Play tries it again, Next picks another (Radio Atlas's rule).</summary>
    private void Fail(string message)
    {
        _error = message;
        IsPlaying = false;
        SetPlayerStatus($"Can't play: {message} Press play to retry, or next for another station.", error: true);
        if (Playing is { } station) Outage = Outage.For(station, message);
    }

    /// <summary>The card's Try again: the station from the start, with its retries back.</summary>
    [RelayCommand]
    private void RetryOutage()
    {
        Outage = null;
        if (Playing is not { } station || _connecting) return;
        _reconnects = 0;
        Open(station);
    }

    /// <summary>The card's Close (or Escape): the failure stays in the player panel's status line.</summary>
    [RelayCommand]
    private void DismissOutage() => Outage = null;

    private void SetPlayerStatus(string text, bool error = false)
    {
        PlayerStatus = text;
        PlayerStatusIsError = error;
    }

    [RelayCommand]
    private void TogglePlay()
    {
        switch (_player.State)
        {
            case PlaybackState.Playing:
                _player.Pause();
                IsPlaying = false;
                SetPlayerStatus("Paused");
                break;
            case PlaybackState.Paused:
                _player.Resume();
                IsPlaying = true;
                UpdatePlayer();
                break;
            default:
                if (_connecting) return;
                if (Playing is { } station) { _reconnects = 0; Open(station); }
                else if (SelectedRow is { } row) Play(row.Station, _shown);
                else _ = RandomAsync();
                break;
        }
    }

    [RelayCommand]
    private void Stop()
    {
        _generation++; // cancels a connect or reconnect in progress
        _connecting = false;
        Outage = null;
        _player.Stop();
        IsPlaying = false;
        TrackLine = "";
        if (Playing is not null) SetPlayerStatus("Stopped");
    }

    [RelayCommand]
    private void Next() => Step(+1);

    [RelayCommand]
    private void Previous() => Step(-1);

    private void Step(int direction)
    {
        if (_queue.Count == 0)
        {
            if (Rows.Count > 0) Play(Rows[0].Station, _shown);
            return;
        }
        var at = Playing is null ? -1 : _queue.FindIndex(s => s.Uuid == Playing.Uuid);
        var next = _queue[((at < 0 ? (direction > 0 ? -1 : 0) : at) + direction + _queue.Count) % _queue.Count];
        _reconnects = 0;
        SelectedRow = Rows.FirstOrDefault(r => r.Station.Uuid == next.Uuid) ?? SelectedRow;
        Start(next);
    }

    /// <summary>Tunes a random station, avoiding the ones played lately.</summary>
    [RelayCommand]
    private async Task RandomAsync()
    {
        SetPlayerStatus("Finding a station…");
        try
        {
            var recent = _settings.Recent.Take(30).Select(s => s.Uuid).ToHashSet();
            var stations = await _browser.RandomAsync(recent, WorldMap.Detailed, _lifetime.Token);
            if (stations.Count == 0) { SetPlayerStatus("Radio Browser had no station to offer. Try again.", error: true); return; }
            Remember(stations);
            RefreshGlobe();
            Play(stations[0], stations);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException)
        {
            // Offline: a random one from what's loaded.
            var known = _world.Count > 0 ? _world : _settings.Recent.Concat(_settings.Favorites).ToList();
            if (known.Count == 0) { SetPlayerStatus($"Radio Browser is unavailable: {ex.Message}", error: true); return; }
            Play(known[Random.Shared.Next(known.Count)], known);
        }
    }

    // ---- Favourites --------------------------------------------------------------------------

    [RelayCommand]
    private void ToggleFavorite(StationRow? row)
    {
        if ((row ?? SelectedRow)?.Station is { } station) Favorite(station);
    }

    [RelayCommand]
    private void ToggleFavoritePlaying()
    {
        if (Playing is { } station) Favorite(station);
    }

    private void Favorite(Station station)
    {
        try
        {
            _settings.ToggleFavorite(station);
        }
        catch (InvalidOperationException ex)
        {
            SetListStatus(ex.Message, error: true);
            return;
        }
        RequestSave();
        if (Mode == ListMode.Favorites) Show(_settings.Favorites);
        else MarkRows();
    }

    private void MarkRows()
    {
        foreach (var row in Rows)
        {
            row.IsFavorite = _settings.IsFavorite(row.Station.Uuid);
            row.IsPlaying = row.Station.Uuid == Playing?.Uuid;
        }
        IsPlayingFavorite = Playing is { } p && _settings.IsFavorite(p.Uuid);
    }

    // ---- Volume and output -------------------------------------------------------------------

    partial void OnVolumeChanged(double value)
    {
        _settings.Volume = Math.Clamp(value / 100, 0, 1);
        if (value > 0 && IsMuted) IsMuted = false;
        ApplyVolume();
        OnPropertyChanged(nameof(VolumeText));
        RequestSave();
    }

    partial void OnIsMutedChanged(bool value)
    {
        _settings.Muted = value;
        ApplyVolume();
        OnPropertyChanged(nameof(VolumeText));
        RequestSave();
    }

    private void ApplyVolume() => _player.Volume = IsMuted ? 0 : (float)Math.Clamp(Volume / 100, 0, 1);

    [RelayCommand]
    private void VolumeUp() => Volume = Math.Min(100, Volume + 5);

    [RelayCommand]
    private void VolumeDown() => Volume = Math.Max(0, Volume - 5);

    [RelayCommand]
    private void ToggleMute() => IsMuted = !IsMuted;

    /// <summary>The output button: "Output: Default", or the output the sound is going to now.</summary>
    public string OutputText => $"Output: {(_player.OutputDevice is { } d ? CleanDeviceName(d) : "Default")}";

    private string? _shownOutput;

    /// <summary>Renames the output button when the sound has moved: chosen here, or the picked output went and the default took over.</summary>
    private void RefreshOutput()
    {
        if (_shownOutput == _player.OutputDevice) return;
        _shownOutput = _player.OutputDevice;
        OnPropertyChanged(nameof(OutputText));
    }

    /// <summary>
    /// "System default" and every output OpenAL can play to, the one in use marked; then the remembered one, if it isn't there now.
    /// </summary>
    public IReadOnlyList<OutputChoice> Outputs()
    {
        var current = _player.OutputDevice;
        var saved = _settings.OutputDevice;
        var list = new List<OutputChoice> { new(null, "System default", current is null) };
        foreach (var device in _listOutputs())
            list.Add(new OutputChoice(device, CleanDeviceName(device), device == current));
        if (saved is not null && list.All(o => o.Device != saved)) list.Add(new OutputChoice(saved, CleanDeviceName(saved) + " (not connected)", false, IsConnected: false));
        return list;
    }

    /// <summary>OpenAL Soft prefixes names with its backend ("OpenAL Soft on ..."): the rest is what people know it by.</summary>
    public static string CleanDeviceName(string device) =>
        device.StartsWith("OpenAL Soft on ", StringComparison.Ordinal) ? device["OpenAL Soft on ".Length..] : device;

    /// <summary>
    /// False on macOS, where the sound always goes where System Settings › Sound sends it: there the output
    /// button is hidden.
    /// </summary>
    public bool CanChooseOutput { get; init; } = !OperatingSystem.IsMacOS();

    /// <summary>
    /// Plays through another output. The sound moves there without stopping when the player can do that
    /// (OpenAL Soft's reopen); otherwise the player is reopened there and the station picks up again.
    /// </summary>
    public void ChooseOutput(string? device)
    {
        // The remembered output isn't always the one in use: it may have gone, and be back to be chosen again.
        if (!CanChooseOutput || (device == _settings.OutputDevice && device == _player.OutputDevice && _player.IsAvailable)) return;
        _settings.OutputDevice = device;
        RequestSave();
        if (_player.IsAvailable && _player.SetOutputDevice(device)) { RefreshOutput(); return; }
        var wasPlaying = _player.State == PlaybackState.Playing || _connecting;
        _generation++;
        Detach(_player);
        _player.Stop();
        _player.Dispose();
        _player = _createPlayer(device);
        Attach(_player);
        RefreshOutput();
        ApplyVolume();
        if (!_player.IsAvailable) { SetPlayerStatus(_player.Problem ?? "That output can't be opened.", error: true); return; }
        if (wasPlaying && Playing is { } station) { _reconnects = 0; Open(station); }
    }

    private void Attach(IPlayer player)
    {
        player.TrackEnded += OnTrackEnded;
        player.StreamTitleChanged += OnStreamTitle;
    }

    private void Detach(IPlayer player)
    {
        player.TrackEnded -= OnTrackEnded;
        player.StreamTitleChanged -= OnStreamTitle;
    }

    private void OnTrackEnded() => Dispatcher.UIThread.Post(async () =>
    {
        var generation = _generation;
        if (Playing is not { } station) return;
        // A dropped stream is tried again; one that simply ended (a file) stops.
        if (_player.LastError is { } error)
        {
            if (await TryReconnect(generation, station)) return;
            Fail(error);
            return;
        }
        Stop();
    });

    private void OnStreamTitle(string _) => Dispatcher.UIThread.Post(UpdatePlayer);

    /// <summary>The player panel's lines, from the player (four times a second).</summary>
    private void UpdatePlayer()
    {
        RefreshOutput();
        if (Playing is not { } station) return;
        var now = StationText.NowPlaying(_player.StreamTitle, station.Name);
        var (artist, title) = StationText.TrackParts(now, station.Name);
        TrackLine = artist.Length > 0 ? $"{artist} — {title}" : title;
        if (_error is not null || _connecting || _player.State == PlaybackState.Paused) return;
        if (_player.State != PlaybackState.Playing) return;
        if (_player.OutputLost) { SetPlayerStatus("No audio output. Waiting for one…"); return; }
        if (_player.IsBuffering) { SetPlayerStatus("Buffering…"); return; }
        _reconnects = 0;
        var kind = _player.IsLive ? "Live" : _player.Duration is { } d ? $"{(int)_player.Position.TotalMinutes}:{_player.Position.Seconds:00} / {(int)d.TotalMinutes}:{d.Seconds:00}" : "Playing";
        var rate = _player.BitRateKbps is { } br ? $"{br} kbps" : station.Bitrate > 0 ? $"{station.Bitrate} kbps" : null;
        SetPlayerStatus(StationText.Join(kind, rate, _queue.Count > 1 ? $"{_queue.Count} stations queued" : null));
    }

    private async Task LoadLogoAsync(Station station)
    {
        Logo = null;
        var bytes = await _favicons.GetAsync(station.Favicon);
        if (bytes is null || Playing?.Uuid != station.Uuid) return;
        try
        {
            using var stream = new MemoryStream(bytes);
            var bitmap = Bitmap.DecodeToWidth(stream, 96);
            if (bitmap.PixelSize.Width > 0 && Playing?.Uuid == station.Uuid) Logo = bitmap;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Trace.WriteLine($"Logo for {station.Name} couldn't be read: {ex.Message}");
        }
    }

    partial void OnPlayingChanged(Station? value)
    {
        OnPropertyChanged(nameof(PlayingName));
        OnPropertyChanged(nameof(HasPlaying));
        OnPropertyChanged(nameof(GlobeSelectedUuid));
        IsPlayingFavorite = value is not null && _settings.IsFavorite(value.Uuid);
    }

    partial void OnSelectedRowChanged(StationRow? value) => OnPropertyChanged(nameof(GlobeSelectedUuid));

    // ---- Keys --------------------------------------------------------------------------------

    /// <summary>Up and Down move through the list.</summary>
    public void MoveSelection(int delta)
    {
        if (Rows.Count == 0) return;
        var at = SelectedRow is null ? (delta > 0 ? -1 : Rows.Count) : Rows.IndexOf(SelectedRow);
        SelectedRow = Rows[Math.Clamp(at + delta, 0, Rows.Count - 1)];
    }

    // ---- Saving ------------------------------------------------------------------------------

    /// <summary>Saves a second after the last change.</summary>
    public void RequestSave()
    {
        var request = ++_saveRequest;
        DelayThen(TimeSpan.FromSeconds(1), () => { if (request == _saveRequest) Save(); });
    }

    public void Save()
    {
        try { _settings.Save(_settingsPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetListStatus($"Your favourites couldn't be saved: {ex.Message}", error: true);
        }
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        Save();
        _player.Dispose();
    }
}
