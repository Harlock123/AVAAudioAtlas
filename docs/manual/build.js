// The AVAAudioAtlas user guide, as a Word document: node build.js VERSION OUT.docx
// Pictures come from images/ (made by build.sh through the tests' WindowTests).
const fs = require("fs");
const path = require("path");
const {
  Document, Packer, Paragraph, TextRun, ImageRun, Table, TableRow, TableCell, WidthType, ShadingType, BorderStyle,
  HeadingLevel, AlignmentType, LevelFormat, Footer, Header, PageNumber, PageBreak, Bookmark, InternalHyperlink,
  TabStopType, TabStopPosition,
} = require("docx");

const version = process.argv[2] || "0.1.0";
const out = process.argv[3] || "AVAAudioAtlas-User-Guide.docx";
const images = path.join(__dirname, "images");
const today = new Date().toLocaleDateString("en-US", { year: "numeric", month: "long", day: "numeric" });

const FONT = "Arial";
const MONO = "Courier New";
const ACCENT = "2F6DB5";
const INK = "1D2330";
const MUTED = "5F6778";
const TEXT_WIDTH = 9360; // 6.5 in of US Letter between 1 in margins

// ───────────── inline text: **bold**, `code`, *italic* ─────────────
function runs(text, base = {}) {
  const parts = [];
  const re = /(\*\*[^*]+\*\*|`[^`]+`|\*[^*]+\*)/g;
  let at = 0, m;
  while ((m = re.exec(text))) {
    if (m.index > at) parts.push(new TextRun({ text: text.slice(at, m.index), ...base }));
    const t = m[0];
    if (t.startsWith("**")) parts.push(new TextRun({ text: t.slice(2, -2), bold: true, ...base }));
    else if (t.startsWith("`")) parts.push(new TextRun({ text: t.slice(1, -1), font: MONO, size: 19, color: "7A3E00", ...base }));
    else parts.push(new TextRun({ text: t.slice(1, -1), italics: true, ...base }));
    at = m.index + t.length;
  }
  if (at < text.length) parts.push(new TextRun({ text: text.slice(at), ...base }));
  return parts;
}

const body = [];
const contents = [];
let chapter = 0;

const P = (text, opts = {}) => body.push(new Paragraph({ children: runs(text), spacing: { after: 120, line: 276 }, ...opts }));
const Note = (text) => body.push(new Paragraph({
  children: runs(text, { color: INK }), spacing: { before: 60, after: 160, line: 276 },
  shading: { type: ShadingType.CLEAR, fill: "EAF1FA", color: "auto" },
  border: { left: { style: BorderStyle.SINGLE, size: 18, color: ACCENT, space: 8 } }, indent: { left: 160, right: 160 },
}));
function H1(text) {
  chapter++;
  const id = `ch${chapter}`;
  contents.push({ id, text: `${chapter}. ${text}` });
  body.push(new Paragraph({ children: [new PageBreak()] }));
  body.push(new Paragraph({ heading: HeadingLevel.HEADING_1, children: [new Bookmark({ id, children: [new TextRun(`${chapter}. ${text}`)] })] }));
}
const H2 = (text) => body.push(new Paragraph({ heading: HeadingLevel.HEADING_2, children: [new TextRun(text)] }));
const H3 = (text) => body.push(new Paragraph({ heading: HeadingLevel.HEADING_3, children: [new TextRun(text)] }));
const Bullets = (items, level = 0) => items.forEach((t) => {
  if (Array.isArray(t)) return Bullets(t, level + 1);
  body.push(new Paragraph({ children: runs(t), numbering: { reference: "bullets", level }, spacing: { after: 60, line: 264 } }));
});
const Steps = (items) => {
  const ref = `steps${body.length}`;
  numberings.push({ reference: ref, levels: [{ level: 0, format: LevelFormat.DECIMAL, text: "%1.", alignment: AlignmentType.LEFT, style: { paragraph: { indent: { left: 540, hanging: 360 } } } }] });
  items.forEach((t) => body.push(new Paragraph({ children: runs(t), numbering: { reference: ref, level: 0 }, spacing: { after: 60, line: 264 } })));
};
const Code = (lines) => {
  lines.forEach((l, i) => body.push(new Paragraph({
    children: [new TextRun({ text: l === "" ? " " : l, font: MONO, size: 18, color: INK })],
    shading: { type: ShadingType.CLEAR, fill: "F1F3F6", color: "auto" },
    spacing: { before: i === 0 ? 80 : 0, after: i === lines.length - 1 ? 160 : 0, line: 240 }, indent: { left: 160, right: 160 },
    keepNext: i < lines.length - 1, keepLines: true,
  })));
};

let figure = 0;
function Img(file, caption, widthIn = 6.5) {
  const full = path.join(images, file);
  const data = fs.readFileSync(full);
  const w = data.readUInt32BE(16), h = data.readUInt32BE(20); // PNG IHDR
  const width = Math.round(widthIn * 96);
  const height = Math.round(width * h / w);
  figure++;
  body.push(new Paragraph({
    alignment: AlignmentType.CENTER, keepNext: true, spacing: { before: 120, after: 60 },
    children: [new ImageRun({ type: "png", data, transformation: { width, height }, altText: { title: caption, description: caption, name: file } })],
  }));
  body.push(new Paragraph({ alignment: AlignmentType.CENTER, spacing: { after: 200 }, children: [new TextRun({ text: `Figure ${figure}. `, bold: true, size: 18, color: MUTED }), ...runs(caption, { size: 18, color: MUTED })] }));
}

