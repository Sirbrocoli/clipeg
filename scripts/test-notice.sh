#!/bin/bash
# Lays out every notice in every language as the notice does, and checks the line breaks.
set -euo pipefail
cd "$(dirname "$0")/.."
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
swiftc Sources/CliPeg/NoticeLayout.swift Tests/Notice/main.swift -o "$WORK/test-notice"
"$WORK/test-notice"
