#!/usr/bin/env bash
set -Eeuo pipefail
ROOT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"; SCRIPT_DIR="$ROOT_DIR"
source "$ROOT_DIR/scripts/linux-build-logic.sh"
FORWARD_RESTART=""
if [[ "${1:-}" == "--forward_restart" ]]; then FORWARD_RESTART="true"; shift; fi
./src/bin/live_release/SwarmUI "$@"; exitcode=$?
if [[ $exitcode == 42 ]]; then
 if [[ "$FORWARD_RESTART" == "true" ]]; then exit 42; else exec "$ROOT_DIR/scripts/launch-linux.sh" "$@"; fi
elif [[ $exitcode != 0 ]]; then exit "$exitcode"; fi
