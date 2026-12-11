#!/usr/bin/env bash
# Builds the Linux package: a self-contained plasmabuild CLI plus install.sh, as a .tar.gz.
#
#   scripts/package-linux.sh [--version X] [--rid linux-x64|linux-arm64] [--output DIR]
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
version=""
rid="linux-x64"
output="$root/artifacts/installer"

while [ $# -gt 0 ]; do
    case "$1" in
        --version) version="$2"; shift 2 ;;
        --rid) rid="$2"; shift 2 ;;
        --output) output="$2"; shift 2 ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done

# The version is defined once, in Directory.Build.props.
if [ -z "$version" ]; then
    version="$(dotnet msbuild "$root/src/PlasmaBuild.CLI/PlasmaBuild.CLI.csproj" -getProperty:Version | tr -d '\r')"
fi

publish="$root/artifacts/publish/$rid"
rm -rf "$publish"
dotnet publish "$root/src/PlasmaBuild.CLI/PlasmaBuild.CLI.csproj" \
    --configuration Release --runtime "$rid" --self-contained true \
    -p:PublishSingleFile=false -p:PublishTrimmed=false --output "$publish"

cp "$root/installer/linux/install.sh" "$publish/install.sh"
chmod +x "$publish/install.sh" "$publish/plasmabuild"

mkdir -p "$output"
name="PlasmaBuild-$version-Linux-${rid#linux-}"
tar -C "$publish" --transform "s,^\.,$name," -czf "$output/$name.tar.gz" .
echo "$output/$name.tar.gz"
