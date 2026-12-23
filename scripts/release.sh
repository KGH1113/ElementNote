#!/usr/bin/env bash
# release.sh [--yes]: publishes main as the GitHub release ElementNoteMod updates
# itself from and Element installs it from (docs/releasing.md). dev → pull request (CI) → main → CD
# builds ElementNote for macOS and Windows and the Windows in-game web layer →
# this script, on a Mac with the game: builds ElementNoteMod around those
# builds, packages both OSes, writes ElementNoteMod.update.json, uploads a
# draft, checks it and publishes it after asking (--yes does not ask).
set -euo pipefail

# shellcheck source=lib/common.sh
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/lib/common.sh"

# Element reads releases/latest/download/ElementNoteMod.update.json from this
# repository (Element/Infrastructure/ElementNoteMod/GitHubElementNoteModSource.cs).
RELEASE_REPOSITORY=KGH1113/ElementNote
MANIFEST="$BUILD/ElementNoteMod.update.json"
PACKAGES=("$BUILD/ElementNoteMod-macos.zip" "$BUILD/ElementNoteMod-windows.zip")
# What .github/workflows/cd.yml uploads for every main commit.
CD_WORKFLOW=cd.yml
CD_MAC_APP="element-note-macos-app"
CD_WINDOWS_APP="element-note-windows-portable"
CD_WINDOWS_WEBVIEW="element-game-webview-windows"
CD_BUILDS="$BUILD/release/cd"

confirmed=0
case "$#:${1:-}" in
  0:) ;;
  1:--yes) confirmed=1 ;;
  *) fail "Unknown arguments: $*. Use ./scripts/run.sh release [--yes]." ;;
esac

step() {
  printf '\n==> %s\n' "$*"
}

cd "$REPOSITORY"
version=""
tag=""
mac_app=""
windows_zip=""
windows_webview=""

# A release is main as GitHub has it, unchanged, at a version not yet released.
preflight() {
  local command origin slug repository branch element
  is_macos || fail "A release is made on a Mac with the game: it builds the macOS web layer and ElementNoteMod there."
  for command in git gh node curl dotnet ditto codesign zip unzip; do
    require_command "$command"
  done
  gh auth status >/dev/null 2>&1 || fail "gh is not signed in. Run: gh auth login"
  origin="$(git remote get-url origin 2>/dev/null)" ||
    fail "This checkout has no origin. Add the repository Element downloads from: git remote add origin https://github.com/$RELEASE_REPOSITORY.git"
  slug="$(printf '%s\n' "$origin" | sed -E 's#^(https://|ssh://git@|git@)github\.com[:/]##; s#\.git$##; s#/$##')"
  repository="$(gh repo view "$slug" --json nameWithOwner --jq .nameWithOwner 2>/dev/null)" ||
    fail "origin ($origin) is not a GitHub repository gh can read."
  [ "$repository" = "$RELEASE_REPOSITORY" ] ||
    fail "origin is $repository, but Element downloads ElementNoteMod from $RELEASE_REPOSITORY. Release from a checkout of $RELEASE_REPOSITORY."

  branch="$(git rev-parse --abbrev-ref HEAD)"
  [ "$branch" = main ] ||
    fail "Releases are made from main (now on $branch). Merge dev into main through a pull request, then run: git switch main && git pull --ff-only"
  [ -z "$(git status --porcelain)" ] ||
    fail "The working tree has changes. Commit or stash them so the release matches main exactly."
  git fetch --quiet origin main
  [ "$(git rev-parse HEAD)" = "$(git rev-parse origin/main)" ] ||
    fail "Local main differs from origin/main. Run: git pull --ff-only (and push anything that should be released)."

  version="$(node scripts/version.mjs check)"
  tag="v$version"
  if git rev-parse -q --verify "refs/tags/$tag" >/dev/null ||
    git ls-remote --exit-code --tags origin "refs/tags/$tag" >/dev/null 2>&1; then
    fail "$tag already exists. Bump the version on dev (./scripts/run.sh version set <x.y.z>) and merge it to main."
  fi
  if gh release view "$tag" --repo "$RELEASE_REPOSITORY" >/dev/null 2>&1; then
    fail "A release (or draft) for $tag already exists. Delete the draft (gh release delete $tag --repo $RELEASE_REPOSITORY) or bump the version."
  fi

  # Both packages always carry ElementNote; this shortcut would ship less.
  [ "${ELEMENTNOTE_SKIP_APP:-0}" != 1 ] || fail "Unset ELEMENTNOTE_SKIP_APP for a release."

  # Check the same shared files the mod, its launcher and its updater compile,
  # without blocking a release because of an unrelated local edit elsewhere.
  element="$(element_repo)"
  require_dir "$element/ElementKit"
  local game=Element/Infrastructure/Game source
  local inputs=(ElementKit Element/Directory.Build.props vendor/elementui scripts/SettingsGenerator
    Element/Configuration Element.Launcher Element.Updater "$game/KeyLimiter.projitems")
  require_file "$element/Element.Launcher/Launcher.projitems"
  require_file "$element/$game/KeyLimiter.projitems"
  while IFS= read -r source; do
    inputs+=("$game/$source")
  done < <(sed -n 's/.*MSBuildThisFileDirectory)\([^"]*\)".*/\1/p' "$element/$game/KeyLimiter.projitems")
  [ -z "$(git -C "$element" status --porcelain -- "${inputs[@]}")" ] ||
    fail "ElementKit, ElementUI, the shared key limiter or the shared updater has uncommitted changes ($element). Commit or stash them there, then release again."
  printf 'Releasing %s from %s, built against Element %s at %s\n' "$tag" "$(git rev-parse --short HEAD)" \
    "$(git -C "$element" rev-parse --abbrev-ref HEAD)" "$(git -C "$element" rev-parse --short HEAD)"
}

