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

version="$(node "$here/scripts/mod-info.mjs" version)"
for file in Info.json ipc/manifest.json Runtime/state.json "Runtime/launchers/$version/ElementNoteMod.Launcher.dll" \
  "Runtime/versions/$version/ElementNoteMod.dll"; do
  [ -f "$staged/$file" ] || { echo "The staged mod is missing $file" >&2; exit 1; }
done
mkdir -p "$destination"
# The player's own files stay. Other versions go: a local install starts over.
rsync -a --delete --exclude /Settings.xml --exclude /UpdateSettings.json --exclude /Profiles "$staged/" "$destination/"
# A local build never replaces itself with a release. ELEMENTNOTE_INSTALL_UPDATABLE=1
# tries the updater on this install (docs/auto-update.md).
if [ "${ELEMENTNOTE_INSTALL_UPDATABLE:-0}" != 1 ]; then
  : >"$destination/Runtime/versions/$version/.development"
fi
echo "Installed ElementNoteMod $version at $destination"
