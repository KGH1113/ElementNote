#!/usr/bin/env bash
set -euo pipefail
repo="$(cd "$(dirname "$0")/../.." && pwd)"
element="${ELEMENT_REPO:-$repo/../impl-resourcepack}"
# shellcheck source=/dev/null # Element's checkout, not part of this repository
source "$element/scripts/lib/context.sh"
output="$repo/build/ui-preview"
project="$output/project"
fixture="$project/Assets/GeneratedSettingsPreview"
mkdir -p "$project"
mkdir "$output/lock" || exit 1
trap 'rmdir "$output/lock"' EXIT
for part in Assets Packages ProjectSettings; do
  if [[ ! -d "$project/$part" ]]; then
    cp -R "$element/Element.Unity/$part" "$project/"
  fi
done
if [[ ! -d "$project/Library" && -d "${UNITY_PREVIEW_CACHE:-$element/Element.Unity/Library}" ]]; then
  cp -cR "${UNITY_PREVIEW_CACHE:-$element/Element.Unity/Library}" "$project/Library"
fi
rm -rf "$fixture"
mkdir -p "$fixture/Editor"
node "$element/scripts/ui-preview/prepare.mjs" "$element" "$fixture"
node "$repo/tools/ui-preview/prepare.mjs" "$repo" "$fixture" "$ADOFAI_MANAGED"
VIEWER_OUT="$output" "$UNITY_EXE" -batchmode -quit -projectPath "$project" \
  -executeMethod Element.Editor.SettingsPreview.RenderViewer -logFile "$output/editor.log"
grep VIEWER_PREVIEW_OK "$output/editor.log"
