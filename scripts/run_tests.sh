#!/usr/bin/env bash

# Stop immediately if the naming audit or NUnit tests fail.
set -e

# Ensure correct local path (repo root).
SCRIPT_DIR=$( cd -- "$( dirname -- "${BASH_SOURCE[0]}" )" &> /dev/null && pwd )
cd "$SCRIPT_DIR/.."
SCRIPT_DIR=$( pwd )

source ./launchtools/linux-path-fix.sh

python3 ./launchtools/audit_repository_names.py
dotnet test Tests/Tests.csproj --configuration Release
