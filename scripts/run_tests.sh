#!/usr/bin/env bash
set -e -o pipefail
ROOT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"; SCRIPT_DIR="$ROOT_DIR"
source "$ROOT_DIR/scripts/linux-path-fix.sh"
python3 "$ROOT_DIR/scripts/audit_repository_names.py"
dotnet test "$ROOT_DIR/Tests/Tests.csproj" --configuration Release
