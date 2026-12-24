#!/bin/bash
set -euo pipefail
source scripts/velopack.sh

project=src/XIVLauncher.Avalonia/XIVLauncher.Avalonia.csproj
out=stage/linux-x64
dotnet publish "$project" -c Release -r linux-x64 --self-contained true -o "$out"
test -x "$out/XIVLauncherCN"
test -s "$out/FfxivArgLauncher/FfxivArgLauncher.exe"
file "$out/XIVLauncherCN" | grep -q 'ELF 64-bit'

dotnet tool restore
pack_launcher linux-x64 "$out" --icon src/XIVLauncher.Avalonia/Resources/logo.png --exclude '.*\.(pdb|dbg)$'
cp "Releases/XIVLauncherCN-$channel.AppImage" dist/XIVLauncherCN-linux-x64.AppImage
(cd dist && sha256sum XIVLauncherCN-linux-x64.AppImage > XIVLauncherCN-linux-x64.AppImage.sha256)
