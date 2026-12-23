#!/usr/bin/env bash
# Builds ElementNoteMod and stages one mod folder per OS with that OS's
# ElementNote inside, laid out as a fresh install in Mods/ (docs/auto-update.md):
#   build/<os>/ElementNoteMod/   Info.json, AdofaiIpc.*.dll, ipc/, Runtime/{state.json,launchers/<v>/,versions/<v>/}
#   build/ElementNoteMod-<os>.zip
#
#   ELEMENTNOTE_PACKAGE_PLATFORMS  "macos windows" (default: macos on a Mac)
#   ELEMENTNOTE_MAC_APP            a built ElementNote.app to use as it is
#   ELEMENTNOTE_WINDOWS_WEBVIEW   the matching ElementGameWebView.dll built on Windows
#   ELEMENTNOTE_WINDOWS_ZIP        the Windows portable zip (built on Windows)
#   ELEMENTNOTE_SKIP_APP=1         stage the mod without ElementNote
#   ELEMENT_REPO                   the Element checkout with ElementKit (default: ../impl-resourcepack)
set -euo pipefail

SCRIPTS="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
# shellcheck source=lib/app-builds.sh
source "$SCRIPTS/lib/app-builds.sh"
# shellcheck source=lib/mod-layout.sh
source "$SCRIPTS/lib/mod-layout.sh"

platforms="${ELEMENTNOTE_PACKAGE_PLATFORMS:-}"
if [ -z "$platforms" ]; then
  is_macos || fail "Set ELEMENTNOTE_PACKAGE_PLATFORMS (macos, windows): only a Mac picks macos by itself."
  platforms=macos
fi

# What both OSes run: one version folder without its web layer and ElementNote.
mod_only="$BUILD/mod/ElementNoteMod"
rm -rf "$mod_only"
build_mod "$mod_only"
for file in ElementNoteMod.dll ElementNoteMod.Launcher.dll ElementNoteMod.Updater.dll Info.json "${IPC_BUNDLE[@]}"; do
  require_file "$mod_only/$file"
done

for platform in $platforms; do
  staged="$BUILD/$platform/ElementNoteMod"
  version_dir="$(mod_version_dir "$staged")"
  rm -rf "$staged"
  mkdir -p "$version_dir/native"
  cp -R "$mod_only/." "$version_dir/"
  case "$platform" in
    macos)
      "$REPOSITORY/scripts/game-webview.sh"
      cp "$BUILD/native/libElementGameWebView.dylib" "$version_dir/native/"
      ;;
    windows)
      webview="${ELEMENTNOTE_WINDOWS_WEBVIEW:-$BUILD/native/ElementGameWebView.dll}"
      require_file "$webview"
      cp "$webview" "$version_dir/native/ElementGameWebView.dll"
      ;;
    *) fail "Unknown platform: $platform (use macos or windows)." ;;
  esac

  if [ "${ELEMENTNOTE_SKIP_APP:-0}" = "1" ]; then
    printf 'Warning: %s package without ElementNote (ELEMENTNOTE_SKIP_APP=1).\n' "$platform" >&2
  else
    # Kept beside the staged mod with its zip and file times, so the game does
    # not install an unchanged ElementNote again.
    app="$BUILD/$platform/app"
    case "$platform" in
      macos)
        ensure_mac_app
        stage_mac_app "$app"
        ;;
      windows)
        [ -f "$(windows_app_zip)" ] ||
          fail "The Windows ElementNote archive is missing ($(windows_app_zip)). Build it on Windows with npm run app:build:windows, set ELEMENTNOTE_WINDOWS_ZIP to it, or set ELEMENTNOTE_SKIP_APP=1."
        stage_windows_app "$app"
        ;;
      *) fail "Unknown platform: $platform (use macos or windows)." ;;
    esac
    cp -Rp "$app/ElementNote" "$version_dir/"
  fi
  stage_mod_root "$staged"

  archive="$BUILD/ElementNoteMod-$platform.zip"
  rm -f "$archive"
  (cd "$BUILD/$platform" && zip -qry "$archive" ElementNoteMod)
  printf 'Staged %s\n  %s\n' "$staged" "$archive"
done
