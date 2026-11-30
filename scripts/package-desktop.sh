#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 1 ]]; then
  echo "Usage: $0 /path/to/deck" >&2
  exit 1
fi

DECK_PATH="$(realpath "$1")"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DESKTOP="$ROOT/desktop"
CONFIGURATION="${CONFIGURATION:-release}"
TRIPLE="$(rustc -vV | awk '/^host:/ { print $2 }')"
EXTENSION=""
if [[ "$OSTYPE" == "msys" || "$OSTYPE" == "cygwin" ]]; then
  EXTENSION=".exe"
fi

cd "$DESKTOP"
mkdir -p src-tauri/bin
cp "$DECK_PATH" "src-tauri/bin/deck-$TRIPLE$EXTENSION"
npm ci
npm test
npm run build
npx tauri build --configuration "$CONFIGURATION"

find "$DESKTOP/src-tauri/target/$CONFIGURATION/bundle" -type f \( -name 'deck-desktop' -o -name 'deck-desktop.exe' \) -print0 |
while IFS= read -r -d '' binary; do
  cp "$DECK_PATH" "$(dirname "$binary")/deck"
done

echo "Desktop package complete. Deck CLI copied next to bundled executables."