function TableOf(headers, rows, widths) {
  const total = widths.reduce((a, b) => a + b, 0);
  const border = { style: BorderStyle.SINGLE, size: 4, color: "C9CED6" };
  const borders = { top: border, bottom: border, left: border, right: border };
  const cell = (text, i, head) => new TableCell({
    borders, width: { size: widths[i], type: WidthType.DXA },
    shading: head ? { type: ShadingType.CLEAR, fill: "DCE7F5", color: "auto" } : undefined,
    margins: { top: 60, bottom: 60, left: 100, right: 100 },
    children: [new Paragraph({ children: runs(text, head ? { bold: true, size: 19 } : { size: 19 }), spacing: { after: 0, line: 252 } })],
  });
  body.push(new Table({
    width: { size: total, type: WidthType.DXA }, columnWidths: widths,
    rows: [new TableRow({ tableHeader: true, children: headers.map((h, i) => cell(h, i, true)) }), ...rows.map((r) => new TableRow({ cantSplit: true, children: r.map((c, i) => cell(c, i, false)) }))],
  }));
  body.push(new Paragraph({ spacing: { after: 120 }, children: [] }));
}

const numberings = [{
  reference: "bullets",
  levels: [0, 1, 2].map((level) => ({
    level, format: LevelFormat.BULLET, text: ["•", "–", "·"][level], alignment: AlignmentType.LEFT,
    style: { paragraph: { indent: { left: 540 + level * 360, hanging: 300 } } },
  })),
}];

// ═════════════════════════════ the guide ═════════════════════════════
// ═════════════════════════════ the guide ═════════════════════════════

H1("About this guide");
P("This guide describes every feature of **AVAAudioAtlas**, a world of live radio on a globe you can turn, for Windows, macOS and Linux. Turn the globe, click a station's signal or a country, search for anything, and listen.");
P("It is for anyone who likes to wander the world's radio: people who want to hear what a city on the other side of the world is listening to, fans of a genre looking for new stations, travellers missing home, and Omarchy users who want Radio Atlas's globe as a window on any computer.");
P("Every picture in this guide was taken from the application itself, running the same code you download. The stations in them are real, from a saved copy of the Radio Browser directory; the song title shown playing is made up for the pictures.");
TableOf(["Convention", "Meaning"], [
  ["**Favorites**", "A button, tab or other control in the window."],
  ["R", "A key to press."],
  ["Shift+Tab", "Hold Shift and press Tab."],
  ["`settings.json`", "Something you type or see: a file, a folder, a web address or a command."],
], [2600, 6760]);

H1("Introduction");
H2("What it does");
P("AVAAudioAtlas shows the world's radio stations as points of light (signals) on a globe. Thousands are there as soon as it opens; the list beside the globe shows the stations you are looking at, and the player under it plays one.");
Img("playing.png", "AVAAudioAtlas playing KEXP, with the United States outlined, in Omarchy's Tokyo Night theme.");
Bullets([
  "**A globe you can turn**: drag it, flick it and it coasts, scroll to zoom from the whole world down to a city. Countries are outlined; a detailed map takes over when you zoom in.",
  "**Thousands of stations**: the world's most-listened stations from Radio Browser, the community-run directory of some fifty thousand, added a page at a time until about 5,500 signals glow on the globe.",
  "**Countries**: click one to list its stations; it lights up in your theme's accent colour.",
  "**Search**: station names, countries and tags (genres) at once, with instant results from what's already loaded.",
  "**Random tuning** that avoids the stations you played lately.",
  "**Favourites and history**, kept between runs.",
  "**The player**: the station's logo, what it's playing now (click it to copy), volume, mute, and on Linux and Windows the **Output** button, a choice of audio output: speakers, headphones, HDMI, Bluetooth, or AirPlay speakers on Linux.",
  "**Every stream it can get**: MP3 stations are decoded by the app itself, and AAC, AAC+, Ogg, Opus, FLAC and HLS stations by the FFmpeg built into it, so there's nothing to install; playlists (M3U, PLS) are followed; a dropped stream reconnects by itself. The same engine as AVAOmarchyAMP.",
  "**Themes**: your Omarchy theme, followed when you switch it, or sixteen built-in themes, light and dark.",
]);
H2("Where it comes from");
P("AVAAudioAtlas brings **Omarchy Radio Atlas**, Akshar Patel's plugin for the Omarchy desktop (the winner of Omarchy's first plugin competition), to a desktop application of its own. Radio Atlas lives in Omarchy's bar and needs Omarchy's shell, mpv and PipeWire. AVAAudioAtlas keeps its look and its feel (the globe, its colours and motion, the list and the player) and runs anywhere .NET and Avalonia do: Windows, macOS and Linux, on Intel and AMD processors and on ARM.");
P("Its sound comes from **AVAOmarchyAMP**, the same author's Winamp-style player: the same decoders, stream handling and reconnecting, so every station AVAOmarchyAMP can play, AVAAudioAtlas can too.");

