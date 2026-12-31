#!/usr/bin/env bash
set -Eeuo pipefail
SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
ROOT_DIR="$(cd -- "$SCRIPT_DIR/.." && pwd)"
INSTALL_DIR="$ROOT_DIR/PAS"
REPOSITORY_URL="https://github.com/the-mindful-dude/pas.git"
BRANCH="dev"
if [[ -e "$INSTALL_DIR" ]]; then echo "PAS installation directory already exists: $INSTALL_DIR"; echo "Choose another location or remove that directory before installing."; exit 1; fi
command -v git >/dev/null 2>&1 || { echo "Git is required. Install Git and retry." >&2; exit 1; }
echo "Cloning PAS branch '$BRANCH'..."
git clone --branch "$BRANCH" "$REPOSITORY_URL" "$INSTALL_DIR"
cd "$INSTALL_DIR"
./scripts/linux-dotnet-install.sh "$HOME/.dotnet"
echo "PAS source is installed at: $INSTALL_DIR"
exec ./launch-linux.sh "$@"
