#!/bin/bash
# Checks that the menu bar icon's tip never stays once the pointer has left.
set -euo pipefail
cd "$(dirname "$0")/.."
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
swiftc Sources/CliPeg/StatusTip.swift Tests/StatusTip/main.swift -o "$WORK/test-status-tip"
"$WORK/test-status-tip"