H1("Getting started");
H2("Download");
P("Builds for every system are on the project's GitHub releases page, each a single program with everything it needs inside (no .NET to install):");
TableOf(["System", "Download"], [
  ["Windows, Intel or AMD (64-bit)", "`AVAAudioAtlas-win-x64.zip`"],
  ["Windows, 32-bit", "`AVAAudioAtlas-win-x86.zip`"],
  ["Windows on ARM", "`AVAAudioAtlas-win-arm64.zip`"],
  ["macOS, Apple silicon (M1 and later)", "`AVAAudioAtlas-osx-arm64.tar.gz`"],
  ["macOS, Intel", "`AVAAudioAtlas-osx-x64.tar.gz`"],
  ["Linux, Intel or AMD", "`AVAAudioAtlas-linux-x64.tar.gz` (`linux-musl-x64` for Alpine)"],
  ["Linux on ARM (64-bit: Raspberry Pi 4 and 5, ARM laptops)", "`AVAAudioAtlas-linux-arm64.tar.gz` (`linux-musl-arm64` for Alpine)"],
  ["Linux on ARM (32-bit)", "`AVAAudioAtlas-linux-arm.tar.gz`"],
], [4300, 5060]);
H2("Run it");
Steps([
  "Unzip (Windows) or untar (macOS and Linux) the download into a folder of its own.",
  "Run **AVAAudioAtlas.exe** on Windows, open **AVAAudioAtlas.app** on macOS, or run `./AVAAudioAtlas` on Linux.",
  "The globe fills with signals in a few seconds; click one to listen.",
]);
Note("On macOS the first time: the app isn't signed with an Apple developer ID, so macOS won't open it (\u201cApple could not verify AVAAudioAtlas is free of malware\u201d). Choose **Done**, open **System Settings › Privacy & Security**, scroll down to the note about AVAAudioAtlas and click **Open Anyway** (and **Open Anyway** again, with your password). After that it opens like any other app.");
Note("If macOS says instead that the app \u201cis damaged and can't be opened\u201d, it isn't damaged. Open Terminal in the folder the app is in, clear the download mark once with the command below, then open it as usual.");
Code(["xattr -dr com.apple.quarantine AVAAudioAtlas.app"]);
Note("On Windows, SmartScreen may ask you to confirm: choose **More info**, then **Run anyway**.");
H2("In the app launcher (Linux)");
P("To list AVAAudioAtlas in your app launcher (Omarchy's included) with its icon, run this once from its folder. Run it again if you move the program; `uninstall-desktop` takes it out. On Windows and macOS the program has its icon already.");
Code(["./AVAAudioAtlas install-desktop"]);
H2("Nothing else to install");
P("The program is one file with everything it plays with inside: OpenAL Soft for the sound, and FFmpeg for the stations that don't send MP3 (AAC and AAC+, about a quarter of them, then Ogg, Opus, FLAC and HLS). FFmpeg runs inside AVAAudioAtlas rather than as a separate program, so it works on machines that don't allow installing software, such as many work computers.");
P("One optional helper: **yt-dlp** plays a station whose address turns out to be a web page on YouTube, SoundCloud and similar sites. Few stations need it; without it, those few say they can't be played."); 

H1("The window");
P("The window has three parts: the header across the top, the globe on the left, and the station list with the player on the right.");
Img("atlas.png", "The whole world: about two thousand signals from the snapshot (the app adds more as it runs), the most-listened stations in the list.");
TableOf(["Part", "What it does"], [
  ["**AUDIO ATLAS**", "The title."],
  ["Search box", "Search station names, countries and tags (chapter 7). Press / to get to it from anywhere."],
  ["Shuffle button", "Tune a random station (chapter 9)."],
  ["Theme button", "Choose a theme (chapter 12)."],
  ["**?**", "The controls page (chapter 13)."],
  ["The globe", "Every signal; drag, flick and scroll it (chapter 5). The line under it says what you're looking at, and how many signals are on it."],
  ["**+** and **−**", "Zoom in and out."],
  ["**World**, **Favorites**, **Recent**", "Which list to show: the world (or a country, or a search), your favourites, or what you've played."],
  ["The list", "Each station's name, then its country, format, bit rate and first two tags; its star makes it a favourite."],
  ["The player", "The station playing, what it's playing now, and the controls (chapter 8)."],
], [2600, 6760]);
P("The window starts at 1180 by 760 pixels and fits itself to whatever shape it's given, down to 360 by 420. With room to spare the list sits beside the globe, 390 pixels wide, narrowing as the window does; in a narrow window (under 700 pixels, or much taller than wide, as a tiling desktop often makes it) the list and player move under the globe. Under 520 pixels the title makes way for the search box.");
Img("narrow.png", "A narrow, tiled window: the list and the player under the globe.", 3.6);
H2("On Omarchy and Hyprland");
P("Hyprland tiles new windows, often into half the screen. Radio Atlas opens as a floating window in the middle of the screen; to have AVAAudioAtlas do the same, add this line to the end of `~/.config/hypr/hyprland.lua` (it reloads by itself):");
Code(['o.window("^(AVAAudioAtlas)$", { float = true, center = true, size = { 1180, 760 } })']);
P("On another Hyprland setup without Omarchy's helpers, the same rule is `hl.window_rule({ match = { class = \"^(AVAAudioAtlas)$\" }, float = true, center = true, size = { 1180, 760 } })`. **Super+T** (Omarchy) floats or tiles any window by hand.");

