#!/usr/bin/env bash
set -euo pipefail

# 用法：package-desktop.sh /path/to/deck [--target app|dmg|mas|all] [--skip-checks]
# 第一个参数仍是 CLI 二进制路径；后面是可选开关。大包脚本会复用它。
DECK_PATH=""
TARGET="all"
SKIP_CHECKS=0
while [[ $# -gt 0 ]]; do
  case "$1" in
    --target) TARGET="${2:-all}"; shift 2 ;;
    --skip-checks) SKIP_CHECKS=1; shift ;;
    *) DECK_PATH="$1"; shift ;;
  esac
done

if [[ -z "$DECK_PATH" ]]; then
  echo "Usage: $0 /path/to/deck [--target app|dmg|mas|all] [--skip-checks]" >&2
  exit 1
fi

DECK_PATH="$(realpath "$DECK_PATH")"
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

if [[ "$SKIP_CHECKS" != "1" ]]; then
  npm ci
  npm test
fi
npm run build

case "$TARGET" in
  app|mas) npx tauri build --configuration "$CONFIGURATION" --bundles app ;;
  dmg|all) npx tauri build --configuration "$CONFIGURATION" --bundles dmg,app ;;
  *) echo "未知 target: $TARGET" >&2; exit 2 ;;
esac

find "$DESKTOP/src-tauri/target/$CONFIGURATION/bundle" -type f \( -name 'deck-desktop' -o -name 'deck-desktop.exe' \) -print0 |
while IFS= read -r -d '' binary; do
  cp "$DECK_PATH" "$(dirname "$binary")/deck"
done

echo "Desktop package complete ($TARGET). Deck CLI copied next to bundled executables."
