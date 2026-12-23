#!/bin/bash
set -euo pipefail

app=stage/XIVLauncherCN.app
test -x "$app/Contents/MacOS/XIVLauncherCN"
test -s "$app/Contents/MacOS/FfxivArgLauncher/FfxivArgLauncher.exe"
tmp=$(mktemp -d "$RUNNER_TEMP/xl-sign.XXXXXXXX")
keychain="$tmp/signing.keychain-db"
cleanup() {
    security delete-keychain "$keychain" >/dev/null 2>&1 || true
    rm -rf "$tmp"
}
trap cleanup EXIT

setup_signing() {
    : "${MACOS_CERTIFICATE_BASE64:?}" "${MACOS_CERTIFICATE_PASSWORD:?}"
    : "${APPLE_ID:?}" "${APPLE_TEAM_ID:?}" "${APPLE_APP_PASSWORD:?}"
    local password identity
    password=$(openssl rand -hex 32)
    printf '%s' "$MACOS_CERTIFICATE_BASE64" | base64 -D > "$tmp/cert.p12"
    security create-keychain -p "$password" "$keychain"
    security set-keychain-settings -lut 7200 "$keychain"
    security unlock-keychain -p "$password" "$keychain"
    security import "$tmp/cert.p12" -f pkcs12 -k "$keychain" -P "$MACOS_CERTIFICATE_PASSWORD" -T /usr/bin/codesign
    rm "$tmp/cert.p12"
    unset MACOS_CERTIFICATE_BASE64 MACOS_CERTIFICATE_PASSWORD
    security set-key-partition-list -S apple-tool:,apple:,codesign: -s -k "$password" "$keychain" >/dev/null
    identity=$(security find-identity -v -p codesigning "$keychain" |
        awk -v team="($APPLE_TEAM_ID)" '/Developer ID Application:/ && index($0, team) {print $2}')
    if ! [[ "$identity" =~ ^[A-Fa-f0-9]{40}$ ]]; then
        echo "Expected exactly one Developer ID Application identity for APPLE_TEAM_ID." >&2
        exit 1
    fi
    signing=(--sign "$identity" --keychain "$keychain" --timestamp)
    xcrun notarytool store-credentials xl --keychain "$keychain" \
        --apple-id "$APPLE_ID" --team-id "$APPLE_TEAM_ID" --password "$APPLE_APP_PASSWORD"
    unset APPLE_APP_PASSWORD
}

notarize() {
    local result="$tmp/submission.json" id
    local auth=(--keychain "$keychain" --keychain-profile xl)
    if ! xcrun notarytool submit "$1" "${auth[@]}" --wait --timeout 40m --output-format json > "$result" ||
       ! jq -e '.status == "Accepted"' "$result" >/dev/null; then
        cat "$result" >&2
        id=$(jq -r '.id // empty' "$result")
        if [[ -n "$id" ]]; then xcrun notarytool log "$id" "${auth[@]}" || true; fi
        return 1
    fi
    xcrun stapler staple "$2"
    xcrun stapler validate "$2"
}

# Ad hoc builds lack a Team ID for hardened runtime library validation.
case "${1:-}" in
    release) setup_signing; app_signing=("${signing[@]}" --options runtime); suffix="" ;;
    test) app_signing=(--sign -); suffix="-adhoc" ;;
    *) echo "Usage: bash scripts/macos/package.sh test|release" >&2; exit 2 ;;
esac

# Sign Mach-O libraries first. Windows PE files are sealed as bundle resources.
while IFS= read -r -d '' file; do
    if [[ $(file -b "$file") == *Mach-O* ]]; then
        codesign --force "${app_signing[@]}" "$file"
    fi
done < <(find "$app/Contents" -type f ! -path "$app/Contents/MacOS/XIVLauncherCN" -print0)
codesign --force "${app_signing[@]}" "$app"
codesign --verify --deep --strict --verbose=2 "$app"

if [[ $1 == release ]]; then
    ditto -c -k --keepParent "$app" "$tmp/app.zip"
    notarize "$tmp/app.zip" "$app"
    spctl --assess --type execute --verbose "$app"
fi

# Exercise the packaged executable without exposing signing credentials.
if [[ $1 == test && ${GITHUB_ACTIONS:-} == true ]]; then
    executable="$PWD/$app/Contents/MacOS/XIVLauncherCN"
    (
        cd /
        exec "$executable"
    ) > "$tmp/launch.log" 2>&1 &
    pid=$!
    sleep 12
    if ! kill -0 "$pid" 2>/dev/null; then
        wait "$pid" || true
        tail -100 "$tmp/launch.log"
        echo "::error::XIVLauncherCN exited during startup"
        exit 1
    fi
    kill "$pid" || true
    wait "$pid" || true
fi

mkdir -p dist
dmg="XIVLauncherCN-macos-arm64$suffix.dmg"
ln -s /Applications stage/Applications
hdiutil create -volname XIVLauncherCN -srcfolder stage -format UDZO "dist/$dmg"
cd dist
if [[ $1 == release ]]; then
    codesign --force "${signing[@]}" "$dmg"
    codesign --verify --strict "$dmg"
    notarize "$dmg" "$dmg"
    spctl --assess --type open --context context:primary-signature --verbose "$dmg"
fi
hdiutil verify "$dmg"
shasum -a 256 "$dmg" > "$dmg.sha256"