H1("Exploring the globe");
H2("Turning and zooming");
Bullets([
  "**Drag** the globe to turn it. Drag up to look further north, left to travel east.",
  "**Flick** it (drag and let go while moving) and it keeps turning, slowing to a stop. When it settles, the station nearest the middle is ringed and named: *Landed near* that station. Click it to listen.",
  "**Scroll** over the globe, or press **+** and **−** in its corner, to zoom. It goes from a little smaller than the window to 24 times larger, where cities' stations spread apart.",
  "Rest the pointer on a **signal** to see its name and details. The pointer becomes a hand over one.",
]);
Img("zoom.png", "Zoomed in on Europe: the detailed map, and the name of the station a flick landed near.");
H2("Signals");
P("Each station is a dot. Dots on the side of the globe facing you are larger and brighter; those near the edge are smaller and fainter, so the globe looks round. The station playing (or chosen in the list) is drawn in the accent colour with a ring.");
P("Many stations publish where they are, and their signal is a solid dot. Most don't, and for those the app makes the best guess it can:");
Bullets([
  "A station in the United States or Canada that names its **state or province** (\"Louisiana\", \"New Orleans, LA\", \"Québec\") is placed inside that state or province.",
  "Any other station is placed inside its **country**.",
  "Either way it is always the same spot for the same station, and it is drawn as a **hollow ring** rather than a dot. Its tooltip says *Approximate location* and where: *Approximate location · Louisiana*.",
]);
Img("estimated.png", "Florida: solid dots are stations' own positions; hollow rings are stations placed in the state they name.");
P("Radio Browser's positions are typed in by its community, and a few are plainly wrong: a German station in the middle of the Atlantic, an American one in Germany. When a station's published position is far outside the country it's listed under (more than about two degrees beyond its border on another country's land, or far out to sea), the app sets it aside and places the station as above; its tooltip says *Listed position is outside its country*. Positions just offshore (a coastal city on the simplified map) or on islands the map leaves out are kept.");
P("Stations with neither a usable position nor a country aren't on the globe, but you can still find them by searching.");
H2("The two maps");
P("Seen whole, the globe uses a light world map (Natural Earth's 1:110 million) so it turns smoothly. Zoom in past about twice the starting size and a detailed map (1:50 million) takes over, with smaller islands and more accurate coasts; zoom back out and the light one returns.");

H1("Browsing a country");
P("Click any country on the globe. It lights up in the accent colour, the globe turns to it, and the list shows its most-listened stations (up to 150). The line under the globe names it.");
Img("country.png", "The United States, clicked: outlined, centred, and its stations listed.");
Bullets([
  "Click another country to browse that one instead.",
  "Its stations stay on the globe as you move on, ahead of the world's, so the countries you visit fill in.",
  "A country's list is kept for twelve hours, so going back to it is instant.",
  "Press **World** again, or Escape, to go back to the whole world.",
]);
P("Playing a station does the same for its country: the globe turns to the station and outlines where it is.");

H1("Searching");
P("Type in the search box (or press / to get there). The list shows matches from the stations already loaded straight away; a moment after you stop typing, Radio Browser's answer replaces them with the best matches from the whole directory.");
Img("search.png", "A search for jazz: stations named for it and stations tagged with it, most-listened first.");
Bullets([
  "One search looks in station **names**, **countries** and **tags** (genres such as *jazz*, *news*, *80s* or *classical*) together, and lists each station once, most-listened first.",
  "A country's name or code (*Japan*, *JP*, *USA*, *UK*) also outlines the country and turns the globe to it.",
  "**Up** and **Down** move through the results while you type; **Enter** plays the chosen one.",
  "**Escape** clears the search.",
]);
Note("If part of Radio Browser doesn't answer, the list says so and shows what did. If none of it answers, you still see the matches already loaded.");

