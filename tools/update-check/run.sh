#!/usr/bin/env bash
# Starts ElementNoteMod through UnityModManager again and again without the
# game (docs/auto-update.md): the launcher and updater built from here, a
# local server in place of GitHub, and Unity's Mono, which the game runs on.
# A launcher that is out can't be rolled back, so run this before a release
# that changes it.
#
#   ./scripts/run.sh update-check [part of a scenario's name...]
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=../../scripts/lib/mod-layout.sh
source "$here/../../scripts/lib/mod-layout.sh"
element="$(element_repo)"
# shellcheck source=/dev/null # Element's checkout, not part of this repository
source "$element/scripts/lib/context.sh"

is_macos || fail "The update check runs on a Mac with the game and Unity."
unity="${UNITY_EXE%/MacOS/Unity}"
mono="$(find "$unity" -path '*MonoBleedingEdge/bin/mono' -type f 2>/dev/null | head -n 1)"
[ -n "$mono" ] || fail "No Mono in $UNITY_EXE. Set UNITY_EXE to the Unity editor Element uses."
require_command zip
require_command unzip

output="$BUILD/update-check"
rm -rf "$output"
mkdir -p "$output/umm"
build_mod "$output/version" >"$output/build.log" || {
  cat "$output/build.log" >&2
  fail "The mod didn't build."
}
for project in Launch StandIn; do
  dotnet build "$here/$project.csproj" --configuration Release --nologo --output "$output/$project" \
    "-p:ElementRepo=$element" >>"$output/build.log" || {
    cat "$output/build.log" >&2
    fail "$project didn't build."
  }
done
cp "$output/StandIn/ElementNoteMod.dll" "$output/version/"
# UMM writes its log beside itself. A copy keeps the game's own log out of this.
for file in UnityModManager.dll dnlib.dll 0Harmony.dll; do
  cp "$(dirname "$UNITY_MOD_MANAGER_DLL")/$file" "$output/umm/"
done
# The zip code of the game's Mono lives in a library the editor keeps elsewhere.
sed -e "s|\$mono_libdir|${mono%/bin/mono}/lib|g" \
  -e "s|target=\"libMonoPosixHelper.dylib\"|target=\"$unity/Frameworks/libMonoPosixHelper.dylib\"|" \
  "${mono%/bin/mono}/etc/mono/config" >"$output/mono.config"

exec node "$here/run.mjs" "$output" "$mono" "$ADOFAI_MANAGED" "$@"
