#!/bin/bash
# macOS release builds override this to retry signing inside vpk, without
# repeating feed downloads or processing a failed pack's manifest.
vpk_pack() {
    dotnet vpk pack "$@"
}

# Sourced by the platform packaging scripts. Only distribution builds publish a feed.
pack_launcher() {
    local platform=$1 input=$2 exe=XIVLauncherCN
    shift 2
    local version=${XL_RELEASE_TAG:-0.0.1-ci.${GITHUB_RUN_NUMBER:-0}}
    local url=https://s3.ffxiv.wang/xivlauncher-cn
    if [[ $platform == win-x64 ]]; then
        # Pre-release builds update the beta channel on every platform.
        channel=beta
        exe=XIVLauncherCN.exe
    else
        # Keep Unix feeds out of the namespace used for arbitrary Windows branch names.
        url="$url/unix"
        channel=$platform
        if [[ -z ${XL_RELEASE_TAG:-} ]]; then
            channel+=-ci
        elif [[ $version == *-preview.* ]]; then
            channel+=-beta
        fi
    fi

    mkdir -p Releases dist
    if [[ -n ${XL_RELEASE_TAG:-} ]]; then
        dotnet vpk download http --url "$url" --channel "$channel" --allowEmptyChannel -o Releases
    fi
    vpk_pack -u XIVLauncherCN -v "$version" -r "$platform" -p "$input" -o Releases \
        -e "$exe" --channel "$channel" --packAuthors OtterCorp \
        --releaseNotes src/XIVLauncher.Avalonia/Resources/CHANGELOG.txt "$@"

    if [[ -n ${XL_RELEASE_TAG:-} ]]; then
        # The GitHub release carries the initial download. S3 only needs this build's update packages.
        local manifest="assets.$channel.json"
        mkdir -p dist/updates
        jq -e '[.[] | select(.Type == "Full" or .Type == "Delta")] | select(any(.Type == "Full"))' \
            "Releases/$manifest" > "dist/updates/$manifest"
        while IFS= read -r file; do
            cp "Releases/${file%$'\r'}" dist/updates/
        done < <(jq -r '.[].RelativeFileName' "dist/updates/$manifest")
    fi
}
