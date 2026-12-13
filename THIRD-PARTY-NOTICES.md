# Third-party notices

AVAAudioAtlas is MIT-licensed (see LICENSE). It uses or ships with the following:

| Component | Use | Licence |
|---|---|---|
| [Avalonia](https://avaloniaui.net) | UI framework | MIT |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | MVVM helpers | MIT |
| [Silk.NET](https://github.com/dotnet/Silk.NET) (OpenAL bindings, device enumeration and native packages) | Audio output | MIT |
| [OpenAL Soft](https://github.com/kcat/openal-soft) | Audio output (native library, dynamically loaded) | LGPL-2.0-or-later, see `src/AudioAtlas.Audio/native/COPYING-openal-soft.txt` |
| [NLayer](https://github.com/naudio/NLayer) | MP3 decoding | MIT |
| [NVorbis](https://github.com/NVorbis/NVorbis) | Ogg Vorbis decoding | MIT |
| [Inter](https://rsms.me/inter/) (via Avalonia.Fonts.Inter) | Fallback UI font | SIL OFL 1.1 |
| [JetBrains Mono](https://www.jetbrains.com/lp/mono/) 2.304, Regular | The app's font, built in | SIL OFL 1.1, © 2020 The JetBrains Mono Project Authors; full text in `licenses/JetBrainsMono-OFL.txt` (`docs/licenses` in the source) |
| [Natural Earth](https://www.naturalearthdata.com/) Admin 0 Countries 5.1.2 | The world map (`src/AudioAtlas.Core/Assets/countries*.json`, as prepared by Radio Atlas) | Public domain |
| [Natural Earth](https://www.naturalearthdata.com/) Admin 1 States and Provinces 5.1.2 (1:50m) | US states and Canadian provinces (`src/AudioAtlas.Core/Assets/states.json`, cut to those two countries, coordinates rounded to 0.01°) | Public domain |

**Omarchy Radio Atlas.** AVAAudioAtlas re-creates the look and behaviour of
[Omarchy Radio Atlas](https://github.com/AksharP5/omarchy-radio-atlas), the Omarchy plugin by
Akshar Patel, MIT License, Copyright (c) 2026 Akshar Patel (full text in
`licenses/RadioAtlas-LICENSE.txt`). From it come: the map files and the country-name lookup
(`country-search.json`, which combines Radio Browser's country directory with the map's names);
the globe's projection, edge clipping, culling and colours; the drag, flick, coast and zoom
constants; the way stations without a position are placed inside their country; the track-title
rules; and the layout of the window. The code is new C# (Radio Atlas is QML, JavaScript, shell and
Python); nothing is linked.

**AVAOmarchyAMP.** The audio engine (`src/AudioAtlas.Audio`) and the theme code are copied from
[AVAOmarchyAMP](https://github.com/Harlock123/AVAOmarchyAMP) (MIT), the same author's player.

`ffmpeg` and `yt-dlp`, when installed, are run as separate programs for stations that send AAC,
Ogg, Opus or HLS, and for pages on sites like YouTube. They aren't distributed with AVAAudioAtlas.

Online services, used at run time:

- **Radio Browser** (radio-browser.info): the community-run station directory. The station list,
  searches and countries come from it, and playing a station adds to its click count, as Radio
  Browser asks of clients. Its data is public domain.
- **The stations themselves**: the audio comes straight from each station's own server, and
  station logos from wherever the station's listing points.
