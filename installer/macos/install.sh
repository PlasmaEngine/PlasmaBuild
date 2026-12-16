#!/bin/bash
# Per-user install. Keep shell configuration under the user's control.
set -euo pipefail
prefix="$HOME/Library/Application Support/PlasmaBuild/CLI"
link="$HOME/.local/bin/plasmabuild"
marker=.plasmabuild-install
if [[ -L "$prefix" || ( -e "$prefix" && ! -f "$prefix/$marker" ) ]]; then
    echo "Refusing to replace an unmanaged install at $prefix" >&2
    exit 1
fi
if [[ -L "$link" || -e "$link" ]]; then
    if [[ ! -L "$link" || "$(readlink "$link")" != "$prefix/plasmabuild" ]]; then
        echo "Another installation owns $link" >&2
        exit 1
    fi
fi
case "${1:-}" in
    --uninstall)
        [[ ! -L "$link" ]] || rm "$link"
        [[ ! -f "$prefix/$marker" ]] || rm -rf "$prefix"
        exit 0 ;;
    "") ;;
    *) echo "Usage: install.sh [--uninstall]" >&2; exit 2 ;;
esac

source_dir="$(cd "$(dirname "$0")" && pwd -P)"
[[ -x "$source_dir/plasmabuild" && -f "$source_dir/plasmabuild.dll" ]] || exit 1
mkdir -p "$(dirname "$prefix")" "$(dirname "$link")"
stage="$(mktemp -d "$prefix.XXXXXX")"
trap 'rm -rf "$stage"' EXIT
ditto "$source_dir" "$stage/new"
"$stage/new/plasmabuild" --version
touch "$stage/new/$marker"
if [[ -d "$prefix" ]]; then mv "$prefix" "$stage/old"; fi
if ! mv "$stage/new" "$prefix"; then
    trap - EXIT
    [[ ! -d "$stage/old" ]] || mv "$stage/old" "$prefix"
    exit 1
fi
[[ -L "$link" ]] || ln -s "$prefix/plasmabuild" "$link"
echo "Installed $link. Add $HOME/.local/bin to PATH if needed."
