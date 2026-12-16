#!/bin/bash
# Exercise the archive exactly as shipped. All installation changes use a disposable home.
set -euo pipefail
archive="${1:?Expected a macOS tar.gz}"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
tar -xzf "$archive" -C "$work"
export HOME="$work/Test Home"
export PLASMABUILD_CACHE_DIR="$work/cache"
mkdir -p "$HOME"
cd "$work"/PlasmaBuild-*-macOS-*
./install.sh
./install.sh
cli="$HOME/.local/bin/plasmabuild"
"$cli" --version
"$cli" platforms list | grep Mac
arch="$(uname -m)"
case "$arch" in
    x86_64) folder=Mac_X64 ;;
    arm64) folder=Mac ;;
    *) exit 2 ;;
esac
cd "$HOME"
"$cli" create project Hello
cd Hello
"$cli" build Hello
binary="Binaries/${folder}_Development/Hello"
lipo "$binary" -verify_arch "$arch"
if [[ "$arch" = arm64 ]]; then
    "$cli" build Hello -a X64
    lipo Binaries/Mac_X64_Development/Hello -verify_arch x86_64
    if [[ "$archive" = *-x64.tar.gz ]]; then
        Binaries/Mac_X64_Development/Hello | grep 'Hello from PlasmaBuild'
    fi
fi
"$cli" run Hello | grep 'Hello from PlasmaBuild'
"$cli" build Hello > "$work/noop"
grep -E 'Executed[^0-9]+0[^0-9]' "$work/noop"
diff <(dwarfdump --uuid "$binary" | cut -d' ' -f2) <(dwarfdump --uuid "$binary.dSYM" | cut -d' ' -f2)

"$cli" rebuild Hello > "$work/rebuild"
grep -E 'Cached[^0-9]+[1-9]' "$work/rebuild"
"$binary" | grep 'Hello from PlasmaBuild'
if "$cli" build Hello -a ARMv7 > "$work/invalid" 2>&1; then exit 1; fi
grep 'does not support architecture' "$work/invalid"

"$cli" generate project
workspace=( -workspace Hello.xcworkspace -scheme Hello -derivedDataPath "$work/DerivedData" )
xcodebuild -quiet "${workspace[@]}" -configuration Debug build
test -x "Binaries/${folder}_Debug/Hello"
xcodebuild -quiet "${workspace[@]}" -configuration Debug clean
"$cli" clean Hello -p Mac -c Debug
test ! -e "Binaries/${folder}_Debug/Hello.dSYM"
xcodebuild -quiet "${workspace[@]}" -configuration Debug build

# Build separate libraries and verify that both are usable from a native program.
"$cli" create module Helper
echo 'extern "C" int answer() { return 42; }' >> Source/Helper/Private/Helper.cpp
"$cli" create target HelperStatic --type StaticLibrary --module HelperModule
"$cli" create target HelperShared --type SharedLibrary --module HelperModule
sed -i '' '/TargetNames.Add/a\
        TargetNames.Add("HelperStaticTarget");\
        TargetNames.Add("HelperSharedTarget");
' Hello.workspace.cs
"$cli" generate workspace --ide xcode
xcodebuild -workspace Hello.xcworkspace -list
for target in HelperStatic HelperShared; do
    xcodebuild -quiet -workspace Hello.xcworkspace -scheme "$target" -configuration Development -derivedDataPath "$work/DerivedData" build
done
echo 'extern "C" int answer(); int main() { return answer() != 42; }' > "$work/check.cpp"
for lib in HelperStatic.a HelperShared.dylib; do
    xcrun clang++ -arch "$arch" "$work/check.cpp" "$(dirname "$binary")/$lib" -Wl,-rpath,@loader_path -o "$(dirname "$binary")/check"
    "$(dirname "$binary")/check"
done

# Exercise Apple languages, universal precompiled headers and application packaging.
sed -i '' '/UseUnityBuild/c\
        UseUnityBuild = false;\
        MacSettings.AppBundle = true;\
        MacSettings.UniversalBinary = true;\
        MacSettings.BundleResources.Add("data.txt");
' Hello.target.cs
echo resource > data.txt
sed -i '' '/CppStandard/a\
        PublicFrameworks.Add("Foundation");\
        SharedPCHHeaderFile = "Public/Hello.h";
' Source/Hello/Hello.module.cs
echo '#import <Foundation/Foundation.h>
int objc(void) { return (int)[@"Test" length]; }' > Source/Hello/Private/Extra.m
echo '#import <Foundation/Foundation.h>
int objcxx() { return (int)[@"Test" length]; }' > Source/Hello/Private/Other.mm
"$cli" build Hello -c Shipping
app="Binaries/${folder}_Shipping/Hello.app"
plutil -lint "$app/Contents/Info.plist"
cmp data.txt "$app/Contents/Resources/data.txt"
for slice in arm64 x86_64; do
    lipo "$app/Contents/MacOS/Hello" -verify_arch "$slice"
done
"$app/Contents/MacOS/Hello" | grep 'Hello from PlasmaBuild'
"$cli" rebuild Hello -c Shipping
"$app/Contents/MacOS/Hello" | grep 'Hello from PlasmaBuild'
"$cli" clean Hello -p Mac -c Shipping
test ! -e "$app"
test -x "$binary"
"$HOME/Library/Application Support/PlasmaBuild/CLI/install.sh" --uninstall
test ! -L "$cli"
test ! -d "$HOME/Library/Application Support/PlasmaBuild/CLI"
