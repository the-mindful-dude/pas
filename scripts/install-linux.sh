#!/usr/bin/env bash
set -Eeuo pipefail

# Keep the installer independent of the caller's current working directory.
SCRIPT_DIR=$( cd -- "$( dirname -- "${BASH_SOURCE[0]}" )" &> /dev/null && pwd )
cd "$SCRIPT_DIR"

INSTALL_DIR="$SCRIPT_DIR/PAS"
REPOSITORY_URL="https://github.com/the-mindful-dude/pas.git"
BRANCH="dev"

if [[ -e "$INSTALL_DIR" ]]; then
    echo "PAS installation directory already exists: $INSTALL_DIR"
    echo "Choose another location or remove that directory before installing."
    exit 1
fi

if ! command -v git >/dev/null 2>&1; then
    echo "Git is required. Install Git and run this installer again."
    exit 1
fi

echo "Cloning PAS branch '$BRANCH'..."
# Keep full Git history and reachable tags: the application uses Git tags for update notices.
git clone --branch "$BRANCH" "$REPOSITORY_URL" "$INSTALL_DIR"

cd "$INSTALL_DIR"

# Install the SDKs required by the current project toolchain.
# The installer script also configures the local dotnet path used by launch-linux.sh.
./launchtools/linux-dotnet-install.sh "$HOME/.dotnet"

echo "PAS source is installed at: $INSTALL_DIR"
exec ./launch-linux.sh "$@"