# cd_has_artifacts <run id> <artifact>...: the run still has all of them
# (artifacts expire after 90 days).
cd_has_artifacts() {
  local run="$1" names name
  shift
  names="$(gh api "repos/$RELEASE_REPOSITORY/actions/runs/$run/artifacts" \
    --jq '.artifacts[] | select(.expired | not) | .name')" || return 1
  for name in "$@"; do
    grep -Fxq "$name" <<<"$names" || return 1
  done
}

# The builds of the newest CD run of HEAD on main (the merge, or a manual run).
download_cd_builds() {
  local head runs id status conclusion run="" state="" artifacts app_version
  artifacts=("$CD_MAC_APP" "$CD_WINDOWS_APP" "$CD_WINDOWS_WEBVIEW")
  head="$(git rev-parse HEAD)"
  runs="$(gh run list --repo "$RELEASE_REPOSITORY" --workflow "$CD_WORKFLOW" --branch main --commit "$head" \
    --limit 20 --json databaseId,status,conclusion --jq '.[] | "\(.databaseId) \(.status) \(.conclusion)"')" ||
    fail "Could not list the CD runs of $RELEASE_REPOSITORY. Check that .github/workflows/$CD_WORKFLOW is on main."
  while read -r id status conclusion; do
    [ -n "$id" ] || continue
    if [ "$status" != completed ]; then
      state=running run="$id"
      break
    fi
    if [ "$conclusion" = success ] && cd_has_artifacts "$id" "${artifacts[@]}"; then
      state=ready run="$id"
      break
    fi
  done <<<"$runs"
  case "$state" in
    running)
      printf 'Waiting for CD run %s to finish…\n' "$run"
      gh run watch "$run" --repo "$RELEASE_REPOSITORY" --exit-status >/dev/null ||
        fail "CD run $run failed. See why with: gh run view $run --repo $RELEASE_REPOSITORY --log-failed"
      cd_has_artifacts "$run" "${artifacts[@]}" || fail "CD run $run finished without all of its builds (${artifacts[*]})."
      ;;
    ready) ;;
    *)
      fail "No CD run of ${head:0:7} on main has downloadable builds (they expire after 90 days). Start one with: gh workflow run $CD_WORKFLOW --repo $RELEASE_REPOSITORY --ref main"
      ;;
  esac
  printf 'Using the builds from CD run %s\n' "$run"

  rm -rf "${CD_BUILDS:?}"
  mkdir -p "$CD_BUILDS/macos" "$CD_BUILDS/windows" "$CD_BUILDS/webview"
  gh run download "$run" --repo "$RELEASE_REPOSITORY" --name "$CD_MAC_APP" --dir "$CD_BUILDS/macos"
  gh run download "$run" --repo "$RELEASE_REPOSITORY" --name "$CD_WINDOWS_APP" --dir "$CD_BUILDS/windows"
  gh run download "$run" --repo "$RELEASE_REPOSITORY" --name "$CD_WINDOWS_WEBVIEW" --dir "$CD_BUILDS/webview"

  # A ditto archive keeps the app's signature and modes, which artifacts drop.
  require_file "$CD_BUILDS/macos/ElementNote.app.zip"
  ditto -x -k "$CD_BUILDS/macos/ElementNote.app.zip" "$CD_BUILDS/macos"
  mac_app="$CD_BUILDS/macos/ElementNote.app"
  require_dir "$mac_app"
  codesign --verify --deep --strict "$mac_app" || fail "The macOS ElementNote from CD run $run has a broken signature: $mac_app"
  app_version="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$mac_app/Contents/Info.plist")"
  [ "$app_version" = "$version" ] || fail "The macOS ElementNote from CD run $run is $app_version, expected $version."

  windows_zip="$CD_BUILDS/windows/ElementNote-v$version-windows-x64-portable.zip"
  require_file "$windows_zip"
  # CD uploads the library only after it passed the smoke probe.
  windows_webview="$CD_BUILDS/webview/ElementGameWebView.dll"
  require_file "$windows_webview"
}

