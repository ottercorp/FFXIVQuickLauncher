#!/bin/bash
set -euo pipefail
source scripts/velopack.sh

app=stage/XIVLauncherCN.app
test -x "$app/Contents/MacOS/XIVLauncherCN"
test -s "$app/Contents/MacOS/FfxivArgLauncher/FfxivArgLauncher.exe"
tmp=$(mktemp -d "$RUNNER_TEMP/xl-sign.XXXXXXXX")
keychain="$tmp/signing.keychain-db"
# The user search list is shared with other jobs on self-hosted Macs.
# Re-read it on cleanup so we remove only our entry. Paths may contain spaces.
update_search_list() {
    local action=$1 found=false path quoted='^[[:space:]]*"([^"]+)"[[:space:]]*$'
    local -a paths=()
    if [[ $action == add ]]; then paths+=("$keychain"); fi
    security list-keychains -d user > "$tmp/search-list" || return 1
    while IFS= read -r path; do
        [[ -n $path ]] || continue
        [[ $path =~ $quoted ]] || return 1
        path=${BASH_REMATCH[1]}
        if [[ $path == "$keychain" ]]; then
            found=true
        else
            paths+=("$path")
        fi
    done < "$tmp/search-list"
    if [[ $action == remove && $found == false ]]; then return 0; fi
    # Bash 3.2 with nounset treats an empty array as unset.
    security list-keychains -d user -s ${paths[@]+"${paths[@]}"}
}

signing_started=false
cleanup() {
    if [[ $signing_started == true ]]; then
        update_search_list remove || echo "::warning::Could not restore keychain search list." >&2
    fi
    security delete-keychain "$keychain" >/dev/null 2>&1 || true
    rm -rf "$tmp"
}
trap cleanup EXIT

