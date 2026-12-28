#!/bin/bash
# Compresses files made on the spot with the engines in Resources/bin
# (scripts/fetch-engines.sh) and checks sizes, metadata, restore and marks.
set -euo pipefail
cd "$(dirname "$0")/.."
[ -x Resources/bin/ffmpeg ] || { echo "run scripts/fetch-engines.sh first" >&2; exit 1; }
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
swiftc -O Sources/CliPeg/Optimiser.swift Tests/Optimiser/main.swift -o "$WORK/test-optimiser"
mkdir "$WORK/files"
"$WORK/test-optimiser" "$(pwd)/Resources/bin" "$WORK/files"
