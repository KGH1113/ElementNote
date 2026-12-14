#!/usr/bin/env bash
# app.sh <app-command> [args...]: the ElementNote commands of run.sh. Frontend
# steps are the app's npm scripts, so npm and run.sh do the same thing.
set -euo pipefail

# shellcheck source=lib/app-builds.sh
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/lib/app-builds.sh"
CARGO_MANIFEST=(--manifest-path src-tauri/Cargo.toml)
cd "$APP"

native_check() {
  cargo check --offline "${CARGO_MANIFEST[@]}"
  cargo test --offline "${CARGO_MANIFEST[@]}"
  cargo clippy --offline "${CARGO_MANIFEST[@]}" --all-targets -- -D warnings
}

command_name="${1:-}"
shift || true
case "$command_name" in
  app-deps)
    (cd "$REPOSITORY" && npm ci --no-audit --no-fund)
    cargo fetch "${CARGO_MANIFEST[@]}"
    ;;
  app-dev)
    npm run tauri:dev -- "$@"
    ;;
  app-check)
    npm run check
    native_check
    ;;
  app-test)
    if [ "$#" -eq 0 ]; then
      npm run test
    else
      npm exec -- vitest run "$@"
    fi
    ;;
  app-native-test)
    cargo test --offline "${CARGO_MANIFEST[@]}" "$@"
    ;;
  app-render-test)
    node scripts/verify-render-native.mjs
    ;;
  app-build)
    npm run build
    cargo build --offline "${CARGO_MANIFEST[@]}"
    ;;
  app-bundle)
    ensure_mac_app
    ;;
  *)
    printf 'Unknown ElementNote command: %s\n' "$command_name" >&2
    exit 2
    ;;
esac
