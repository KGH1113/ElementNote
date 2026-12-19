#!/usr/bin/env bash
# Packages ElementNoteMod for this Mac and installs it into the game's Mods
# folder. ElementNoteMod uses the ElementKit and ElementUI that Element ships,
# so it never installs its own ElementKit.dll or ElementUI.Core.dll.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
adofai="${ADOFAI_DIR:-$HOME/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice}"
destination="$adofai/Mods/ElementNoteMod"
staged="$here/build/macos/ElementNoteMod"

if pgrep -x ADanceOfFireAndIce >/dev/null; then
  echo "The game is running; close it before installing ElementNoteMod." >&2
  exit 1
fi
[ -d "$adofai/Mods" ] || { echo "No Mods folder at $adofai. Set ADOFAI_DIR to the game folder." >&2; exit 1; }

ELEMENTNOTE_PACKAGE_PLATFORMS=macos "$here/scripts/package.sh"

for file in ElementNoteMod.dll Info.json ipc/manifest.json; do
  [ -f "$staged/$file" ] || { echo "The staged mod is missing $file" >&2; exit 1; }
done
mkdir -p "$destination"
# Settings.xml and Profiles stay: they are the player's.
rsync -a --delete --exclude Settings.xml --exclude Profiles "$staged/" "$destination/"
rm -f "$destination/ElementKit.dll" "$destination/ElementUI.Core.dll"
echo "Installed ElementNoteMod at $destination"
