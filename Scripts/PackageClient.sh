#!/usr/bin/env bash
# Builds, cooks and packages the client-only game on a Mac or Linux machine, into Builds/Client/<Platform>/<Config>.
# Usage: Scripts/PackageClient.sh [Development|Shipping] [Mac|Linux]
#
# Needs the same source engine as on Windows, built on this machine, and UE_ROOT pointing at it: export it, or put
#   UE_ROOT=/Users/me/UE5_8
# in Scripts/Config.local.sh (git-ignored). On a Mac also Xcode, in the version range the engine accepts
# (Engine/Config/Apple/Apple_SDK.json). The Windows counterpart is PackageClient.bat.
set -euo pipefail

SCRIPTS_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
VAESEN_ROOT="$(dirname "$SCRIPTS_DIR")"
if [ -f "$SCRIPTS_DIR/Config.local.sh" ]; then
    # shellcheck source=/dev/null
    source "$SCRIPTS_DIR/Config.local.sh"
fi

CONFIG="${1:-Development}"
case "$(uname -s)" in
    Darwin) HOST_PLATFORM=Mac ;;
    *) HOST_PLATFORM=Linux ;;
esac
PLATFORM="${2:-$HOST_PLATFORM}"
if [ "$PLATFORM" != "$HOST_PLATFORM" ]; then
    echo "ERROR: this machine packages $HOST_PLATFORM, not $PLATFORM." >&2
    exit 1
fi

UAT="${UE_ROOT:-}/Engine/Build/BatchFiles/RunUAT.sh"
if [ -z "${UE_ROOT:-}" ] || [ ! -f "$UAT" ]; then
    echo "ERROR: Unreal Engine not found. Set UE_ROOT to the source engine folder (see the top of this script)." >&2
    exit 1
fi

OUT_DIR="$VAESEN_ROOT/Builds/Client/$PLATFORM/$CONFIG"

"$UAT" BuildCookRun \
    -project="$VAESEN_ROOT/VaesenGame/VaesenGame.uproject" \
    -noP4 -utf8output -unattended \
    -client \
    -platform="$PLATFORM" -clientconfig="$CONFIG" \
    -build -cook -stage -pak -package -archive \
    -archivedirectory="$OUT_DIR"

echo
echo "Client packaged to $OUT_DIR"
