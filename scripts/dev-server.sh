#!/usr/bin/env bash
# Local Jellyfin 12 test server for Jump Start development (Linux x64 / WSL).
#
#   scripts/dev-server.sh setup     download Jellyfin + jellyfin-ffmpeg into .jellyfin-dev/ (no sudo)
#   scripts/dev-server.sh install   build Jump Start (Release) and copy JumpStart.dll into the server
#   scripts/dev-server.sh run       run the server in the foreground on http://127.0.0.1:18096
#
# The server listens on 127.0.0.1 only. Everything lives in .jellyfin-dev/, which git ignores.
# Never point this server at real media folders.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DEV="$ROOT/.jellyfin-dev"
PORT=18096

JELLYFIN_VERSION="12.4"
JELLYFIN_URL="https://repo.jellyfin.org/files/server/linux/latest-stable/amd64/jellyfin_${JELLYFIN_VERSION}-amd64.tar.gz"
# repo.jellyfin.org publishes no checksum files; these were recorded at first download (2026-12-07).
# If "latest-stable" moves on, the check fails on purpose: update the version and hash together.
JELLYFIN_SHA256="e835e224571ac9186eed1d2239eeb0e972ab31eb61ade44594289afc94c15875"

FFMPEG_FILE="jellyfin-ffmpeg_8.1.3-2_portable_linux64-gpl.tar.xz"
FFMPEG_URL="https://repo.jellyfin.org/files/ffmpeg/linux/latest-8.x/amd64/${FFMPEG_FILE}"
FFMPEG_SHA256="1df84d04c4322902dba81c290508cdf3d89524d210b9fe03154bea6c4e3bfbb6"

download() { # url file sha256
  if [[ ! -f "$2" ]]; then
    echo "Downloading $1"
    curl -fsSL -o "$2.partial" "$1"
    mv "$2.partial" "$2"
  fi
  echo "$3  $2" | sha256sum --check --status || { echo "Checksum mismatch for $2" >&2; exit 1; }
}

setup() {
  mkdir -p "$DEV"/{data,config,cache,log,ffmpeg}
  download "$JELLYFIN_URL" "$DEV/jellyfin.tar.gz" "$JELLYFIN_SHA256"
  download "$FFMPEG_URL" "$DEV/ffmpeg/$FFMPEG_FILE" "$FFMPEG_SHA256"
  [[ -x "$DEV/jellyfin/jellyfin" ]] || tar -xzf "$DEV/jellyfin.tar.gz" -C "$DEV"
  [[ -x "$DEV/ffmpeg/ffmpeg" ]] || tar -xJf "$DEV/ffmpeg/$FFMPEG_FILE" -C "$DEV/ffmpeg"

  if [[ ! -f "$DEV/config/network.xml" ]]; then
    cat > "$DEV/config/network.xml" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<NetworkConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
  <LocalNetworkAddresses>
    <string>127.0.0.1</string>
  </LocalNetworkAddresses>
  <InternalHttpPort>${PORT}</InternalHttpPort>
  <EnableIPv6>false</EnableIPv6>
  <EnableUPnP>false</EnableUPnP>
</NetworkConfiguration>
EOF
  fi
  echo "Ready. Next: scripts/dev-server.sh install && scripts/dev-server.sh run"
}

install_plugin() {
  dotnet build "$ROOT/src/JumpStart/JumpStart.csproj" -c Release
  local target="$DEV/data/plugins/JumpStart_0.1.0.0"
  mkdir -p "$target"
  # Copy then rename: a running server memory-maps the loaded DLL, so it must never be overwritten in place.
  cp "$ROOT/src/JumpStart/bin/Release/net10.0/JumpStart.dll" "$target/JumpStart.dll.new"
  mv -f "$target/JumpStart.dll.new" "$target/JumpStart.dll"
  echo "Installed into $target (restart the server to load it)."
}

run() {
  [[ -x "$DEV/jellyfin/jellyfin" ]] || { echo "Run 'scripts/dev-server.sh setup' first." >&2; exit 1; }
  echo "Jellyfin on http://127.0.0.1:${PORT} (Ctrl+C to stop). Log: $DEV/log/console.log"
  cd "$DEV"
  ./jellyfin/jellyfin \
    --datadir "$DEV/data" --configdir "$DEV/config" --cachedir "$DEV/cache" --logdir "$DEV/log" \
    --ffmpeg "$DEV/ffmpeg/ffmpeg" 2>&1 | tee -a "$DEV/log/console.log"
}

case "${1:-}" in
  setup) setup ;;
  install) install_plugin ;;
  run) run ;;
  *) echo "Usage: $0 {setup|install|run}" >&2; exit 2 ;;
esac
