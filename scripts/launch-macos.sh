#!/usr/bin/env bash
set -Eeuo pipefail
ROOT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"; SCRIPT_DIR="$ROOT_DIR"
export PATH="/opt/homebrew/opt/python@3.11/libexec/bin:/opt/homebrew/opt/python@3.12/libexec/bin:/opt/homebrew/opt/python@3.10/libexec/bin:/opt/homebrew/opt/python@3.13/libexec/bin:$PATH"
export PYTORCH_ENABLE_MPS_FALLBACK=1
source "$ROOT_DIR/scripts/linux-build-logic.sh"
./src/bin/live_release/SwarmUI "$@"; exitcode=$?
if [[ $exitcode == 42 ]]; then exec "$ROOT_DIR/scripts/launch-macos.sh" "$@"; elif [[ $exitcode != 0 ]]; then exit "$exitcode"; fi
