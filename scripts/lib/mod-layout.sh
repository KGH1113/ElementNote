#!/usr/bin/env bash
# The installed mod (docs/auto-update.md): the player's files at the root, the
# launcher UMM starts under Runtime/launchers/<v>/, and everything a version
# runs from under Runtime/versions/<v>/. Packages and local installs share it.

if [ "${ELEMENTNOTE_MOD_LAYOUT_LOADED:-0}" = "1" ]; then
  return 0
fi
ELEMENTNOTE_MOD_LAYOUT_LOADED=1

# shellcheck source=common.sh
source "${BASH_SOURCE[0]%/*}/common.sh"

# ADOFAI-IPC finds a runtime at Mods/<mod>/ipc, and Element 2.0 installs
# ElementNoteMod only when these are at the root of its package.
IPC_BUNDLE=(AdofaiIpc.Contracts.dll AdofaiIpc.Loader.dll ipc/AdofaiIpc.Runtime.dll ipc/manifest.json)

mod_version() {
  node "$REPOSITORY/scripts/mod-info.mjs" version
}

# mod_version_dir <mod folder>: this build's version folder inside it.
mod_version_dir() {
  printf '%s/Runtime/versions/%s\n' "$1" "$(mod_version)"
}

# build_mod <folder> [dotnet arguments]: the mod, the launcher UMM starts and
# the updater the launcher runs, built into <folder> with the IPC bundle.
build_mod() {
  local destination="$1" element project
  shift
  element="$(element_repo)"
  require_command dotnet
  require_command node
  require_dir "$element/ElementKit"
  require_file "$element/Element.Launcher/Launcher.projitems"
  for project in "$MOD/ElementNoteMod.csproj" \
    "$REPOSITORY/updates/launcher/ElementNoteMod.Launcher.csproj" \
    "$REPOSITORY/updates/updater/ElementNoteMod.Updater.csproj"; do
    dotnet build "$project" --configuration Release --nologo \
      "-p:ElementRepo=$element" "-p:StagedModDir=$destination/" "$@"
  done
}

# stage_mod_root <mod folder>: what starts the version folder already in it.
stage_mod_root() {
  local destination="$1" version runtime file
  version="$(mod_version)"
  runtime="$(mod_version_dir "$destination")"
  mkdir -p "$destination/Runtime/launchers/$version" "$destination/ipc"
  cp "$runtime/ElementNoteMod.Launcher.dll" "$destination/Runtime/launchers/$version/"
  for file in "${IPC_BUNDLE[@]}"; do
    cp "$runtime/$file" "$destination/$file"
  done
  node "$REPOSITORY/scripts/mod-info.mjs" launcher "$destination/Info.json"
  node "$REPOSITORY/scripts/mod-info.mjs" state "$destination/Runtime/state.json"
}
