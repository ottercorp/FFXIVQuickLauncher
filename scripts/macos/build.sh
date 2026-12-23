#!/bin/bash
set -euo pipefail

root=$(pwd)
project=XIVLauncher.Avalonia/XIVLauncher.Avalonia.csproj
app="$root/stage/XIVLauncherCN.app/Contents"
bin="$app/MacOS"
res="$app/Resources"
mkdir -p "$bin" "$res"

cd src
version=$(dotnet msbuild "$project" -nologo -getProperty:VersionPrefix -p:RuntimeIdentifier=osx-arm64)
version=${version%%-*}
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
dotnet publish "$project" -c Release -r osx-arm64 --self-contained true -o "$bin"
test -x "$bin/XIVLauncherCN"
lipo "$bin/XIVLauncherCN" -verify_arch arm64
test -s "$bin/FfxivArgLauncher/FfxivArgLauncher.exe"
find "$bin" -type f -name '*.pdb' -delete
find "$bin" -name '*.dSYM' -type d -prune -exec rm -rf {} +

# Preserve the paths relative to AppContext.BaseDirectory used by UnixGameRunner.
mv "$bin/Resources/"* "$res/"
rmdir "$bin/Resources"
# codesign treats regular files in Contents/MacOS as nested native code.
for item in "$bin"/*; do
    if [[ -f "$item" && $(file -b "$item") == *Mach-O* ]]; then continue; fi
    name=${item##*/}
    mv "$item" "$res/$name"
    ln -s "../Resources/$name" "$item"
done
ln -s ../Resources "$bin/Resources"
if [[ -n ${XL_RELEASE_TAG:-} ]]; then
    printf '%s\n' "$XL_RELEASE_TAG" > "$res/launcher-release"
fi

icons="$RUNNER_TEMP/AppIcon.iconset"
mkdir "$icons"
for size in 16 32 128 256 512; do
    for scale in 1 2; do
        pixels=$((size * scale))
        suffix=""
        if [[ $scale == 2 ]]; then suffix="@2x"; fi
        sips -z "$pixels" "$pixels" XIVLauncher.Avalonia/Resources/logo.png \
            --out "$icons/icon_${size}x${size}${suffix}.png" >/dev/null
    done
done
iconutil -c icns "$icons" -o "$res/AppIcon.icns"

cat > "$app/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0">
<dict>
    <key>CFBundleName</key><string>XIVLauncherCN</string>
    <key>CFBundleExecutable</key><string>XIVLauncherCN</string>
    <key>CFBundleIdentifier</key><string>com.ottercorp.xivlaunchercn</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleIconFile</key><string>AppIcon.icns</string>
    <key>CFBundleShortVersionString</key><string>$version</string>
    <key>CFBundleVersion</key><string>$GITHUB_RUN_NUMBER.$GITHUB_RUN_ATTEMPT</string>
    <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
plutil -lint "$app/Info.plist"