H1("Playing a station");
P("Click a station in the list, or its signal on the globe, to play it. The player shows its logo (when the station has one), its name, and what it's playing now, when the station says.");
Img("player-panel.png", "The player: logo, station, the song now playing, and the state; the controls and volume; and the Output button.", 4);
TableOf(["Control", "What it does"], [
  ["Previous, next", "The station before or after it in the list it was played from (up to 500 around it, wrapping round)."],
  ["Play / pause (Space)", "Pauses a station, or plays it again. With nothing playing, it plays the station chosen in the list, or a random one."],
  ["Stop", "Stops the station; Play starts it again."],
  ["Star", "Makes the station playing a favourite."],
  ["Speaker", "Mutes and unmutes (M)."],
  ["Slider", "The volume (+ and − in steps of 5)."],
  ["Output", "Where the sound goes (chapter 11)."],
], [2600, 6760]);
H2("What it's playing");
P("Under the station's name is the song or programme, as the station sends it, split into artist and title when it can tell. Click it to copy it, to look it up later. The line under that says **Live**, the bit rate, and how many stations are queued for Next and Previous; or **Connecting…**, **Buffering…**, **Paused** or **Stopped**.");
H2("When a station won't play");
P("Stations come and go. If a stream drops while playing, the app reconnects by itself, up to three times, waiting a little longer each time. A station that answers but sends no sound counts as dropped too: after 15 seconds with nothing at the start, or 20 seconds of silence once playing. When the address Radio Browser worked out fails, the address the station published itself is tried before giving up.");
P("If a station can't be played at all, it stays chosen, the player says why in red, and a card comes up: a radio tower gone quiet, a sign hung on it (*Out to lunch*, *Gone fishing*, *Missing in action* or *Back in 5 minutes*), and what went wrong in plain words. **Try again** (or Enter) starts it from scratch, **Next station** moves on, and **Close** (or Escape, or a click beside the card) leaves the reason in the player.");
Img("outage.png", "A station that won't play: the card over the window, with the reason in red and the three choices.");
P("Close up, the card says which station it is, what probably happened, and the exact reason:");
Img("outage-card.png", "The card for a station that didn't answer: Nobody's home.", 3.6);
Bullets([
  "*This station's stream is protected (DRM)*: it's an HLS stream encrypted for paying listeners, which no free player can open.",
  "*The server said 404* (or another number): the station's address has gone; Radio Browser usually catches up within a day.",
  "*Can't connect* or *The station didn't answer*: the station is down, or your network blocks it.",
  "*The station answered but sent no audio* or *went quiet*: it's overloaded, between programmes, or doesn't stream to your country.",
]);
H2("What it can play");
P("Anything AVAOmarchyAMP can: MP3 streams with their now-playing titles (decoded by the app itself); AAC, AAC+, Ogg Vorbis, Opus, FLAC and HLS streams through the FFmpeg built into it, with now-playing titles when an AAC station sends them; M3U and PLS playlists (the first stream in them); and, through yt-dlp, a station that is really a page on YouTube or a similar site.");

H1("Random tuning");
P("Press the shuffle button in the header, or R, to tune a random station from anywhere in the world. It avoids the last thirty you played, and the globe turns to wherever it lands. Next and Previous then move through the other stations of the same random draw.");
P("Without a network, it picks one from the stations already loaded.");

H1("Favourites and history");
H2("Favorites");
P("Press a station's star (or F, for the station chosen in the list) to keep it; the star turns gold. Press it again to let it go. The star beside the player does the same for the station playing.");
Img("favorite-stars.png", "Stars on five stations of a search.");
P("The **Favorites** tab lists them, the newest first, and they play from there like any list (up to 500).");
Img("favorites.png", "The Favorites tab.");
H2("Recent");
P("The **Recent** tab lists the last fifty stations you played, the latest first.");
Img("recent.png", "The Recent tab.");
P("Favourites and history are kept in the settings file (chapter 14), with each station's address, so they play even when Radio Browser can't be reached.");

H1("Volume and audio output");
H2("Volume");
P("Drag the slider, scroll over it, or press + and −. The speaker mutes and unmutes (M); moving the slider unmutes too. The volume is remembered.");
H2("Audio output");
P("On Linux and Windows the **Output** button, under the volume, says where the sound is going (*Output: Default*, or the output you chose). Click it for a list of every place the sound can go: **System default** (whatever your computer is set to use), then each speaker, headphone, HDMI, USB and Bluetooth output the computer has. The list is read each time it opens, so headphones plugged in a moment ago are there. The one in use has a tick. Choose another and the sound moves there without a break.");
P("On Linux, **System default** follows when you change the computer's own output. On Windows, changing it in the sound settings may leave the app on the old output while that is still connected: choose the new one from this list, or restart the app.");
Img("output-menu.png", "The Output button and its list, with the output in use ticked.", 4);
P("The choice is remembered. If that output isn't there next time (a headset unplugged, say), the app plays through the system default instead, and lists the missing one as *not connected* until it's back; then choose it again, or it's used the next time the app starts. If the output goes while something plays, the sound moves to the default and carries on; with no output at all the app waits for one.");
Note("On macOS there is no Output button: the sound goes wherever System Settings › Sound sends it, so choose the output there.");
H2("AirPlay speakers on Linux");
P("On Linux with PipeWire, AirPlay speakers appear in the list once PipeWire offers them (Radio Atlas plays to them the same way). On Arch Linux, install `pipewire-zeroconf`, turn on its AirPlay (RAOP) discovery and restart PipeWire:");
Code([
  "sudo pacman -S pipewire-zeroconf",
  "mkdir -p ~/.config/pipewire/pipewire.conf.d",
  "cp /usr/share/pipewire/pipewire.conf.avail/50-raop.conf ~/.config/pipewire/pipewire.conf.d/",
  "systemctl --user restart pipewire wireplumber",
]);
P("Then reopen the output list. A firewall must let the speaker's timing replies in, on UDP ports 6001 and 6002.");

