#!/bin/bash
# Usage: bash scripts/package-macos.sh osx-arm64 [output directory]
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
rid="${1:?Specify osx-arm64 or osx-x64}"
case "$rid" in
    osx-arm64) arch=arm64 ;;
    osx-x64) arch=x86_64 ;;
    *) echo "Unsupported Mac runtime: $rid" >&2; exit 2 ;;
esac
output="${2:-$root/artifacts/installer}"
project="$root/src/PlasmaBuild.CLI/PlasmaBuild.CLI.csproj"
version="$(dotnet msbuild "$project" -getProperty:Version)"
name="PlasmaBuild-$version-macOS-${rid#osx-}"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
publish="$work/$name"
dotnet publish "$project" -c Release -r "$rid" --self-contained true \
    -p:PublishSingleFile=false -p:PublishTrimmed=false -o "$publish"
install -m 755 "$root/installer/macos/install.sh" "$publish/install.sh"
lipo -verify_arch "$arch" "$publish/plasmabuild"
if [[ -n "${MAC_SIGN_IDENTITY:-}" || -n "${MAC_NOTARY_PROFILE:-}" ]]; then
    : "${MAC_SIGN_IDENTITY:?Missing Developer ID Application identity}"
    : "${MAC_NOTARY_PROFILE:?Missing notarytool keychain profile}"
    echo '<plist version="1.0"><dict><key>com.apple.security.cs.allow-jit</key><true/></dict></plist>' > "$work/jit.plist"
    for binary in "$publish"/*.dylib "$publish"/createdump "$publish"/PlasmaBuildNet.Dashboard "$publish"/plasmabuild; do
        options=()
        case "$binary" in
            */plasmabuild|*/PlasmaBuildNet.Dashboard) options=(--entitlements "$work/jit.plist") ;;
        esac
        codesign --force --timestamp --options runtime --sign "$MAC_SIGN_IDENTITY" ${options[@]+"${options[@]}"} "$binary"
        codesign --verify --strict "$binary"
    done
    ditto -c -k --keepParent "$publish" "$work/submission.zip"
    xcrun notarytool submit "$work/submission.zip" --keychain-profile "$MAC_NOTARY_PROFILE" --wait --output-format plist > "$work/status.plist"
    plutil -extract status raw "$work/status.plist" | grep -qx Accepted
else
    echo "Warning: macOS package has no Developer ID signing or notarization."
fi
mkdir -p "$output"
COPYFILE_DISABLE=1 tar -C "$work" -czf "$output/$name.tar.gz" "$name"
echo "$output/$name.tar.gz"
