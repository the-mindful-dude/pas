#!/usr/bin/env bash
set -Eeuo pipefail

# First arg is the target install dir. The launcher auto-detects these user-local paths.
INSTALL_DIR="${1:-$HOME/.dotnet}"
INSTALLER_TEMP_DIR=$(mktemp -d)
INSTALLER_SCRIPT="$INSTALLER_TEMP_DIR/dotnet-install.sh"

cleanup() {
    rm -rf "$INSTALLER_TEMP_DIR"
}
trap cleanup EXIT

mkdir -p "$INSTALL_DIR"

# Reuse a system-wide .NET 10 SDK when available; do not download a duplicate user-local SDK.
if command -v dotnet >/dev/null 2>&1; then
    system_sdks=$(dotnet --list-sdks 2>/dev/null || true)
    if grep -Eq "^10\\.0\\." <<< "$system_sdks"; then
        echo "A .NET 10 SDK is already available on PATH; skipping the user-local installation."
        exit 0
    fi
fi

if ! command -v wget >/dev/null 2>&1; then
    echo "wget is required to download the .NET installer." >&2
    exit 1
fi

DOTNET="$INSTALL_DIR/dotnet"
installed_sdks=""
installer_downloaded=false

download_installer() {
    if [[ "$installer_downloaded" == "true" ]]; then
        return
    fi
    wget -q "https://dot.net/v1/dotnet-install.sh" -O "$INSTALLER_SCRIPT"
    bash -n "$INSTALLER_SCRIPT"
    installer_downloaded=true
}
if [[ -x "$DOTNET" ]]; then
    installed_sdks=$("$DOTNET" --list-sdks)
fi

install_sdk_if_missing() {
    local channel="$1"
    local major="${channel%%.*}"
    if grep -Eq "^${major}\\.0\\." <<< "$installed_sdks"; then
        echo ".NET SDK $channel is already installed in $INSTALL_DIR; skipping."
        return
    fi

    echo "Installing .NET SDK $channel into $INSTALL_DIR..."
    download_installer
    bash "$INSTALLER_SCRIPT" --channel "$channel" --install-dir "$INSTALL_DIR"

    if [[ ! -x "$DOTNET" ]]; then
        echo ".NET installer completed but '$DOTNET' is missing." >&2
        return 1
    fi

    installed_sdks=$("$DOTNET" --list-sdks)
    if ! grep -Eq "^${major}\\.0\\." <<< "$installed_sdks"; then
        echo ".NET SDK $channel installation could not be verified." >&2
        return 1
    fi
}

# SDK installations include their matching .NET and ASP.NET Core runtimes.
# Installing those runtimes separately duplicates downloads and disk usage.
install_sdk_if_missing "10.0"

echo "Required .NET 10 SDK is available in $INSTALL_DIR."
