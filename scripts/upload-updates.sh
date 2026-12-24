#!/bin/bash
set -euo pipefail

# Run only in release jobs, after the corresponding public downloads are available.
for dir in "$@"; do
    for manifest in "$dir"/assets.*.json; do
        test -s "$manifest"
        channel=${manifest##*/assets.}
        channel=${channel%.json}
        case "$channel" in
            linux-x64|linux-x64-beta|osx-arm64|osx-arm64-beta) prefix=(--prefix unix) ;;
            win-preview) prefix=() ;;
            *) echo "Unexpected update channel: $channel" >&2; exit 1 ;;
        esac
        dotnet vpk upload s3 -o "$dir" --channel "$channel" "${prefix[@]}" \
            --bucket "$S3Bucket" --endpoint "$S3Endpoint" --keyId "$S3AccessKeyID" \
            --secret "$S3AccessKeySecret" --keepMaxReleases 5
    done
done
