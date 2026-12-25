#!/usr/bin/env bash
# Builds the user guide: the pictures (from the app, through the tests), then the Word document and its PDF.
#   docs/manual/build.sh            pictures, .docx and .pdf
#   docs/manual/build.sh --no-shots reuse the pictures in images/
# Needs the .NET 10 SDK, Node with docx (npm install here), ImageMagick and LibreOffice.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
repo="$(cd "$here/../.." && pwd)"
images="$here/images"
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$repo/src/AudioAtlas.App/AudioAtlas.App.csproj")"
out="$here/AVAAudioAtlas-User-Guide"

if [[ "${1:-}" != "--no-shots" ]]; then
  mkdir -p "$images"
  MANUAL_SHOTS="$images" dotnet test "$repo/tests/AudioAtlas.Tests" --filter "FullyQualifiedName~WindowTests" -v q
  # The player panel, cut from the window (1180 x 760: the right-hand column from x 790, the player from y 611).
  magick "$images/playing.png" -crop 390x149+790+611 +repage "$images/player-panel.png"
  # The Output button with its list open, from the same corner.
  magick "$images/output-menu.png" -crop 390x170+790+590 +repage "$images/output-menu-crop.png"
  mv "$images/output-menu-crop.png" "$images/output-menu.png"
  # The "out to lunch" card, cut from the window (centred in 1180 x 760, its border included).
  magick "$images/outage.png" -crop 424x362+378+199 +repage "$images/outage-card.png"
  # The theme gallery: System (Omarchy's Tokyo Night here) and eleven built-in themes, each named in
  # its corner, three to a row. The full-size pictures of the extra themes are only for this.
  font="$(fc-match -f '%{file}' monospace)"
  tiles=()
  for t in playing:System dracula:Dracula nord:Nord solarized-dark:"Solarized Dark" monokai:Monokai one-dark:"One Dark" \
           high-contrast-dark:"High Contrast Dark" light:Light catppuccin-latte:"Catppuccin Latte" gruvbox-light:"Gruvbox Light" \
           sepia:Sepia high-contrast-light:"High Contrast Light"; do
    file="${t%%:*}"; label="${t#*:}"
    src="$images/theme-$file.png"; [[ "$file" == playing ]] && src="$images/playing.png"
    magick "$src" -resize 40% -gravity northwest -fill white -undercolor '#000000b0' -font "$font" -pointsize 13 \
      -annotate +8+8 " $label " "$images/tile-$file.png"
    tiles+=("$images/tile-$file.png")
  done
  magick montage "${tiles[@]}" -tile 3x -geometry +4+4 -background '#101014' "$images/themes.png"
  rm -f "${tiles[@]}"
  for f in dracula solarized-dark tokyo-night high-contrast-dark sepia light monokai one-dark high-contrast-light; do rm -f "$images/theme-$f.png"; done
fi

[[ -d "$here/node_modules/docx" ]] || (cd "$here" && npm install --silent)
(cd "$here" && node build.js "$version" "$out.docx")
zip -d "$out.docx" '*/' >/dev/null 2>&1 || true
soffice --headless --convert-to pdf --outdir "$here" "$out.docx" >/dev/null
echo "Wrote $out.docx and $out.pdf (version $version)."
