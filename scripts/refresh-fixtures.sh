#!/usr/bin/env bash
# Refresh the vendored wire-v1 fixtures from a pinned Holocron release.
#
# To bump the Holocron contract the SDK is tested against, edit
# HOLOCRON_RELEASE below, run this script, and commit the resulting
# diff under tests/Holocron.Sdk.Tests/fixtures/. CI's wire-fixtures job
# re-runs the script and fails the build if the committed file drifts
# from the pin.
set -euo pipefail

HOLOCRON_RELEASE="v0.38.0"

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dest="$repo_root/tests/Holocron.Sdk.Tests/fixtures/wire-v1-fixtures.json"
url="https://raw.githubusercontent.com/jedi-knights/holocron/${HOLOCRON_RELEASE}/docs/wire-v1-fixtures.json"

mkdir -p "$(dirname "$dest")"
curl --fail --silent --show-error --location "$url" --output "$dest"
echo "refreshed $dest from holocron $HOLOCRON_RELEASE ($(wc -c <"$dest") bytes)"
