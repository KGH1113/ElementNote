#!/usr/bin/env bash
# Builds the macOS in-game web layer (native/game-webview) into
# build/native/libElementGameWebView.dylib. The Windows DLL builds on Windows:
# scripts/windows/game-webview.ps1.
set -euo pipefail

# shellcheck source=lib/common.sh
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/lib/common.sh"

is_macos || fail "The macOS web layer builds on macOS; on Windows use scripts/windows/game-webview.ps1."
require_command xcrun
require_command codesign
require_file "$REPOSITORY/native/game-webview/GameWebView.mm"

output_dir="$BUILD/native"
output="$output_dir/libElementGameWebView.dylib"
mkdir -p "$output_dir"
temporary="$(mktemp "$output_dir/.libElementGameWebView.dylib.XXXXXX")"
trap 'rm -f "$temporary"' EXIT

xcrun clang++ -std=c++17 -fobjc-arc -fvisibility=hidden -dynamiclib \
  -arch arm64 -arch x86_64 -mmacosx-version-min=11.0 -O2 -Wall -Wextra -Werror \
  -framework AppKit -framework WebKit -framework QuartzCore \
  -Wl,-install_name,@rpath/libElementGameWebView.dylib \
  "$REPOSITORY/native/game-webview/GameWebView.mm" \
  -o "$temporary"
codesign --force --sign - "$temporary"
mv -f "$temporary" "$output"
printf 'Built %s\n' "$output"

if [[ "${1:-}" = --check ]]; then
  codesign --verify --strict "$output"
  smoke="$(mktemp "$output_dir/.GameWebViewSmoke.XXXXXX")"
  trap 'rm -f "$smoke"' EXIT
  xcrun clang++ -std=c++17 -fobjc-arc -mmacosx-version-min=11.0 -O2 -Wall -Wextra -Werror \
    -framework AppKit -framework WebKit -framework QuartzCore \
    "$REPOSITORY/native/game-webview/GameWebViewSmoke.mm" -o "$smoke"
  "$smoke" "$output"
fi
