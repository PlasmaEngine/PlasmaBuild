#!/usr/bin/env bash
# Updates an engine's PlasmaBuild snapshot (Utilities/PlasmaBuild) from this repository by running
# scripts/Sync-Engine.ps1 with PowerShell 7 (pwsh). See that script for the details.
#
#   scripts/sync-engine.sh --engine-path PATH [--ref REF] [--what-if] [--force] [--refresh-prebuilt]
set -euo pipefail

if ! command -v pwsh >/dev/null 2>&1; then
    echo "scripts/sync-engine.sh needs PowerShell 7 (pwsh): https://learn.microsoft.com/powershell/scripting/install/installing-powershell" >&2
    exit 1
fi

arguments=()
while [ $# -gt 0 ]; do
    case "$1" in
        --engine-path) arguments+=(-EnginePath "$2"); shift 2 ;;
        --ref) arguments+=(-Ref "$2"); shift 2 ;;
        --what-if) arguments+=(-WhatIf); shift ;;
        --force) arguments+=(-Force); shift ;;
        --refresh-prebuilt) arguments+=(-RefreshPrebuilt); shift ;;
        -h|--help) sed -n '2,5p' "${BASH_SOURCE[0]}"; exit 0 ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done

exec pwsh -NoProfile -File "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/Sync-Engine.ps1" "${arguments[@]}"
