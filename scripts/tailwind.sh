#!/usr/bin/env bash
# C5 Lab 2: fetches the pinned Tailwind CSS standalone CLI for this machine into tools/.tailwindcss/ (ignored by git)
# and checks it against the release's sha256sums.txt. No Node.js. Prints the binary's path.
set -euo pipefail
VERSION=v4.3.5
DIR="$(cd "$(dirname "$0")/.." && pwd)/tools/.tailwindcss"

case "$(uname -sm)" in
  "Darwin arm64")  ASSET=tailwindcss-macos-arm64 ;;
  "Darwin x86_64") ASSET=tailwindcss-macos-x64 ;;
  "Linux aarch64") ASSET=tailwindcss-linux-arm64 ;;
  "Linux x86_64")  ASSET=tailwindcss-linux-x64 ;;
  *) echo "Unsupported platform: $(uname -sm)" >&2; exit 1 ;;
esac

BIN="$DIR/$VERSION/$ASSET"
if [[ ! -x "$BIN" ]]; then
  mkdir -p "$DIR/$VERSION"
  BASE="https://github.com/tailwindlabs/tailwindcss/releases/download/$VERSION"
  curl -fsSL -o "$BIN.download" "$BASE/$ASSET"
  curl -fsSL -o "$DIR/$VERSION/sha256sums.txt" "$BASE/sha256sums.txt"
  expected=$(awk -v a="$ASSET" '$2 == a || $2 == "./"a || $2 == "*"a { print $1 }' "$DIR/$VERSION/sha256sums.txt")
  actual=$( (command -v sha256sum >/dev/null && sha256sum "$BIN.download" || shasum -a 256 "$BIN.download") | awk '{ print $1 }')
  if [[ -z "$expected" || "$expected" != "$actual" ]]; then
    rm -f "$BIN.download"
    echo "Checksum mismatch for $ASSET (expected '${expected}', got '$actual')" >&2
    exit 1
  fi
  mv "$BIN.download" "$BIN"
  chmod +x "$BIN"
fi
echo "$BIN"
