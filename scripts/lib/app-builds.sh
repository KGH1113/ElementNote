#!/usr/bin/env bash
# The ElementNote builds ElementNoteMod carries: the macOS app bundle (built here
# from the working tree) and the Windows portable archive (built on Windows). A
# build is current when the app sources it stamps are the ones it would be
# built from now.

if [ "${ELEMENTNOTE_APP_BUILDS_LOADED:-0}" = "1" ]; then
  return 0
fi
ELEMENTNOTE_APP_BUILDS_LOADED=1

# shellcheck source=common.sh
source "${BASH_SOURCE[0]%/*}/common.sh"

MAC_APP="${ELEMENTNOTE_MAC_APP:-$APP/src-tauri/target/release/bundle/macos/ElementNote.app}"
MAC_APP_STAMP="$MAC_APP.sources"
# Inputs of an app build besides app/ itself.
APP_SOURCE_PATHS=(app package.json package-lock.json)

app_version() {
  sed -n 's/^[[:space:]]*"version"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' "$APP/package.json" | head -n 1
}

windows_app_zip() {
  printf '%s\n' "${ELEMENTNOTE_WINDOWS_ZIP:-$APP/dist/portable/ElementNote-v$(app_version)-windows-x64-portable.zip}"
}

# The app sources as they are on disk, committed or not. A scratch copy of
# git's index hashes only the files that changed.
app_worktree_stamp() {
  local index tree path
  index="$(mktemp -d)"
  cp "$(git -C "$REPOSITORY" rev-parse --absolute-git-dir)/index" "$index/index"
  if ! tree="$(cd "$REPOSITORY" &&
    GIT_INDEX_FILE="$index/index" git add -A -- "${APP_SOURCE_PATHS[@]}" &&
    GIT_INDEX_FILE="$index/index" git write-tree)"; then
    rm -rf "$index"
    return 1
  fi
  rm -rf "$index"
  for path in "${APP_SOURCE_PATHS[@]}"; do
    git -C "$REPOSITORY" rev-parse "$tree:$path"
  done | shasum -a 256 | cut -d ' ' -f 1
}

# ensure_mac_app: a macOS app built from the app sources as they are now. The
# last build is reused until they change; ELEMENTNOTE_MAC_APP is used as it is.
ensure_mac_app() {
  local stamp
  if [ -n "${ELEMENTNOTE_MAC_APP:-}" ]; then
    require_dir "$MAC_APP"
    printf 'Using the macOS ElementNote at %s\n' "$MAC_APP"
    return 0
  fi
  stamp="$(app_worktree_stamp)"
  if [ -e "$MAC_APP" ] && [ -f "$MAC_APP_STAMP" ] && [ "$(cat "$MAC_APP_STAMP")" = "$stamp" ]; then
    printf 'The macOS ElementNote is already built from the current sources: %s\n' "$MAC_APP"
    return 0
  fi
  is_macos || fail "The macOS ElementNote is built with Xcode tools. Run this on macOS, or set ELEMENTNOTE_MAC_APP to a built ElementNote.app."
  require_command npm
  [ -d "$REPOSITORY/node_modules" ] || fail "npm packages are missing. Run ./scripts/run.sh app-deps first."
  printf 'Building the macOS ElementNote: its sources changed since the last build. This takes a few minutes.\n'
  (cd "$REPOSITORY" && npm run app:build:mac)
  require_dir "$MAC_APP"
  # The stamp is from before the build, so edits made meanwhile build again.
  printf '%s\n' "$stamp" >"$MAC_APP_STAMP"
}

# stage_mac_app <mod folder>: ditto keeps the executable bit and code signature
# through the zip; the mod unpacks it with ditto as well. An unchanged app keeps
# its old zip, so the mod does not install it again.
stage_mac_app() {
  local destination="$1/ElementNote/macos" temporary
  require_command ditto
  require_dir "$MAC_APP"
  mkdir -p "$destination"
  temporary="$(mktemp "$destination/.ElementNote.app.zip.XXXXXX")"
  ditto -c -k --keepParent "$MAC_APP" "$temporary"
  if cmp -s "$temporary" "$destination/ElementNote.app.zip"; then
    rm -f "$temporary"
  else
    chmod 644 "$temporary"
    mv -f "$temporary" "$destination/ElementNote.app.zip"
  fi
}

# stage_windows_app <mod folder>: the portable archive holds one folder with
# element-note.exe and its notices.
stage_windows_app() {
  local destination="$1/ElementNote/windows" archive unpacked folder
  archive="$(windows_app_zip)"
  require_command unzip
  require_file "$archive"
  unpacked="$(mktemp -d)"
  # Windows PowerShell's Compress-Archive writes backslash separators; unzip
  # converts them and reports that warning with exit status 1.
  unzip -q "$archive" -d "$unpacked" || [ "$?" -eq 1 ]
  folder="$(dirname "$(find "$unpacked" -name element-note.exe -type f | head -n 1)")"
  if [ ! -f "$folder/element-note.exe" ]; then
    rm -rf "$unpacked"
    fail "The ElementNote archive has no element-note.exe: $archive"
  fi
  rm -rf "$destination"
  mkdir -p "$destination"
  # Kept file times keep the mod's install stamp, so a repeat install of the
  # same app does not copy it again.
  cp -Rp "$folder/." "$destination/"
  rm -rf "$unpacked"
}
