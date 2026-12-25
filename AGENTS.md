# AGENTS.md

Notes for anyone, human or AI agent, changing this code. `README.md` covers features and keys.

## What this is

Omarchy Radio Atlas (Akshar Patel's QML plugin: a globe of Radio Browser stations) as a desktop app
in C# on .NET 10 and Avalonia 12, for Windows, macOS and Linux on x64 and ARM, with AVAOmarchyAMP's
audio engine. It ships as one self-contained executable per platform.

## Commands

```bash
dotnet build AVAAudioAtlas.slnx -warnaserror
dotnet test AVAAudioAtlas.slnx                      # headless, offline (Fixtures/ is a saved Radio Browser)
AUDIOATLAS_LIVE=1 dotnet test AVAAudioAtlas.slnx    # LiveTests: real Radio Browser, a real stream, the outputs
dotnet run --project src/AudioAtlas.App
ALSOFT_DRIVERS=null dotnet run --project src/AudioAtlas.App   # silently (OpenAL's null backend)
docs/manual/build.sh                                # pictures (WindowTests with MANUAL_SHOTS), then .docx and .pdf
```

## Layout

- `src/AudioAtlas.Core`: no UI, no audio device.
  - `Station` (Radio Browser JSON in, our own JSON out; cleaned and bounded; 0,0 is no position),
    `StationText` (cleaning, `Join`, tags, `TrackParts` with Radio Atlas's station-prefix rule).
  - `RadioBrowser`: world (500 with positions), world pages (offset), country (150), search (name,
    country/countrycode, tag in parallel; `Incomplete` when some fail), random (avoiding recent), click
    counts; each request falls back across servers.
  - `WorldMap` (the embedded Natural Earth GeoJSON from Radio Atlas: `Detailed` 1:50m for hit tests,
    centres and estimates, `World` 1:110m drawn when zoomed out; `CountryAt`, `Centre`, `Estimate`),
    `Globe`/`GlobeView`/`RingCap` (orthographic projection, unproject, culling, drag, flick and coast
    constants, `NearestVisible`), `CountryNames` (`country-search.json`).
  - `Regions` (US states and Canadian provinces, Natural Earth admin-1, `states.json`; `Find` reads
    Radio Browser's free-text state: names, postal codes, "City, ST", accents).
  - `Catalog` (`Combine`, `OnTheMap` in priority order, `Place`: a published position unless
    `WorldMap.IsFarOutside` its country, else an estimate in its state, else its country; local `Search`,
    `Window`: the 500-station queue), `AtlasSettings` and `AtlasPaths` (settings JSON; an unreadable
    file is copied aside, never overwritten silently), `StationCache` (world and per-country lists,
    fresh 12 h), `Favicons` (logos: public addresses only via `ConnectCallback`, 1 MB, image magic).
  - Copied from AVAOmarchyAMP: `Equalizer`, `TimeStretcher`, `PlaylistFiles`, `Programs`,
    `ThemePalette`, `BuiltInThemes`; `YtDlp` trimmed to resolving; `Playlist` cut to its extensions.
- `native/ffmpeg`: the built-in FFmpeg's shim and build script (see the rule below).
- `src/AudioAtlas.Audio`: AVAOmarchyAMP's `OmarchyAmp.Audio`, copied (fix both). Both have the output
  picker's `IPlayer.CanChooseOutput`/`OutputDevice`/`SetOutputDevice` (OpenAL Soft's `alcReopenDeviceSOFT`:
  the sound moves without stopping) and `CreateOrSilent(deviceName)`, and both turn it off on macOS
  (`OpenAlPlayer.OutputChoosable`). The difference: here the list is the static `OutputDevices()` (Silk's
  Enumeration extension), and `MainViewModel.ChooseOutput` falls back to reopening the player and
  reconnecting the station if the move fails. The button (`OutputText`) and the tick show the output in use
  (`IPlayer.OutputDevice`), which isn't the remembered one (`AtlasSettings.OutputDevice`) while that is unplugged.
- `src/AudioAtlas.App` (assembly `AVAAudioAtlas`): `Controls/GlobeControl` (all globe drawing and
  pointer handling, Radio Atlas's `Globe.qml` in C#), `ViewModels/MainViewModel` (lists, search,
  countries, playing, favourites, outputs), `Views/MainWindow` (layout, keys, menus),
  `Views/AtlasStyles.axaml`, `Services/ThemeService` and `Views/ThemeDialog` (the picker; both copied
  from AVAOmarchyAMP, fix both), `App.ApplyAtlasColors`.
- **The icon** is drawn in `src/AudioAtlas.App/Assets/AppIcon.svg` (and `AppIcon-small.svg` for 16 to 24 px);
  `Assets/make-icons.sh` renders `AppIcon.ico` (the .exe's `ApplicationIcon` and every window's `Icon`),
  `AppIcon.png` and `AppIcon.icns`; commit what it writes. On macOS the build (`build.yml`, on a `macos-15`
  runner; the rest on Linux) puts the program in `AVAAudioAtlas.app` with `AppIcon.icns` and
  `packaging/macos/Info.plist`, then `codesign --force --sign -` seals the whole bundle ad hoc and
  `codesign --verify --deep --strict` checks it; the arm64 build must start there (`--version`). There's no
  developer ID or notarization, so a downloaded copy is quarantined: macOS won't open it the first time and
  users click **Open Anyway** in System Settings › Privacy & Security. That button needs the sealed
  signature: an unsealed bundle is called "damaged" instead, and the fallback is
  `xattr -dr com.apple.quarantine AVAAudioAtlas.app` (README, the guide's chapter 3, the release notes).
  On Linux, `AVAAudioAtlas install-desktop` (`DesktopEntry`, handled in `Program`) writes
  `~/.local/share/applications/avaaudioatlas.desktop` and the PNG; `StartupWMClass` is the assembly name.
- **One self-extracting file.** Publish with both `IncludeNativeLibrariesForSelfExtract` and
  `IncludeAllContentForSelfExtract`: the second makes `AppContext.BaseDirectory` the folder it unpacks to,
  which is where Silk.NET looks for OpenAL. CI checks with `tools/check_single_file.py`.
- `tests/AudioAtlas.Tests`: `CoreTests` (everything in Core), `WindowTests` (the one headless test:
  the real window against `FakeRadioBrowser`, and the guide's pictures when `MANUAL_SHOTS` is set),
  `LiveTests` (skipped unless `AUDIOATLAS_LIVE=1`).

## Rules that keep it working

- **The output can go at any moment** (unplugged, Bluetooth off, sleep, a driver restart; common on Windows).
  OpenAL then stops the source and calls every queued buffer played at once, for good, and refilling it races silently
  through the track. So `PumpOnce` asks `LostOutput` (`ALC_CONNECTED`) before recycling buffers: it leaves the
  queue alone, reopens the picked output or else the default, trying once a second, and plays on from the buffer that
  was cut off. To see it on Linux, play to a private PipeWire (its own `XDG_RUNTIME_DIR`, a null sink,
  `ALSOFT_DRIVERS=pulse`) and kill that server.
- **Never block the UI thread on the network.** Radio Browser, logos and stream opening are awaited;
  `_listCts` cancels a list load that a newer one replaced, and `_generation` discards a station that
  finished connecting after the user picked another (as in AVAOmarchyAMP). Keep both checks.
- **No DispatcherTimer in the view model.** Avalonia's headless platform fires repeating timers only
  once; the player refresh, search debounce and save debounce are `Task.Delay` loops (`TickLoop`,
  `DelayThen`), which work the same in the app and the tests.
- **The globe draws from projections each frame.** One `GlobeView` per frame; countries go into one
  fill and one coast `StreamGeometry` (NonZero fill, or overlapping dots and limb-closed rings show
  holes), dots into eight depth buckets. Keep it to a handful of draw calls: thousands of signals redraw
  on every drag frame. A ring crossing the limb is closed along the edge the short way (`Ring`).
- **Animations run on `RequestAnimationFrame`** (zoom 180 ms, focus glide 420 ms, coasting); a stalled
  frame (over 0.1 s) ends coasting rather than jumping.
- **A station that won't play** gets each of `Station.StreamUrls` (Radio Browser's resolved address, then
  the station's published one) before the reconnects; after the last, `Fail` sets `Outage` (Core: the
  sign, headline and explanation from our own error messages) and the window shows the card over
  everything but the controls page. Any next step clears it. The engine turns silence into errors:
  `HttpSource` gives a station 15 s for its first audio (MP3 or built-in FFmpeg), ffmpeg gets `-rw_timeout`, and
  `BufferedDecoder` ends a live stream that has buffered nothing for 20 s, so the reconnect path runs.
  Trace output goes to `LogFile` (`AVAAudioAtlas.log` in the cache folder).
- **The built-in FFmpeg** (`LibAv`, `LibAvDecoder`, `HlsStream`) decodes everything but MP3, Ogg Vorbis and WAV,
  in-process: locked-down machines forbid installing or starting helper programs, which is why nothing may
  depend on one. `native/ffmpeg/build.sh` cross-compiles (Zig) a minimal, audio-only, LGPL FFmpeg plus
  `avashim.c` into one library per platform, exporting only `ava_*` with plain C types (C# never touches
  FFmpeg's structs); CI's `native` job builds it, cached on `native/ffmpeg/**`, and the rest download it
  into `src/AudioAtlas.Audio/native/<rid>/` (git-ignored). `Directory.Build.targets` adds it to the programs (app and tests),
  not the Audio library, which the SDK builds without the RuntimeIdentifier; `check_single_file.py` checks that
  each packed library's machine matches the program's. Locally: `native/ffmpeg/build.sh system`.
  The app does all networking: FFmpeg gets bytes through a read callback (and seek, for files), so
  there's no TLS in it, ICY titles work for AAC, and HLS is `HlsStream` in C#. Callbacks catch everything;
  `LibAvDecoder.Dispose` closes the stream first and frees FFmpeg only once a read has come back. Keep
  the GPL and non-free parts out of `build.sh` (no `--enable-gpl`/`--enable-nonfree`), add a codec there
  with a fixture in `tests/.../Fixtures/audio`, and change the shim's `AVA_ABI` with any signature.
  An installed `ffmpeg` (`FfmpegDecoder`) is the fallback when the library is missing, or when it turns a
  file down (`AudioDecoders.OpenWithFfmpeg`).
- **Station text is community supplied.** Show it as text only; `Station` bounds every field and
  accepts only http(s) addresses and UUID-shaped ids.
- **Logos never reach private addresses**: `Favicons.IsPublic` is checked in the connect callback
  (so redirects are covered) and proxies are off for that client. Don't route logo downloads elsewhere.
- **Positions are checked, not trusted.** `IsFarOutside` sets aside a position on another country's
  land more than 2° beyond the listed country, or in open sea more than 20° (the map leaves out small
  islands such as the Azores). Estimated stations draw as hollow rings and say why in the tooltip
  (`Station.LocationNote`); keep both, so a placed dot is never mistaken for a real position.
- **Saved positions are published ones only.** Estimates are made again from the station id
  (`WorldMap.Estimate`, deterministic), so never persist `EstimatedLocation` stations' coordinates.
- **Any window shape.** `MainWindow.Fit` (on every size change) stacks the list under the globe below
  700 px wide or when much taller than wide, narrows the list column (390 down to 300) otherwise, and
  hides the title under 520 px. `WindowTests` checks the output button stays on screen at a tiled size;
  keep new controls inside that.
- **Colours** come from the `Amp*` brushes (ThemeService) and `Atlas*` ones (`App.ApplyAtlasColors`);
  the globe takes `GlobeColors.For(palette)`. Don't hard-code colours in XAML.
- **The audio project is a copy.** Change AVAOmarchyAMP's too, or note why they differ.
- **Windows x64/x86 OpenAL**: `Directory.Build.targets` swaps in the MinGW OpenAL Soft builds from
  `src/AudioAtlas.Audio/native` so the Visual C++ runtime isn't needed.
- **Release notes.** A tagged release's notes start with `packaging/release-install.md` (how to install on each
  system, the macOS Open Anyway step included), then GitHub's generated changelog. Keep it in step with the README's
  download section; the rolling `latest` pre-release carries a one-paragraph version in `build.yml`.
- Package versions are central (`Directory.Packages.props`). Fixtures are real Radio Browser answers
  trimmed to the fields used, **with every address's query string removed**: some stations publish
  stream and logo addresses carrying play tokens (JWTs, keys), which secret scanners flag. Refresh them
  with the same queries piped through
  `jq -c '[.[] | {stationuuid,name,url,url_resolved,homepage,favicon,country,countrycode,state,language,tags,codec,bitrate,clickcount,geo_lat,geo_long} | (.url, .url_resolved, .favicon, .homepage) |= (if type=="string" then sub("[?#].*$"; "") else . end)]'`;
  `TheFixturesHoldNoTokens` fails otherwise.
- When a feature changes, update `README.md` and `docs/manual/build.js`, and run `docs/manual/build.sh`.
