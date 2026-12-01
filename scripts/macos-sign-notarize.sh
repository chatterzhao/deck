#!/usr/bin/env bash
# macOS 二进制签名与公证。
#
# 用法：
#   DECK_NOTARY_PROFILE=DeckNotary ./scripts/macos-sign-notarize.sh <binary-path>
#
# 前置条件：
#   - Xcode 命令行工具（xcrun notarytool / stapler）
#   - 钥匙串中有 Developer ID Application 证书
#   - 已用 notarytool store-credentials 建立 keychain profile（脚本会在缺失时交互创建）
#
# 硬规矩：App 专用密码与 p12 口令只用 read -s 从终端读取，
# 绝不写入本文件、绝不进 git、绝不出现在命令行参数中。
set -euo pipefail

log() { printf '%s\n' "$*"; }
die() { printf '❌ %s\n' "$*" >&2; exit 1; }
need() { command -v "$1" >/dev/null 2>&1 || die "缺少命令：$1"; }

BINARY="${1:-}"
[ -n "$BINARY" ] || die "用法: $0 <binary-path>"
[ -f "$BINARY" ] || die "二进制不存在: $BINARY"
[ "$(uname -s)" = "Darwin" ] || die "该脚本只适用于 macOS"

need codesign
need xcrun
need ditto
need security

NT="$(xcrun -f notarytool 2>/dev/null || true)"
STAPLER="$(xcrun -f stapler 2>/dev/null || true)"
[ -x "$NT" ] || die "找不到 notarytool，请安装 Xcode"

PROFILE="${DECK_NOTARY_PROFILE:-DeckNotary}"
KEYCHAIN="${HOME}/Library/Keychains/login.keychain-db"

dev_id() {
    security find-identity -v -p codesigning 2>/dev/null \
        | sed -n 's/.*"\(Developer ID Application: [^"]*\)".*/\1/p' \
        | head -n 1 || true
}

verify_profile() {
    local out rc=0
    out="$("$NT" history --keychain-profile "$PROFILE" 2>&1)" || rc=$?
    if printf '%s' "$out" | grep -qiE 'agreement.*(missing|expired)|403.*agreement'; then
        printf '%s\n' "$out" | head -n 3
        die 'Apple 开发者协议未签或已过期。请到 https://developer.apple.com/account 接受后重跑。'
    fi
    [ "$rc" -eq 0 ] || {
        printf '%s\n' "$out" | head -n 3
        die "公证 profile '$PROFILE' 验证失败（退出码 $rc）。"
    }
    log "== 复用公证 profile: $PROFILE =="
}

create_profile() {
    if [[ "${DECK_ALLOW_PROFILE_CREATE:-0}" != "1" ]]; then
        die "公证 profile '$PROFILE' 不存在。请在交互式终端执行：DECK_ALLOW_PROFILE_CREATE=1 DECK_NOTARY_PROFILE=$PROFILE $0 <binary>，届时按提示输入 Apple ID / Team ID / App 专用密码。"
    fi
    [ -t 0 ] || die "已允许创建 profile，但当前不是交互式终端，无法安全读取密码。"
    local apple_id team_id password
    read -rp 'Apple ID: ' apple_id
    read -rp 'Team ID（如 N2566Z4264）: ' team_id
    log 'App 专用密码在 https://account.apple.com →「登录与安全」→「App 专用密码」生成，'
    log '不是 Apple ID 登录密码。输入时不回显。'
    read -rsp 'App 专用密码: ' password
    echo
    "$NT" store-credentials "$PROFILE" \
        --apple-id "$apple_id" --team-id "$team_id" --password "$password" \
        --keychain "$KEYCHAIN"
    unset password
    verify_profile
}

ensure_profile() {
    local out rc=0
    out="$("$NT" history --keychain-profile "$PROFILE" 2>&1)" || rc=$?
    case "$out" in
        *"No Keychain password item found"*|*"keychain password item"*)
            create_profile
            return
            ;;
    esac
    verify_profile
}

ID="$(dev_id)"
[ -n "$ID" ] || die "钥匙串中未找到 Developer ID Application 证书。请从 Apple Developer 下载 .p12 并导入登录钥匙串。"
log "== 签名身份: $ID =="

ensure_profile

ZIP="${BINARY%.*}-notarized.zip"
log "== codesign: $BINARY =="
codesign --force --sign "$ID" --options runtime --timestamp "$BINARY"
codesign --verify --strict --verbose=2 "$BINARY"

log "== 提交公证: $ZIP =="
rm -f "$ZIP"
ditto -c -k --keepParent "$BINARY" "$ZIP"
SUBMISSION="$("$NT" submit "$ZIP" --keychain-profile "$PROFILE" --wait 2>&1)" || {
    printf '%s\n' "$SUBMISSION" | tail -n 20
    die '公证提交失败。'
}
printf '%s\n' "$SUBMISSION" | tail -n 8

if ! printf '%s' "$SUBMISSION" | grep -q 'status: Accepted'; then
    SUB_ID="$(printf '%s' "$SUBMISSION" | sed -n 's/.*id: "\([^"]*\)".*/\1/p' | head -n 1)"
    [ -n "$SUB_ID" ] && "$NT" log "$SUB_ID" --keychain-profile "$PROFILE" | tail -n 30
    die '公证未通过，见上方日志。'
fi

# zip 不能装订票据；Gatekeeper 对已公证的 Developer ID 二进制走在线校验。
log "== Gatekeeper 校验 =="
if spctl -a -vvv -t execute "$BINARY" 2>&1 | grep -q 'Notarized Developer ID'; then
    log "✅ 已签名并公证: $BINARY"
else
    spctl -a -vvv -t execute "$BINARY" 2>&1 | tail -n 5
    die 'Gatekeeper 未确认公证结果。'
fi

log "分发包: $ZIP"
[ -x "$STAPLER" ] && log "提示: .pkg 需 Developer ID Installer 证书签名后可用 stapler 装订。"