H1("Themes");
P("AVAAudioAtlas has the same themes as AVAOmarchyAMP and the other AVA applications: **System**, which follows your desktop, and sixteen built-in themes, ten dark and six light. The theme colours the whole window: the header, the list, the player and the controls, and the globe's accent (the outlined country, the playing station, the tabs and the volume slider).");
H2("Choosing a theme");
P("The theme button in the header (the half-filled circle, with the theme's name beside it when the window is wide enough) opens the theme picker: every theme as a card drawn in its own colours, with swatches of its panel, accent, text and highlight colours.");
Img("theme-picker.png", "The theme picker, trying Dracula: System first, then the sixteen built-in themes.", 4.2);
Steps([
  "Press the theme button.",
  "Click a card. The whole window, globe included, changes to that theme at once, so you see it in use; the picker says *Trying: Dracula*.",
  "Press **OK** (or double-click the card) to keep it, or **Cancel** (or Escape) to put back the theme you had.",
]);
P("**T** skips the picker and moves straight to the next theme in the list, wrapping round to System. Whichever way you choose, the theme is remembered for next time.");
H2("System: following your desktop");
P("**System** is the first choice and the one AVAAudioAtlas starts with. What it means depends on the computer, and its card in the picker says which:");
TableOf(["Where", "What System does"], [
  ["Omarchy", "Wears your current Omarchy theme, read from `~/.local/state/omarchy/current/theme/colors.toml`: its background, text, accent and highlight colours. When you switch Omarchy's theme (Super+Ctrl+Shift+Space, or `omarchy theme set`), the app follows within two seconds."],
  ["Windows and macOS", "These say only whether the computer is in light or dark mode, not its colours, so System uses the built-in **Dark** or **Light** to match, and changes when you switch the mode."],
  ["Other Linux desktops", "Reads the desktop's light/dark preference (the settings portal, then GNOME's setting, then `GTK_THEME`) and uses Dark or Light to match; where none of them says, Dark."],
], [2400, 6960]);
P("The globe keeps Radio Atlas's own map colours: black seas and slate land on a dark theme, stone and paper on a light one, with the theme's accent for what's chosen.");
H2("The built-in themes");
P("For computers that don't report a colour scheme of their own, or when you'd simply like something else, the sixteen built-in themes are the commonly known ones, after the palettes their authors publish for anyone to use:");
TableOf(["Theme", "Kind", "Character"], [
  ["Dark", "Dark", "Neutral charcoal with a teal accent; what System uses on a dark computer."],
  ["Nord", "Dark", "Cool arctic blue-greys with frost-blue accents."],
  ["Dracula", "Dark", "Purple-grey with bright cyan, green and pink."],
  ["Solarized Dark", "Dark", "Ethan Schoonover's deep blue-green base with muted accents."],
  ["Monokai", "Dark", "Warm olive-black with vivid cyan, green and magenta."],
  ["Gruvbox Dark", "Dark", "Retro earthy browns with warm yellow and aqua."],
  ["One Dark", "Dark", "Atom's slate grey with soft cyan and gold."],
  ["Tokyo Night", "Dark", "Deep night blue with neon cyan and violet; Omarchy's first theme."],
  ["Catppuccin Mocha", "Dark", "Soft pastel accents on a dark mauve base."],
  ["High Contrast Dark", "Dark", "Pure black with bright cyan and yellow, for the clearest text."],
  ["Light", "Light", "Clean near-white with a teal accent; what System uses on a light computer."],
  ["Solarized Light", "Light", "Solarized's warm cream base."],
  ["Gruvbox Light", "Light", "Gruvbox's parchment yellows."],
  ["Catppuccin Latte", "Light", "Catppuccin's light pastels."],
  ["Sepia", "Light", "Warm paper and brown ink, easy on the eyes."],
  ["High Contrast Light", "Light", "Pure white with dark ink and strong accents."],
], [2300, 900, 6160]);
P("Every theme is checked for readable contrast between its text and its background.");
H2("Examples");
Img("themes.png", "Twelve of the seventeen choices: System (here Omarchy's Tokyo Night), Dracula, Nord, Solarized Dark, Monokai, One Dark, High Contrast Dark, Light, Catppuccin Latte, Gruvbox Light, Sepia and High Contrast Light.");
Img("theme-catppuccin-latte.png", "Catppuccin Latte, a light theme: the globe in stone and paper, the accent in teal.");
Img("theme-nord.png", "Nord, a dark theme.");

H1("Keys and mouse");
P("Press **?** (or the ? button) for the controls page; Escape or ? closes it.");
Img("help.png", "The controls page.");
TableOf(["Key or action", "What it does"], [
  ["Drag or flick the globe", "Turn it; a flick coasts and rings a nearby station when it stops."],
  ["Wheel over the globe, + / − buttons", "Zoom."],
  ["Click a signal", "Play that station."],
  ["Click a country", "Browse its stations."],
  ["/", "Go to the search box."],
  ["Up / Down", "Move through the stations (in the list, or while searching)."],
  ["Enter, or click a station", "Play it."],
  ["Space", "Play or pause."],
  ["R", "Tune a random station."],
  ["F", "Favourite the chosen station (again to undo)."],
  ["+ / −", "Volume up or down."],
  ["M", "Mute or unmute."],
  ["T", "Next theme."],
  ["?", "The controls page."],
  ["Tab / Shift+Tab, then Enter or Space", "Move between controls and use them, including World / Favorites / Recent."],
  ["Escape", "Close the controls page; clear the search or the country; back to the whole world."],
], [3600, 5760]);
P("Single-letter keys do nothing while you are typing in the search box, so typing *rock* doesn't tune a random station.");

