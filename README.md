# AVAAudioAtlas

The world's live radio on a globe you can turn, in C# on .NET 10 and Avalonia 12, for Windows,
macOS and Linux on Intel/AMD and ARM. Turn the globe, click a station's signal or a country, search
for anything, and listen.

It brings [Omarchy Radio Atlas](https://github.com/AksharP5/omarchy-radio-atlas), Akshar Patel's
prize-winning plugin for the [Omarchy](https://omarchy.org) desktop, to an application of its own: the
same globe, colours, motion and layout, running anywhere. Its sound comes from
[AVAOmarchyAMP](https://github.com/Harlock123/AVAOmarchyAMP)'s engine, so it plays every stream
AVAOmarchyAMP can. On Omarchy it wears your current theme and follows it when you switch.

![AVAAudioAtlas playing KEXP, with the United States outlined, in Omarchy's Tokyo Night theme](docs/manual/images/playing.png)

📖 **User guide:** [PDF](docs/manual/AVAAudioAtlas-User-Guide.pdf) · [Word](docs/manual/AVAAudioAtlas-User-Guide.docx), every feature step by step with pictures. Every release also carries it as
[AVAAudioAtlas-User-Guide.pdf](https://github.com/Harlock123/AVAAudioAtlas/releases/latest/download/AVAAudioAtlas-User-Guide.pdf).

## Download

Every release has a single self-contained program for each system (no .NET to install):

| System | File |
|---|---|
| Windows (Intel/AMD 64-bit, 32-bit, ARM) | `AVAAudioAtlas-win-x64.zip`, `-win-x86.zip`, `-win-arm64.zip` |
| macOS (Apple silicon, Intel) | `AVAAudioAtlas-osx-arm64.tar.gz`, `-osx-x64.tar.gz` |
| Linux (Intel/AMD, ARM 64-bit, ARM 32-bit) | `AVAAudioAtlas-linux-x64.tar.gz`, `-linux-arm64.tar.gz`, `-linux-arm.tar.gz` |
| Linux with musl (Alpine) | `AVAAudioAtlas-linux-musl-x64.tar.gz`, `-linux-musl-arm64.tar.gz` |

- **Windows:** unzip and run `AVAAudioAtlas.exe`.
- **macOS:** untar and open `AVAAudioAtlas.app` (drag it to Applications if you like). It isn't signed
  with an Apple developer ID, so the first time macOS won't open it ("Apple could not verify
  AVAAudioAtlas is free of malware"): choose **Done**, then open **System Settings › Privacy & Security**,
  scroll down to the note about AVAAudioAtlas and click **Open Anyway** (and **Open Anyway** again, with your
  password). After that it opens like any other app. If macOS says instead that it "is damaged and can't
  be opened", it isn't: clear the download mark once in Terminal, in the folder the app is in, then open it:

  ```bash
  xattr -dr com.apple.quarantine AVAAudioAtlas.app
  ```
- **Linux:** untar and run `./AVAAudioAtlas`. To put it in the app launcher (Omarchy's included) with its
  icon, run `./AVAAudioAtlas install-desktop` once; again if you move it, and `uninstall-desktop` takes
  it out.

Each download is one program: its libraries are packed inside and unpacked to a temporary folder the
first time it starts. Pushes to `main` refresh a
[latest](https://github.com/Harlock123/AVAAudioAtlas/releases/tag/latest) pre-release; tags make
proper releases.

## What it does

- **A globe you can turn**: drag it; flick it and it coasts, then rings and names the station it
  lands near; scroll or use **+** / **−** to zoom from the whole world (a light 1:110m map) down to a
  city (a detailed 1:50m map takes over). Signals facing you are bigger and brighter, as in Radio Atlas.
- **Thousands of stations**: the world's 500 most-listened stations that publish a position at once,
  then more a page at a time until about 5,500 signals glow.
- **Honest positions**: Radio Browser's positions are typed in by its community, and some are wrong
  (a German station in mid-Atlantic). A position far outside the station's own country is set aside.
  Stations without a usable position are placed inside their **state or province** when they name one
  (US and Canada: WWOZ, "Louisiana", lands in Louisiana), otherwise inside their country, always in the
  same spot. Those are drawn as **hollow rings**, not dots, and their tooltip says where they were placed.
- **Countries**: click one and it lights up in your theme's accent, the globe turns to it, and the list
  shows its 150 most-listened stations. Countries you visit stay filled in on the globe.
- **Search**: names, countries and tags (genres) together, instant from what's loaded, then Radio
  Browser's best matches a moment after you stop typing. *Japan*, *JP*, *USA* or *UK* outlines the country.
- **Random tuning** (R), avoiding the last thirty stations you played.
- **Favourites** (F, or a station's star) and **Recent** (the last fifty), kept between runs.
- **The player**: logo, station, what's playing now (split into artist and title; click to copy), live
  state, bit rate and queue; previous and next through the list a station was played from (up to 500
  around it); play/pause, stop, volume and mute.
- **Audio output** (Linux and Windows): the **Output** button under the volume, as in AVAOmarchyAMP, says
  where the sound is going and lists System default and every speaker, headphone, HDMI, USB or Bluetooth
  output OpenAL sees. The sound moves there while playing without a break, and the choice is remembered
  (falling back to the default when it's gone). On Linux with PipeWire that includes AirPlay speakers once PipeWire's
  RAOP module offers them. On macOS the button is hidden: choose the output in System Settings → Sound.
- **Every stream AVAOmarchyAMP plays**: MP3 decoded in managed code, AAC, AAC+, Ogg, Opus, FLAC and
  HLS by the FFmpeg built into the program (nothing to install), all with ICY "now playing" titles when
  the station sends them; M3U and PLS playlists followed; pages on YouTube and
  similar sites through `yt-dlp`; a dropped stream reconnects by itself, up to three times, and one that
  goes quiet (no sound for 20 seconds, or none 15 seconds after answering) counts as dropped. When
  Radio Browser's resolved address fails, the station's own published one is tried. A station that
  can't play stays chosen with the reason: play retries, next moves on (Radio Atlas's rule), and an
  "out to lunch" card says what went wrong in plain words, with Try again, Next station and Close.
- **Themes**: the theme button opens AVAOmarchyAMP's picker, every theme as a card in its own colours,
  tried on live (OK keeps it, Cancel puts the old one back; T skips to the next). **System** wears your Omarchy theme (`~/.local/state/omarchy/current/theme/colors.toml`)
  and follows it; elsewhere it's dark or light as the computer is set. Or one of the sixteen built-in
  themes the AVA apps share. The globe uses Radio Atlas's dark or light map colours with the theme's accent.
- **JetBrains Mono** built in, so it looks the same on every system.

| A country | A search | Zoomed in |
|---|---|---|
| ![The United States, clicked](docs/manual/images/country.png) | ![A search for jazz](docs/manual/images/search.png) | ![Europe, with a landing](docs/manual/images/zoom.png) |

| Favourites | Recent | The controls page |
|---|---|---|
| ![The Favorites tab](docs/manual/images/favorites.png) | ![The Recent tab](docs/manual/images/recent.png) | ![The controls page](docs/manual/images/help.png) |

### When a station won't play

Stations come and go. After its retries (and the station's own published address, when Radio
Browser's resolved one has gone stale), a station that still won't play brings up the "out to lunch"
card: a radio tower gone quiet with a sign swinging from its arm (*Out to lunch*, *Gone fishing*,
*Missing in action* or *Back in 5 minutes*), what went wrong in plain words, and the reason in red.
**Try again** (Enter) starts it from scratch, **Next station** moves on, and **Close** (Escape, or a
click beside the card) leaves the reason in the player. A station that answers but sends no sound
counts as a failure too, after 15 seconds at the start or 20 seconds of silence once playing.

![The out-to-lunch card: Classic Vinyl HD didn't answer](docs/manual/images/outage-card.png)

### Themes

**System** follows your desktop: your Omarchy theme (and every switch of it) on Omarchy; elsewhere,
where the computer reports only light or dark, the built-in Dark or Light to match. Or pick one of the
sixteen commonly known themes the AVA apps share: Dark, Nord, Dracula, Solarized Dark, Monokai,
Gruvbox Dark, One Dark, Tokyo Night, Catppuccin Mocha and High Contrast Dark; Light, Solarized Light,
Gruvbox Light, Catppuccin Latte, Sepia and High Contrast Light. The theme button opens a picker with
every theme as a card in its own colours, tried on live; T steps to the next.

| The theme picker | Twelve of them |
|---|---|
| ![The theme picker, trying Dracula](docs/manual/images/theme-picker.png) | ![System, Dracula, Nord, Solarized Dark, Monokai, One Dark, High Contrast Dark, Light, Catppuccin Latte, Gruvbox Light, Sepia and High Contrast Light](docs/manual/images/themes.png) |

## Keys and mouse

| Input | Action |
|---|---|
| Drag or flick the globe | Turn it; a flick coasts and highlights a nearby station |
| Wheel over the globe, **+** / **−** buttons | Zoom |
| Click a signal | Play that station |
| Click a country | Browse its stations |
| `/` | Search |
| Up / Down | Move through the stations (also while typing a search) |
| Enter, or click a station | Play it |
| Space | Play or pause |
| `R` | Tune a random station |
| `F` | Favourite the chosen station |
| `+` / `-` | Volume |
| `M` | Mute |
| `T` | Next theme |
| **Output** button | Choose the audio output (Linux and Windows) |
| Click the track title | Copy it |
| `?` | Show or hide the controls page |
| Escape | Close the controls page, clear the search or country, back to the whole world |

Single-letter keys are ignored while the search box has focus.

## Window size, and floating it on Hyprland

The window fits any shape: the list sits beside the globe (390 px, narrowing to 300) when there's
room, and moves under it in a narrow or tall tile (under 700 px wide); the title gives way to the
search box under 520 px. On Omarchy, to open it floating and centred as Radio Atlas does, add to the
end of `~/.config/hypr/hyprland.lua`:

```lua
o.window("^(AVAAudioAtlas)$", { float = true, center = true, size = { 1180, 760 } })
```

| A narrow tile | A middling window |
|---|---|
| ![The list under the globe](docs/manual/images/narrow.png) | ![The list beside the globe, narrower](docs/manual/images/medium.png) |

## Nothing to install

Each download is one program file. Everything it plays with is packed inside, unpacked to a temporary
folder when it starts: OpenAL Soft for the sound, and a small audio-only build of
[FFmpeg](https://ffmpeg.org) 9.1 for AAC and AAC+ (about a quarter of all stations), Ogg Vorbis, Opus,
FLAC and HLS. FFmpeg runs inside the program, not as a helper program, so it works on machines that
don't allow installing or starting other software.

One optional helper: [yt-dlp](https://github.com/yt-dlp/yt-dlp) plays the odd station that is really a
web page (YouTube and similar), found on the `PATH` (and Homebrew's folders on macOS, `~/.local/bin` on
Linux). A development build without the built-in FFmpeg (see `native/ffmpeg/README.md`) uses an
installed `ffmpeg` instead.

## Where things are kept

- Settings, favourites and history: `~/.config/AVAAudioAtlas/settings.json`
  (`%APPDATA%\AVAAudioAtlas` on Windows, `~/Library/Application Support/AVAAudioAtlas` on macOS),
  written a second after each change. An unreadable file is kept aside as `settings.json.unreadable`,
  never overwritten silently.
- Station lists (the world and each country, fresh for 12 hours) and logos: `~/.cache/AVAAudioAtlas`
  (`%LOCALAPPDATA%\AVAAudioAtlas\Cache`, `~/Library/Caches/AVAAudioAtlas`).
- A log, `AVAAudioAtlas.log`, in that same folder: why stations didn't play. Past 1 MB it's kept as `AVAAudioAtlas.log.old` and a new one starts. Stream addresses in it
  can carry a station's play token, so look before sharing it.

## Data and privacy

Stations come from the community-run [Radio Browser](https://www.radio-browser.info/) (the app sends
`AVAAudioAtlas/version` as its User-Agent and, as Radio Browser asks, counts a click when a station
starts). The audio comes straight from each station; many are plain `http`. Logos are fetched only
from public internet addresses (checked at every connection, redirects included), at most 1 MB, and
kept only if they are images. Station text is shown as plain text.

## Building

```bash
dotnet build AVAAudioAtlas.slnx -warnaserror
dotnet test AVAAudioAtlas.slnx                        # headless; uses a saved copy of Radio Browser
AUDIOATLAS_LIVE=1 dotnet test AVAAudioAtlas.slnx      # also the real Radio Browser, a real stream and the outputs
dotnet run --project src/AudioAtlas.App
docs/manual/build.sh                                  # the pictures, then the guide (.docx, .pdf)
```

The GitHub workflow builds and tests every push, publishes single-file builds for `win-x64`,
`win-x86`, `win-arm64`, `linux-x64`, `linux-arm64`, `linux-arm`, `linux-musl-x64`,
`linux-musl-arm64`, `osx-x64` and `osx-arm64`, and attaches them (and the guide) to releases.

## Project structure

```
src/AudioAtlas.Core    Stations, the Radio Browser client, the world map and globe maths, settings, caches, logos
src/AudioAtlas.Audio   Playback: AVAOmarchyAMP's engine (OpenAL Soft, NLayer, NVorbis, built-in FFmpeg, HLS, yt-dlp)
native/ffmpeg          The built-in FFmpeg: its C shim and the script that cross-compiles it for every platform
src/AudioAtlas.App     The Avalonia app: the globe control, the window, the view model, themes
tests/AudioAtlas.Tests xUnit: the core, Radio Browser (faked), and the real window headless
docs/manual            The user guide and its pictures
```

## Licence

MIT. Its look and behaviour follow Omarchy Radio Atlas (MIT, © 2026 Akshar Patel); the map is
Natural Earth (public domain); the font is JetBrains Mono (OFL). See
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
