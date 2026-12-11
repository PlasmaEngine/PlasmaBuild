#!/usr/bin/env bash
# Plasma Build System
# Copyright (c) 2026 Plasma Technology. Licensed under the MIT License.
#
# Fails when a tracked file contains a forbidden term. The terms are read, one per line, from the
# PLASMABUILD_DENYLIST environment variable (a CI secret, so the terms themselves are never committed).
# Matching is case-insensitive and literal. Blank lines and lines starting with # are ignored.
# Without terms the check is skipped with a notice.
#
# Usage: scripts/check-denylist.sh [repository root]

set -euo pipefail

root="${1:-$(git rev-parse --show-toplevel)}"
cd "$root"

terms_file="$(mktemp)"
trap 'rm -f "$terms_file"' EXIT

# Strip carriage returns, surrounding whitespace, blank lines and comments.
printf '%s\n' "${PLASMABUILD_DENYLIST:-}" \
    | tr -d '\r' \
    | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//' \
    | grep -v -e '^$' -e '^#' > "$terms_file" || true

if [ ! -s "$terms_file" ]; then
    echo "::notice::Denylist check skipped: PLASMABUILD_DENYLIST is empty."
    exit 0
fi

term_count="$(wc -l < "$terms_file" | tr -d ' ')"
matches=0

# Paths are matched as well as contents. The matching term is never printed, only where it was found.
while IFS= read -r -d '' path; do
    if printf '%s\n' "$path" | grep -qiF -f "$terms_file"; then
        echo "::error file=$path::The path of a tracked file contains a denylisted term."
        matches=$((matches + 1))
    fi
done < <(git ls-files -z)

while IFS= read -r hit; do
    path="${hit%%:*}"
    rest="${hit#*:}"
    line="${rest%%:*}"
    echo "::error file=$path,line=$line::Line contains a denylisted term."
    matches=$((matches + 1))
done < <(git grep -I -n -i -F -f "$terms_file" -- . | cut -d: -f1,2 || true)

if [ "$matches" -gt 0 ]; then
    echo "Denylist check failed: $matches match(es) for $term_count term(s)."
    exit 1
fi

echo "Denylist check passed: no tracked file matches any of $term_count term(s)."