H1("Where things are kept");
H2("Settings");
P("Favourites, history, the volume, mute, the output and the theme are kept in one file, written a second after each change and when the app closes:");
TableOf(["System", "Settings file"], [
  ["Linux", "`~/.config/AVAAudioAtlas/settings.json`"],
  ["Windows", "`%APPDATA%\\AVAAudioAtlas\\settings.json`"],
  ["macOS", "`~/Library/Application Support/AVAAudioAtlas/settings.json`"],
], [2200, 7160]);
P("If the file can't be read (damaged, or edited by hand and broken), the app keeps it as `settings.json.unreadable`, says so in the list, and starts with the defaults rather than overwriting your favourites.");
H2("Caches");
P("Station lists (the world's, and each country you browse) and station logos are kept so the globe fills at once next time: in `~/.cache/AVAAudioAtlas` on Linux, `%LOCALAPPDATA%\\AVAAudioAtlas\\Cache` on Windows and `~/Library/Caches/AVAAudioAtlas` on macOS. Lists younger than twelve hours aren't asked for again. Delete the folder at any time; it fills again.");
H2("Privacy and safety");
Bullets([
  "Station information comes from Radio Browser, which sees your requests; the app identifies itself as AVAAudioAtlas. Playing a station adds one to its count there, as Radio Browser asks of the programs that use it.",
  "The audio comes straight from each station's own server, which sees your address, as with any radio player. Many stations are plain `http`, which isn't encrypted.",
  "Logos are only fetched from addresses on the public internet (never your own network), at most 1 MB each, and only kept if they are pictures.",
  "Station names and descriptions are written by Radio Browser's community; the app shows them as plain text.",
]);

H1("Building it yourself");
P("AVAAudioAtlas is C# on .NET 10 with Avalonia 12. With the .NET 10 SDK installed:");
Code([
  "git clone https://github.com/Harlock123/AVAAudioAtlas",
  "cd AVAAudioAtlas",
  "dotnet run --project src/AudioAtlas.App",
  "dotnet test AVAAudioAtlas.slnx",
]);
P("To make a single program for a system, as the releases are:");
Code([
  "dotnet publish src/AudioAtlas.App -c Release -r linux-arm64 --self-contained \\",
  "  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true",
]);
P("`win-x64`, `win-x86`, `win-arm64`, `osx-x64`, `osx-arm64`, `linux-x64`, `linux-arm64`, `linux-arm`, `linux-musl-x64` and `linux-musl-arm64` all work, and the project's continuous integration builds each of them on every change. Sound goes out through OpenAL Soft, which comes inside the build for every system.");
H2("This guide");
P("`docs/manual/build.sh` takes the pictures (from the app itself, through its tests, against a saved copy of Radio Browser), then builds this guide as a Word document and a PDF. It needs Node, ImageMagick and LibreOffice.");

H1("Questions and answers");
H3("The globe is empty.");
P("The first time, the stations come from Radio Browser, which needs the internet. If it can't be reached the list says so; favourites and history still play. Once it has worked, the stations are kept and appear at once, even offline.");
H3("There's no sound.");
P("Check the volume, mute, and the output (chapter 11): **System default** is the safest choice. If the app couldn't open any sound output, the player says so.");
H3("A station says it's not audio this player can read.");
P("The address gave something other than sound: often a station's web page, or a format no radio player knows. Try the next station; the station's own website may have a working address to add to your favourites."); 
H3("Why is a station in the wrong part of its country?");
P("A hollow ring is a station that doesn't publish where it is: it's placed inside its state or province when it names one (US and Canada), otherwise anywhere in its country (chapter 5). Rest the pointer on it: the tooltip says *Approximate location* and where it was placed. A solid dot in an odd place is the station's own published position; you can correct it on radio-browser.info.");
H3("Why isn't a station I know on the globe?");
P("The globe shows about 5,500 of the most-listened stations, plus the countries you browse and your searches. Search for it, or click its country.");
H3("Can I add my own station?");
P("Add it to Radio Browser (radio-browser.info, **Add station**), where everyone can find it; it appears here within a day.");
H3("macOS won't open AVAAudioAtlas, or says it is damaged.");
P("macOS holds back any downloaded app that isn't signed with an Apple developer ID. After the first try, click **Open Anyway** in **System Settings › Privacy & Security**. If it says the app is damaged, it isn't: clear the download mark once with `xattr -dr com.apple.quarantine AVAAudioAtlas.app` in Terminal, in the folder the app is in (chapter 3).");
H3("My AirPlay speaker isn't listed.");
P("On Linux, PipeWire has to offer it first (chapter 11). On macOS and Windows, AirPlay isn't offered as an ordinary output, so it can't be chosen here.");
H3("The theme doesn't follow my desktop.");
P("Make sure the theme is **System**. On Linux outside Omarchy it reads the desktop's settings portal and then GNOME's setting; where neither says, it is dark.");

