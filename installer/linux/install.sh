#!/usr/bin/env bash
# Installs PlasmaBuild from an extracted Linux package (the directory containing this script's parent,
# or the package root when run from it). Per-user by default; no root required.
#
#   ./install.sh [--prefix DIR] [--bin-dir DIR] [--no-modify-path] [--uninstall]
#
# Defaults: files in ~/.local/share/PlasmaBuild, `plasmabuild` symlinked into ~/.local/bin, and the
# shell profiles get a PATH entry plus PLASMA_BUILD_DIR (like the Windows installer).
set -euo pipefail

prefix="${XDG_DATA_HOME:-$HOME/.local/share}/PlasmaBuild"
bin_dir="$HOME/.local/bin"
uninstall=0
modify_path=1

while [ $# -gt 0 ]; do
    case "$1" in
        --prefix) prefix="$2"; shift 2 ;;
        --bin-dir) bin_dir="$2"; shift 2 ;;
        --no-modify-path) modify_path=0; shift ;;
        --uninstall) uninstall=1; shift ;;
        -h|--help) sed -n '2,9p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done

link="$bin_dir/plasmabuild"
begin_marker="# >>> PlasmaBuild >>>"
end_marker="# <<< PlasmaBuild <<<"
fish_file="${XDG_CONFIG_HOME:-$HOME/.config}/fish/conf.d/plasmabuild.fish"

# POSIX-shell profiles that exist (plus ~/.profile, which login shells read), without duplicates.
profile_files() {
    printf '%s\n' "$HOME/.profile"
    for f in "$HOME/.bashrc" "$HOME/.zshrc"; do
        [ -f "$f" ] && printf '%s\n' "$f"
    done
}

remove_block() {
    # Drops a previously written block so installs are idempotent and uninstall leaves no trace.
    local file="$1"
    [ -f "$file" ] || return 0
    grep -qF "$begin_marker" "$file" || return 0
    local tmp
    tmp="$(mktemp)"
    sed "\|^$begin_marker\$|,\|^$end_marker\$|d" "$file" > "$tmp"
    cat "$tmp" > "$file"
    rm -f "$tmp"
}

write_block() {
    local file="$1"
    remove_block "$file"
    {
        echo "$begin_marker"
        echo "export PLASMA_BUILD_DIR=\"$prefix\""
        echo "case \":\$PATH:\" in *\":$bin_dir:\"*) ;; *) export PATH=\"$bin_dir:\$PATH\" ;; esac"
        echo "$end_marker"
    } >> "$file"
}

if [ "$uninstall" -eq 1 ]; then
    [ -L "$link" ] && rm -f "$link"
    while IFS= read -r f; do remove_block "$f"; done < <(profile_files)
    rm -f "$fish_file"
    rm -rf "$prefix"
    echo "PlasmaBuild removed from $prefix"
    exit 0
fi

source_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
[ -x "$source_dir/plasmabuild" ] || source_dir="$(dirname "$source_dir")"
if [ ! -x "$source_dir/plasmabuild" ]; then
    echo "ERROR: could not find the plasmabuild executable next to this script." >&2
    exit 1
fi

# Replace any previous install atomically-ish so a failed copy never leaves a half-updated tree.
staging="$prefix.new.$$"
rm -rf "$staging"
mkdir -p "$staging" "$(dirname "$prefix")" "$bin_dir"
cp -a "$source_dir/." "$staging/"
rm -rf "$prefix"
mv "$staging" "$prefix"
chmod +x "$prefix/plasmabuild"

ln -sf "$prefix/plasmabuild" "$link"

# Dependencies PlasmaBuild itself does not install; warn rather than fail.
missing=()
command -v clang++ >/dev/null 2>&1 || command -v g++ >/dev/null 2>&1 || missing+=("a C++ compiler (clang or g++)")
command -v ar >/dev/null 2>&1 || missing+=("binutils (ar)")
command -v cmake >/dev/null 2>&1 || missing+=("cmake (only for the cmake/rider generators)")

echo "PlasmaBuild installed to $prefix"
echo "Linked $link"
if [ "$modify_path" -eq 1 ]; then
    while IFS= read -r f; do write_block "$f"; echo "Updated $f"; done < <(profile_files)
    if command -v fish >/dev/null 2>&1; then
        mkdir -p "$(dirname "$fish_file")"
        {
            echo "set -gx PLASMA_BUILD_DIR \"$prefix\""
            echo "fish_add_path \"$bin_dir\""
        } > "$fish_file"
        echo "Updated $fish_file"
    fi
    echo "Open a new terminal (or run: source ~/.profile) for PATH and PLASMA_BUILD_DIR to take effect."
else
    echo "Skipped shell profile changes. Add to your profile:"
    echo "    export PATH=\"$bin_dir:\$PATH\""
    echo "    export PLASMA_BUILD_DIR=\"$prefix\""
fi
if [ ${#missing[@]} -gt 0 ]; then
    echo "NOTE: not found on this system:"
    printf '    - %s\n' "${missing[@]}"
    echo "On Debian/Ubuntu: sudo apt install clang lld binutils cmake"
fi
echo "Try: plasmabuild --help"
