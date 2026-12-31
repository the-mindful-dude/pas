#!/usr/bin/env bash
SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
TARGET="$SCRIPT_DIR/../scripts/$(basename -- "${BASH_SOURCE[0]}")"
if [[ "${BASH_SOURCE[0]}" != "$0" ]]; then source "$TARGET" "$@"; else exec "$TARGET" "$@"; fi