H1("Licence and acknowledgements");
P("AVAAudioAtlas is open source under the MIT licence, by Lonnie Watson.");
Bullets([
  "Its look and behaviour follow **Omarchy Radio Atlas** by Akshar Patel (github.com/AksharP5/omarchy-radio-atlas, MIT licence): the globe, its colours and motion, the way stations without a position are placed, the map files and the window's layout.",
  "Its sound comes from AVAOmarchyAMP's engine: OpenAL Soft (by Silk.NET), NLayer for MP3, NVorbis for Ogg Vorbis, a built-in FFmpeg (LGPL) for the rest, and yt-dlp when installed.",
  "Built with .NET 10 and Avalonia, with CommunityToolkit.Mvvm. The font is JetBrains Mono (SIL Open Font License).",
  "Stations from Radio Browser (radio-browser.info), a free, community-run directory. The station names in the pictures are real; the song title is made up.",
  "Map data, countries and US and Canadian states and provinces, from Natural Earth (naturalearthdata.com), in the public domain.",
  "Theme palettes are after Nord, Dracula, Solarized, Monokai, Gruvbox, One Dark, Tokyo Night and Catppuccin, whose authors publish them for anyone to use.",
  "`THIRD-PARTY-NOTICES.md` lists every licence.",
]);
// ───────────── the title page and contents ─────────────
const cover = fs.readFileSync(path.join(images, "playing.png"));
const coverW = 560, coverH = Math.round(coverW * cover.readUInt32BE(20) / cover.readUInt32BE(16));
const titlePage = [
  new Paragraph({ spacing: { before: 1000 }, children: [new TextRun({ text: "AVAAudioAtlas", font: FONT, size: 72, bold: true, color: INK })] }),
  new Paragraph({ spacing: { after: 240 }, border: { bottom: { style: BorderStyle.SINGLE, size: 12, color: ACCENT, space: 8 } }, children: [new TextRun({ text: "User Guide", font: FONT, size: 40, color: ACCENT })] }),
  new Paragraph({ spacing: { after: 120 }, children: [new TextRun({ text: "The world's live radio on a globe you can turn, for Windows, macOS and Linux: click a signal or a country, search, and listen.", size: 26, color: MUTED, italics: true })] }),
  new Paragraph({ spacing: { before: 360 }, alignment: AlignmentType.CENTER, children: [new ImageRun({ type: "png", data: cover, transformation: { width: coverW, height: coverH }, altText: { title: "AVAAudioAtlas playing", description: "The globe and the player in Omarchy's Tokyo Night theme", name: "cover" } })] }),
  new Paragraph({ spacing: { before: 480 }, children: [new TextRun({ text: `Version ${version}`, size: 24, bold: true, color: INK })] }),
  new Paragraph({ children: [new TextRun({ text: today, size: 22, color: MUTED })] }),
  new Paragraph({ children: [new PageBreak()] }),
  new Paragraph({ heading: HeadingLevel.HEADING_1, children: [new TextRun("Contents")] }),
  ...contents.map((c) => new Paragraph({
    spacing: { after: 80 },
    children: [new InternalHyperlink({ anchor: c.id, children: [new TextRun({ text: c.text, color: INK, size: 23 })] })],
  })),
];

const doc = new Document({
  creator: "AVAAudioAtlas",
  title: "AVAAudioAtlas User Guide",
  description: `User guide for AVAAudioAtlas ${version}`,
  styles: {
    default: { document: { run: { font: FONT, size: 22, color: INK } } },
    paragraphStyles: [
      { id: "Heading1", name: "Heading 1", basedOn: "Normal", next: "Normal", quickFormat: true, run: { font: FONT, size: 36, bold: true, color: ACCENT }, paragraph: { spacing: { before: 120, after: 200 }, keepNext: true, outlineLevel: 0 } },
      { id: "Heading2", name: "Heading 2", basedOn: "Normal", next: "Normal", quickFormat: true, run: { font: FONT, size: 28, bold: true, color: INK }, paragraph: { spacing: { before: 280, after: 120 }, keepNext: true, outlineLevel: 1 } },
      { id: "Heading3", name: "Heading 3", basedOn: "Normal", next: "Normal", quickFormat: true, run: { font: FONT, size: 23, bold: true, color: INK }, paragraph: { spacing: { before: 200, after: 80 }, keepNext: true, outlineLevel: 2 } },
    ],
  },
  numbering: { config: numberings },
  sections: [{
    properties: { page: { size: { width: 12240, height: 15840 }, margin: { top: 1440, right: 1440, bottom: 1440, left: 1440 } }, titlePage: true },
    headers: {
      default: new Header({ children: [new Paragraph({ alignment: AlignmentType.RIGHT, children: [new TextRun({ text: "AVAAudioAtlas · User Guide", size: 16, color: MUTED })] })] }),
      first: new Header({ children: [new Paragraph({ children: [] })] }),
    },
    footers: {
      default: new Footer({ children: [new Paragraph({ alignment: AlignmentType.CENTER, children: [new TextRun({ children: ["Page ", PageNumber.CURRENT, " of ", PageNumber.TOTAL_PAGES], size: 16, color: MUTED })] })] }),
      first: new Footer({ children: [new Paragraph({ children: [] })] }),
    },
    children: [...titlePage, ...body],
  }],
});

Packer.toBuffer(doc).then((buf) => {
  fs.writeFileSync(out, buf);
  console.log(`Wrote ${out}: ${chapter} chapters, ${figure} figures.`);
});
