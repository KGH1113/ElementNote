#!/usr/bin/env bash
# One entry for building, checking and packaging ElementNote and ElementNoteMod.
set -euo pipefail

SCRIPTS="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

usage() {
  cat <<'EOF'
Usage: ./scripts/run.sh <command> [args...]

ElementNote (app/)
  app-deps            Install locked npm packages and fetch Rust crates
  app-dev             Open ElementNote with live frontend updates
  app-check           Frontend checks (SDK, types, lint, format, tests) and Rust check, tests, clippy
  app-test [filter]   Frontend unit tests
  app-native-test [filter]  Rust tests
  app-render-test     Isolated native render fixtures (macOS, no live input)
  app-build           Build the frontend and the Rust backend without bundling
  app-bundle          Build the macOS ElementNote.app (release), reused until its sources change

ElementNoteMod (mod/)
  mod-build           Build ElementNoteMod, its launcher and updater against Element's sources (ELEMENT_REPO)
  mod-test            Check the mod's commands, profiles, renders and updates without starting ADOFAI
  update-check [name] Start the mod through UMM without the game: updates, rollbacks and bad networks
  game-webview        Build the macOS in-game web layer (native/game-webview)
  native-webview-check  Run the standalone macOS web layer checks
  ui-check            Preview the viewer in Element's layout editor
  package             Stage build/<os>/ElementNoteMod with ElementNote inside, and zip it

Release (docs/releasing.md)
  release [--yes]     On main: package CD's builds of this commit with ElementNoteMod for macOS and
                      Windows and publish GitHub release v<version>; asks before publishing
  release-assets [macos=<zip>] [windows=<zip>]
                      Check both packages (default build/ElementNoteMod-<os>.zip) and write
                      build/ElementNoteMod.update.json, the manifest Element downloads

  version [check|set <x.y.z>]  The one version ElementNote and ElementNoteMod share
  audit               No upstream DM Note identity, removed files or broken Markdown links

Installing into the game: ./install.sh
EOF
}

command_name="${1:-}"
shift || true
case "$command_name" in
  app-*) exec "$SCRIPTS/app.sh" "$command_name" "$@" ;;
  mod-build)
    # shellcheck source=lib/mod-layout.sh
    source "$SCRIPTS/lib/mod-layout.sh"
    build_mod "$BUILD/mod/ElementNoteMod" "$@"
    ;;
  mod-test)
    # shellcheck source=lib/common.sh
    source "$SCRIPTS/lib/common.sh"
    exec dotnet run --project "$REPOSITORY/tools/mod-tests/ElementNoteMod.Tests.csproj" --configuration Release "-p:ElementRepo=$(element_repo)" "$@"
    ;;
  game-webview) exec "$SCRIPTS/game-webview.sh" "$@" ;;
  native-webview-check) exec "$SCRIPTS/game-webview.sh" --check ;;
  update-check) exec "$SCRIPTS/../tools/update-check/run.sh" "$@" ;;
  ui-check) exec bash "$SCRIPTS/../tools/ui-preview/run.sh" ;;
  package) exec "$SCRIPTS/package.sh" "$@" ;;
  release) exec "$SCRIPTS/release.sh" "$@" ;;
  release-assets) exec node "$SCRIPTS/release-assets.mjs" "$@" ;;
  version) exec node "$SCRIPTS/version.mjs" "$@" ;;
  audit) exec node "$SCRIPTS/audit.mjs" "$@" ;;
  "" | -h | --help | help) usage ;;
  *)
    printf 'Unknown command: %s\n\n' "$command_name" >&2
    usage >&2
    exit 2
    ;;
esac
