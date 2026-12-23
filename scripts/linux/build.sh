#!/bin/bash
set -euo pipefail

project=src/XIVLauncher.Avalonia/XIVLauncher.Avalonia.csproj
out=dist/linux-x64
package=dist/XIVLauncherCN-linux-x64.tar.gz

dotnet publish "$project" -c Release -r linux-x64 --self-contained true -o "$out"
test -x "$out/XIVLauncherCN"
test -s "$out/FfxivArgLauncher/FfxivArgLauncher.exe"
file "$out/XIVLauncherCN" | grep -q 'ELF 64-bit'
tar -C dist -czf "$package" linux-x64
(cd dist && sha256sum XIVLauncherCN-linux-x64.tar.gz > XIVLauncherCN-linux-x64.tar.gz.sha256)
