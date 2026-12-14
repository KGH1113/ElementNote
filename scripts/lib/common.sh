#!/usr/bin/env bash
# Paths and small guards every script here shares.

if [ "${ELEMENTNOTE_COMMON_LOADED:-0}" = "1" ]; then
  return 0
fi
ELEMENTNOTE_COMMON_LOADED=1

REPOSITORY="$(cd "${BASH_SOURCE[0]%/*}/../.." && pwd)"
APP="$REPOSITORY/app"
MOD="$REPOSITORY/mod"
BUILD="$REPOSITORY/build"
STAGED_MOD="$BUILD/ElementNoteMod"
export REPOSITORY APP MOD BUILD STAGED_MOD

fail() {
  printf 'Error: %s\n' "$*" >&2
  exit 1
}

is_macos() {
  [ "$(uname -s)" = Darwin ]
}

require_command() {
  command -v "$1" >/dev/null 2>&1 || fail "$1 is not installed."
}

require_dir() {
  [ -d "$1" ] || fail "Missing folder: $1"
}

require_file() {
  [ -f "$1" ] || fail "Missing file: $1"
}

# The Element checkout that provides ElementKit and ElementUI for the mod build.
element_repo() {
  printf '%s\n' "${ELEMENT_REPO:-$(cd "$REPOSITORY/.." && pwd)/impl-resourcepack}"
}
