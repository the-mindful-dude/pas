#!/usr/bin/env bash
set -Eeuo pipefail
source "$SCRIPT_DIR/scripts/linux-path-fix.sh"
if [[ "$DOTNET_ROOT" == "$SCRIPT_DIR/.dotnet" || "$DOTNET_ROOT" == "$HOME/.dotnet" ]] && ! dotnet --list-sdks 2>/dev/null | grep -q "^10\.0"; then
 echo "Installing required .NET 10 SDK..."; "$SCRIPT_DIR/scripts/linux-dotnet-install.sh" "$DOTNET_ROOT"
fi
mkdir -p "$SCRIPT_DIR/src/bin"
if [[ -f "$SCRIPT_DIR/src/bin/always_pull" ]]; then echo "Pulling latest changes..."; git -C "$SCRIPT_DIR" pull; fi
if [[ -d "$SCRIPT_DIR/.git" || -f "$SCRIPT_DIR/.git" ]]; then
 cur_head=$(git -C "$SCRIPT_DIR" rev-parse HEAD); built_head=$(cat "$SCRIPT_DIR/src/bin/last_build" 2>/dev/null || true)
 if [[ "$cur_head" != "$built_head" ]]; then printf "\nWARNING: source changed since previous build; rebuilding.\n\n"; touch "$SCRIPT_DIR/src/bin/must_rebuild"; fi
else echo "WARNING: PAS was not cloned from Git; update checks are unavailable."; fi
if [[ -f "$SCRIPT_DIR/src/bin/must_rebuild" ]]; then
 echo "Rebuilding..."
 if [[ -d "$SCRIPT_DIR/src/bin/live_release" ]]; then rm -rf "$SCRIPT_DIR/src/bin/live_release_backup"; mv "$SCRIPT_DIR/src/bin/live_release" "$SCRIPT_DIR/src/bin/live_release_backup"; fi
 rm -rf "$SCRIPT_DIR/src/bin/extensions"; rm -f "$SCRIPT_DIR/src/bin/must_rebuild"
fi
if [[ ! -f "$SCRIPT_DIR/src/bin/live_release/SwarmUI.dll" ]]; then
 dotnet build "$SCRIPT_DIR/src/Studio.Server.csproj" --configuration Release -o "$SCRIPT_DIR/src/bin/live_release"
 git -C "$SCRIPT_DIR" rev-parse HEAD > "$SCRIPT_DIR/src/bin/last_build"
fi
if [[ ! -f "$SCRIPT_DIR/src/bin/live_release/SwarmUI.dll" && -f "$SCRIPT_DIR/src/bin/live_release_backup/SwarmUI.dll" ]]; then
 echo "Build failed; restoring previous release."; rm -rf "$SCRIPT_DIR/src/bin/live_release"; mv "$SCRIPT_DIR/src/bin/live_release_backup" "$SCRIPT_DIR/src/bin/live_release"
fi
export ASPNETCORE_ENVIRONMENT="Production"; export ASPNETCORE_URLS="http://*:7801"
