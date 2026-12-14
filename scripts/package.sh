#!/usr/bin/env bash
# Builds ElementNoteMod and stages one mod folder per OS with that OS's
# ElementNote inside, the way UMM loads it from Mods/:
#   build/<os>/ElementNoteMod/   ElementNoteMod.dll, Info.json, AdofaiIpc.*.dll, ipc/, ElementNote/<os>/
#   build/ElementNoteMod-<os>.zip
#
#   ELEMENTNOTE_PACKAGE_PLATFORMS  "macos windows" (default: macos on a Mac)
#   ELEMENTNOTE_MAC_APP            a built ElementNote.app to use as it is
#   ELEMENTNOTE_WINDOWS_WEBVIEW   the matching ElementGameWebView.dll built on Windows
#   ELEMENTNOTE_WINDOWS_ZIP        the Windows portable zip (built on Windows)
#   ELEMENTNOTE_SKIP_APP=1         stage the mod without ElementNote
#   ELEMENT_REPO                   the Element checkout with ElementKit (default: ../impl-resourcepack)
set -euo pipefail

# shellcheck source=lib/app-builds.sh
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/lib/app-builds.sh"

platforms="${ELEMENTNOTE_PACKAGE_PLATFORMS:-}"
if [ -z "$platforms" ]; then
  is_macos || fail "Set ELEMENTNOTE_PACKAGE_PLATFORMS (macos, windows): only a Mac picks macos by itself."
  platforms=macos
fi

element="$(element_repo)"
require_dir "$element/ElementKit"
require_command dotnet
mod_only="$BUILD/mod/ElementNoteMod"
rm -rf "$mod_only"
dotnet build "$MOD/ElementNoteMod.csproj" --configuration Release --nologo \
  "-p:ElementRepo=$element" "-p:StagedModDir=$mod_only/"
for file in ElementNoteMod.dll Info.json AdofaiIpc.Contracts.dll AdofaiIpc.Loader.dll ipc/AdofaiIpc.Runtime.dll ipc/manifest.json; do
  require_file "$mod_only/$file"
done

for platform in $platforms; do
  staged="$BUILD/$platform/ElementNoteMod"
  # A kept app folder keeps its zip and file times, so the game does not
  # install an unchanged ElementNote again; everything else is staged fresh.
  mkdir -p "$staged"
  find "$staged" -mindepth 1 -maxdepth 1 ! -name ElementNote -exec rm -rf {} +
  cp -R "$mod_only/." "$staged/"
  mkdir -p "$staged/native"
  case "$platform" in
    macos)
      "$REPOSITORY/scripts/game-webview.sh"
      cp "$BUILD/native/libElementGameWebView.dylib" "$staged/native/"
      ;;
    windows)
      webview="${ELEMENTNOTE_WINDOWS_WEBVIEW:-$BUILD/native/ElementGameWebView.dll}"
      require_file "$webview"
      cp "$webview" "$staged/native/ElementGameWebView.dll"
      ;;
    *) fail "Unknown platform: $platform (use macos or windows)." ;;
  esac

  if [ "${ELEMENTNOTE_SKIP_APP:-0}" = "1" ]; then
    printf 'Warning: %s package without ElementNote (ELEMENTNOTE_SKIP_APP=1).\n' "$platform" >&2
    rm -rf "$staged/ElementNote"
  else
    case "$platform" in
      macos)
        ensure_mac_app
        stage_mac_app "$staged"
        ;;
      windows)
        [ -f "$(windows_app_zip)" ] ||
          fail "The Windows ElementNote archive is missing ($(windows_app_zip)). Build it on Windows with npm run app:build:windows, set ELEMENTNOTE_WINDOWS_ZIP to it, or set ELEMENTNOTE_SKIP_APP=1."
        stage_windows_app "$staged"
        ;;
      *) fail "Unknown platform: $platform (use macos or windows)." ;;
    esac
  fi

  archive="$BUILD/ElementNoteMod-$platform.zip"
  rm -f "$archive"
  (cd "$BUILD/$platform" && zip -qry "$archive" ElementNoteMod)
  printf 'Staged %s\n  %s\n' "$staged" "$archive"
done
