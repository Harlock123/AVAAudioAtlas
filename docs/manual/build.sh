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
  # The player panel, cut from the window (1180 x 760: the right-hand column from x 790, the player from y 645).
  magick "$images/playing.png" -crop 390x115+790+645 +repage "$images/player-panel.png"
  # Three themes side by side, for the README.
  magick "$images/theme-catppuccin-latte.png" "$images/theme-nord.png" "$images/theme-gruvbox-light.png" -resize 50% +append "$images/themes.png"
fi

[[ -d "$here/node_modules/docx" ]] || (cd "$here" && npm install --silent)
(cd "$here" && node build.js "$version" "$out.docx")
zip -d "$out.docx" '*/' >/dev/null 2>&1 || true
soffice --headless --convert-to pdf --outdir "$here" "$out.docx" >/dev/null
echo "Wrote $out.docx and $out.pdf (version $version)."