# Never print raw security output: it includes the account name, team and fingerprint.
inspect_identities() {
    local all valid counts
    all=$(security find-identity -p codesigning "$keychain")
    valid=$(security find-identity -v -p codesigning "$keychain")
    # The unfiltered listing repeats valid identities in a second section.
    counts=$(printf '%s\n' "$all" | awk -v team="($APPLE_TEAM_ID)" '
        $1 ~ /^[0-9]+\)$/ && !seen[$2]++ {
            total++
            if ($0 !~ /"Developer ID Application:/) next
            developer++
            if (!index($0, team)) next
            matched++
            if (match($0, /CSSMERR_[A-Z0-9_]+/)) {
                reason = substr($0, RSTART, RLENGTH)
                print "Code signing trust error: " reason > "/dev/stderr"
                if (reason ~ /EXPIRED|REVOKED|NOT_VALID_YET/) terminal=1
            }
        }
        END {print total+0, developer+0, matched+0, terminal+0}')
    read -r total developer matched terminal <<< "$counts"
    identity=$(printf '%s\n' "$valid" | awk -v team="($APPLE_TEAM_ID)" '
        $1 ~ /^[0-9]+\)$/ && /"Developer ID Application:/ && index($0, team) {print $2}')
    trusted=$(printf '%s\n' "$identity" | awk 'NF {n++} END {print n+0}')
    echo "Signing identities: total=$total, Developer ID Application=$developer, team matches=$matched, valid team matches=$trusted"
}

# Only supplement the temporary keychain. Never change the system trust settings.
add_developer_id_g2() {
    local cert="$tmp/DeveloperIDG2CA.cer"
    local sha256=f16cd3c54c7f83cea4bf1a3e6a0819c8aaa8e4a1528fd144715f350643d2df3a
    echo "Checking Apple Developer ID G2 intermediate in the temporary keychain."
    if security find-certificate -a -Z "$keychain" | grep -iF "$sha256" >/dev/null; then
        echo "Developer ID G2 is already present in the temporary keychain."
        return 0
    fi
    curl --fail --silent --show-error --max-time 30 --retry 2 \
        https://www.apple.com/certificateauthority/DeveloperIDG2CA.cer -o "$cert"
    if [[ $(shasum -a 256 "$cert" | awk '{print $1}') != "$sha256" ]]; then
        echo "Apple Developer ID G2 certificate checksum mismatch." >&2
        exit 1
    fi
    security add-certificates -k "$keychain" "$cert"
    echo "Added Apple Developer ID G2 to the temporary keychain."
}

# Keep certificate subjects and raw trust output off the Actions log.
check_chain() {
    local label=$1 result status=0
    shift
    result=$(security verify-cert -v -p codeSign -c "$tmp/leaf.pem" "$@" 2>&1) || status=$?
    echo "verify-cert ($label) exit=$status"
    if [[ $status != 0 ]]; then
        printf '%s\n' "$result" |
            grep -Eio 'CSSMERR_[A-Z0-9_]+|errSec[A-Za-z]+|-[0-9]{4,6}|expired|not yet valid|revoked|untrusted|not trusted|unable to build chain|missing intermediate|invalid (signature|certificate)|policy fail(ure)?' |
            sort -u | sed 's/^/  Trust error: /' || true
    fi
}

diagnose_signing() {
    security find-certificate -c "Developer ID Application:" -p "$keychain" > "$tmp/leaf.pem" || return 1
    openssl x509 -in "$tmp/leaf.pem" -noout -dates || return 1
    check_chain "user search list"
    if [[ -s "$tmp/DeveloperIDG2CA.cer" ]]; then
        check_chain "explicit G2" -c "$tmp/DeveloperIDG2CA.cer"
    fi
}

setup_signing() {
    : "${MACOS_CERTIFICATE_BASE64:?}" "${MACOS_CERTIFICATE_PASSWORD:?}"
    : "${APPLE_ID:?}" "${APPLE_TEAM_ID:?}" "${APPLE_APP_PASSWORD:?}"
    # Keep credentials out of the environment of unrelated child processes.
    notary_auth=(--apple-id "$APPLE_ID" --team-id "$APPLE_TEAM_ID" --password "$APPLE_APP_PASSWORD")
    unset APPLE_APP_PASSWORD
    local password identity issuer total developer matched trusted terminal
    password=$(openssl rand -hex 32)
    printf '%s' "$MACOS_CERTIFICATE_BASE64" | base64 -D > "$tmp/cert.p12"
    security create-keychain -p "$password" "$keychain"
    signing_started=true
    update_search_list add
    security set-keychain-settings -lut 7200 "$keychain"
    security unlock-keychain -p "$password" "$keychain"
    security import "$tmp/cert.p12" -f pkcs12 -k "$keychain" -P "$MACOS_CERTIFICATE_PASSWORD" -T /usr/bin/codesign
    rm "$tmp/cert.p12"
    unset MACOS_CERTIFICATE_BASE64 MACOS_CERTIFICATE_PASSWORD
    security set-key-partition-list -S apple-tool:,apple:,codesign: -s -k "$password" "$keychain" >/dev/null
    inspect_identities
    if [[ $trusted == 0 && $matched == 1 && $developer == 1 && $terminal == 0 ]]; then
        issuer=$(security find-certificate -c "Developer ID Application:" -p "$keychain" |
            openssl x509 -noout -issuer -nameopt RFC2253)
        if [[ $issuer == *"OU=G2,CN=Developer ID Certification Authority"* ]]; then
            add_developer_id_g2
            inspect_identities
        fi
    fi
    if [[ $trusted != 1 || ! "$identity" =~ ^[A-Fa-f0-9]{40}$ ]]; then
        if [[ $total == 0 ]]; then
            echo "No signing identities. Check that the P12 includes the certificate and matching private key." >&2
        elif [[ $developer == 0 ]]; then
            echo "No Developer ID Application identity. Check the certificate type." >&2
        elif [[ $matched == 0 ]]; then
            echo "No team match. Check APPLE_TEAM_ID and remove any surrounding whitespace." >&2
        elif [[ $trusted == 0 ]]; then
            if [[ $developer == 1 ]]; then
                diagnose_signing || echo "Could not inspect the signing certificate." >&2
            fi
            echo "No matching identity passed code signing validation. Check issuer chain, expiry and trust." >&2
        elif [[ $trusted -gt 1 ]]; then
            echo "Multiple valid identities match. Export only one signing identity in the P12." >&2
        else
            echo "Unexpected fingerprint format in security find-identity output." >&2
        fi
        exit 1
    fi
    signing_identity=$identity
    signing=(--sign "$identity" --keychain "$keychain" --timestamp)
}

notarize() {
    local result="$tmp/submission.json" id
    if ! xcrun notarytool submit "$1" "${notary_auth[@]}" --wait --timeout 40m --output-format json > "$result" ||
       ! jq -e '.status == "Accepted"' "$result" >/dev/null; then
        cat "$result" >&2
        id=$(jq -r '.id // empty' "$result")
        if [[ -n "$id" ]]; then xcrun notarytool log "$id" "${notary_auth[@]}" || true; fi
        return 1
    fi
    xcrun stapler staple "$2"
    xcrun stapler validate "$2"
}

# Retry only Apple's transient timestamp error. Keep --timestamp on every attempt.
retry_timestamp() {
    local delay status log="$tmp/signing.log"
    for delay in 5 15 30 0; do
        if LC_ALL=C "$@" 2>&1 | tee "$log"; then
            return 0
        else
            status=$?
        fi
        if [[ $delay == 0 ]] || ! grep -Fqi 'timestamp service is not available' "$log"; then
            return "$status"
        fi
        echo "::warning::Timestamp service unavailable. Retrying $1 in ${delay}s."
        sleep "$delay"
    done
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
        retry_timestamp codesign --force "${app_signing[@]}" "$file"
    fi
done < <(find "$app/Contents" -type f ! -path "$app/Contents/MacOS/XIVLauncherCN" -print0)
# vpk adds UpdateMac and sq.version. Sign that exact bundle for both updates and the DMG.
if [[ $1 == release ]]; then
    # Native AOT doesn't need the default JIT and library-validation exceptions.
    vpk_pack() {
        retry_timestamp dotnet vpk pack "$@"
    }
    plutil -create xml1 "$tmp/app.entitlements"
    pack_launcher osx-arm64 "$app" --noInst --signDisableDeep --signAppIdentity "$signing_identity" \
        --keychain "$keychain" --signEntitlements "$tmp/app.entitlements"
else
    pack_launcher osx-arm64 "$app" --noInst
fi
mv "$app" "$tmp/original.app"
ditto -x -k "Releases/XIVLauncherCN-$channel-Portable.zip" stage
test -x "$app/Contents/MacOS/UpdateMac"
test -s "$app/Contents/MacOS/sq.version"
test -s "$app/Contents/MacOS/FfxivArgLauncher/FfxivArgLauncher.exe"
if [[ $1 == test ]]; then
    codesign --force --sign - "$app/Contents/MacOS/UpdateMac"
    codesign --force --sign - "$app"
fi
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
        # On a self-hosted Mac whose screen is locked or asleep, CVDisplayLinkStart fails with
        # kCVReturnInvalidDisplay (-6661) after Native AOT and Avalonia native libs have loaded.
        if grep -Fq 'Native error code is: -6661' "$tmp/launch.log"; then
            echo "::warning::Skipping macOS GUI launch check: display is asleep or locked (CVDisplayLink error -6661)."
        else
            echo "::error::XIVLauncherCN exited during startup"
            exit 1
        fi
    else
        kill "$pid" || true
        wait "$pid" || true
    fi
fi

mkdir -p dist
dmg="XIVLauncherCN-macos-arm64$suffix.dmg"
ln -s /Applications stage/Applications
if (( $(sw_vers -productVersion | cut -d. -f1) >= 26 )); then
    diskutil image create from --format UDZO --volumeName XIVLauncherCN stage "dist/$dmg"
else
    hdiutil create -volname XIVLauncherCN -srcfolder stage -format UDZO "dist/$dmg"
fi
cd dist
if [[ $1 == release ]]; then
    retry_timestamp codesign --force "${signing[@]}" "$dmg"
    codesign --verify --strict "$dmg"
    notarize "$dmg" "$dmg"
    unset notary_auth
    spctl --assess --type open --context context:primary-signature --verbose "$dmg"
fi
# diskutil verifyVolume checks a filesystem, not the UDIF image checksum.
hdiutil verify "$dmg"
shasum -a 256 "$dmg" > "$dmg.sha256"
