#!/usr/bin/env bash
set -Eeuo pipefail
ROOT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"; SCRIPT_DIR="$ROOT_DIR"
source "$ROOT_DIR/scripts/linux-path-fix.sh"
rm -rf ./src/bin/live_release_backup
if [[ -d ./src/bin/live_release ]]; then mv ./src/bin/live_release ./src/bin/live_release_backup; fi
rm -f ./src/bin/must_rebuild ./src/bin/last_build
dotnet build src/Studio.Server.csproj --configuration Debug -o ./src/bin/live_release
export ASPNETCORE_ENVIRONMENT="Production"; export ASPNETCORE_URLS="http://*:7801"
./src/bin/live_release/SwarmUI "$@"; exitcode=$?
if [[ $exitcode == 42 ]]; then exec "$ROOT_DIR/scripts/launch-linux-dev.sh" "$@"; elif [[ $exitcode != 0 ]]; then exit "$exitcode"; fi