package_mod() {
  ELEMENTNOTE_PACKAGE_PLATFORMS="macos windows" \
    ELEMENTNOTE_MAC_APP="$mac_app" \
    ELEMENTNOTE_WINDOWS_ZIP="$windows_zip" \
    ELEMENTNOTE_WINDOWS_WEBVIEW="$windows_webview" \
    "$REPOSITORY/scripts/package.sh"
}

# Uploads a draft, checks the upload, and after confirmation publishes it as
# the latest release, the one Element reads.
publish() {
  local assets notes channel uploaded asset expected answer latest
  assets=("${PACKAGES[@]}" "$MANIFEST")
  for asset in "${assets[@]}"; do
    require_file "$asset"
  done
  notes=(--generate-notes)
  if [ -f "docs/releases/$version.md" ]; then
    notes=(--notes-file "docs/releases/$version.md")
  fi
  # GitHub's latest skips prereleases, so Element never installs a beta.
  channel=(--latest)
  case "$version" in
    *-*) channel=(--prerelease) ;;
  esac

  gh release create "$tag" "${assets[@]}" --repo "$RELEASE_REPOSITORY" --draft --target "$(git rev-parse HEAD)" \
    --title "ElementNote $version" "${notes[@]}" >/dev/null
  printf 'Uploaded draft %s\n' "$tag"

  uploaded="$(gh release view "$tag" --repo "$RELEASE_REPOSITORY" --json assets --jq '.assets[] | "\(.name) \(.size)"')"
  for asset in "${assets[@]}"; do
    expected="$(basename "$asset") $(wc -c <"$asset" | tr -d '[:space:]')"
    grep -Fxq "$expected" <<<"$uploaded" ||
      fail "The draft's $(basename "$asset") does not match the local file. Delete the draft (gh release delete $tag --repo $RELEASE_REPOSITORY) and run the release again."
  done
  printf 'Checked %s uploaded assets\n' "${#assets[@]}"

  if [ "$confirmed" != 1 ]; then
    printf 'Draft: https://github.com/%s/releases/tag/%s\n' "$RELEASE_REPOSITORY" "$tag"
    answer=""
    read -r -p "Publish $tag to every player now? [y/N] " answer || true
    case "$answer" in
      y | Y | yes) ;;
      *)
        printf 'Left %s as a draft. Publish later with: gh release edit %s --repo %s --draft=false %s\n' \
          "$tag" "$tag" "$RELEASE_REPOSITORY" "${channel[0]}"
        return 0
        ;;
    esac
  fi
  gh release edit "$tag" --repo "$RELEASE_REPOSITORY" --draft=false "${channel[@]}" >/dev/null
  printf 'Published %s\n' "$tag"

  if [ "${channel[0]}" = --prerelease ]; then
    printf 'Players get only the latest full release; testers install a prerelease by hand.\n'
    return 0
  fi
  # The URL Element reads; GitHub can take a moment to point it at the new release.
  latest="https://github.com/$RELEASE_REPOSITORY/releases/latest/download/$(basename "$MANIFEST")"
  for _ in 1 2 3 4 5 6 7 8 9 10; do
    if curl -fsSL "$latest" 2>/dev/null | cmp -s - "$MANIFEST"; then
      printf 'Players now get ElementNoteMod %s: %s\n' "$version" "$latest"
      return 0
    fi
    sleep 3
  done
  fail "$tag is published, but $latest does not serve its manifest ($version) yet. Check that $tag is marked Latest on GitHub."
}

step "Check main and the version"
preflight
step "Download the CD builds"
download_cd_builds
step "Build ElementNoteMod and package it for macOS and Windows"
package_mod
step "Write the update manifest"
node scripts/release-assets.mjs
step "Publish the release"
publish
