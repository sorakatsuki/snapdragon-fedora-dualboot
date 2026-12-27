#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
#
# Universal post-reboot hardware verification for Fedora 45 (Silverblue or Workstation)
# on Snapdragon X Elite, Snapdragon X Plus, and Snapdragon 8cx Gen 3 laptops.

set -u

REPO_DIR="${HOME}/vivobook-s15-fedora"
PASS=0
WARN=0
FAIL=0

pass() { printf '  \033[1;32m[PASS]\033[0m %s\n' "$*"; PASS=$((PASS + 1)); }
warn() { printf '  \033[1;33m[WARN]\033[0m %s\n' "$*"; WARN=$((WARN + 1)); }
fail() { printf '  \033[1;31m[FAIL]\033[0m %s\n' "$*"; FAIL=$((FAIL + 1)); }
sect() { printf '\n\033[1;34m=== %s ===\n\033[0m' "$*"; }

MODEL=""
[ -r /proc/device-tree/model ] && MODEL="$(tr -d '\0' </proc/device-tree/model)"
[ -z "$MODEL" ] && [ -r /sys/class/dmi/id/product_name ] && MODEL="$(tr -d '\0' </sys/class/dmi/id/product_name)"
COMPAT=""
[ -r /proc/device-tree/compatible ] && COMPAT="$(tr '\0' ' ' </proc/device-tree/compatible)"

IS_VIVOBOOK_X1E=0
if [[ "$MODEL" == *"S5507QAD"* || "$MODEL" == *"S5507QA"* || "$COMPAT" == *"x1e80100-asus-vivobook-s15"* ]] && [[ "$COMPAT" != *"x1p42100"* ]]; then
    IS_VIVOBOOK_X1E=1
fi
IS_8CX3=0
[[ "$COMPAT" == *"sc8280xp"* ]] && IS_8CX3=1

sect "Hardware, Deployment & Kernel"
echo "  Model:      ${MODEL:-unknown}"
echo "  Compatible: ${COMPAT:-unknown}"
echo "  Kernel:     $(uname -r) ($(uname -m))"
if command -v bootc >/dev/null 2>&1 && [ -f /run/ostree-booted ]; then
    bootc status 2>/dev/null | sed 's/^/  /' || warn "bootc status failed (try sudo bootc status)"
fi

CMDLINE="$(cat /proc/cmdline)"
echo "  Cmdline:    $CMDLINE"
[[ "$CMDLINE" == *"systemd.tpm2_wait=0"* ]] && pass "systemd.tpm2_wait=0 present" || warn "systemd.tpm2_wait=0 missing (may add 90s boot delay)"
if [ "$IS_8CX3" -eq 1 ]; then
    [[ "$CMDLINE" == *"efi=noruntime"* ]] && pass "efi=noruntime present (8cx Gen 3)" || warn "efi=noruntime missing (recommended for 8cx Gen 3)"
    [[ "$CMDLINE" == *"arm64.nopauth"* ]] && pass "arm64.nopauth present (8cx Gen 3)" || warn "arm64.nopauth missing (recommended for 8cx Gen 3)"
fi
if [ "$IS_VIVOBOOK_X1E" -eq 1 ]; then
    [[ "$CMDLINE" == *"qcom_hamoa_ec.allow_suspend=1"* ]] && pass "qcom_hamoa_ec.allow_suspend=1 present (s2idle enabled)" || warn "qcom_hamoa_ec.allow_suspend=1 not present"
fi

sect "Kernel Modules"
MODULES="$(lsmod | awk '{print $1}')"
if printf '%s\n' "$MODULES" | grep -qx "scmi_cpufreq"; then
    pass "Module loaded: scmi_cpufreq"
else
    warn "Module not loaded: scmi_cpufreq"
fi
if printf '%s\n' "$MODULES" | grep -qEx "ath12k|ath11k_pci|ath11k"; then
    pass "Qualcomm Wi-Fi module loaded ($(printf '%s\n' "$MODULES" | grep -Ex 'ath12k|ath11k_pci|ath11k' | tr '\n' ' '))"
else
    warn "No ath12k/ath11k Wi-Fi module loaded"
fi
if [ "$IS_VIVOBOOK_X1E" -eq 1 ]; then
    printf '%s\n' "$MODULES" | grep -qx "qcom_hamoa_ec" \
        && pass "Module loaded: qcom_hamoa_ec" \
        || warn "Module not loaded: qcom_hamoa_ec (expected if --ec no or stock kernel)"
fi

sect "Battery & Power"
if command -v upower >/dev/null 2>&1; then
    BAT_DEV="$(upower -e 2>/dev/null | grep -i battery | head -n1 || true)"
    if [ -n "$BAT_DEV" ]; then
        pass "Battery detected: $BAT_DEV"
        upower -i "$BAT_DEV" | grep -E 'state|percentage|energy-rate|time to' | sed 's/^/    /' || true
    else
        fail "No battery device reported by upower (check ADSP firmware)"
    fi
else
    warn "upower not installed"
fi

sect "Audio (Speakers / Headphone / Mics)"
if command -v aplay >/dev/null 2>&1; then
    if aplay -l 2>/dev/null | grep -qiE 'Vivobook|SC8280XP|X1E80100|X1P42100|qcom|card [0-9]+:'; then
        pass "ALSA sound card detected"
        aplay -l 2>/dev/null | grep '^card ' | sed 's/^/    /' || true
    else
        fail "No ALSA sound card detected (check firmware / UCM)"
    fi
else
    warn "aplay not installed"
fi

sect "Cameras & Video Nodes"
VIDEO_NODES="$(find /dev -maxdepth 1 -name 'video*' 2>/dev/null | sort)"
if [ -n "$VIDEO_NODES" ]; then
    VIDEO_COUNT="$(printf '%s\n' "$VIDEO_NODES" | wc -l | tr -d ' ')"
    pass "Found $VIDEO_COUNT V4L2 /dev/video* nodes"
else
    warn "No /dev/video* nodes found"
fi
if command -v cam >/dev/null 2>&1; then
    cam -l 2>/dev/null | sed 's/^/    /' || true
fi

sect "GPU & Graphics"
if command -v glxinfo >/dev/null 2>&1; then
    RENDERER="$(glxinfo -B 2>/dev/null | grep -i 'OpenGL renderer' || true)"
    if printf '%s' "$RENDERER" | grep -qiE 'adreno|freedreno|turnip|fd[0-9]'; then
        pass "$RENDERER"
    elif [ -n "$RENDERER" ]; then
        warn "$RENDERER (software renderer?)"
    else
        warn "Could not query OpenGL renderer (run inside graphical session)"
    fi
elif command -v vulkaninfo >/dev/null 2>&1; then
    vulkaninfo --summary 2>/dev/null | grep -E 'deviceName|driverName' | sed 's/^/    /' || true
else
    warn "Neither glxinfo nor vulkaninfo installed; check Settings -> About -> Graphics"
fi

sect "Wi-Fi & Networking"
if command -v nmcli >/dev/null 2>&1; then
    WIFI_STATE="$(nmcli -t -f TYPE,STATE,CONNECTION dev 2>/dev/null | grep '^wifi:' | head -n1 || true)"
    if [ -n "$WIFI_STATE" ]; then
        pass "Wi-Fi device: $WIFI_STATE"
    else
        warn "No Wi-Fi device reported by nmcli"
    fi
else
    warn "nmcli not installed"
fi

sect "UEFI Dual-Boot Entries"
if command -v efibootmgr >/dev/null 2>&1; then
    if efibootmgr 2>/dev/null | tee /dev/stderr | grep -qi 'Windows Boot Manager'; then
        pass "Windows Boot Manager UEFI entry preserved"
    else
        warn "Windows Boot Manager not found in efibootmgr output (try sudo efibootmgr)"
    fi
else
    warn "efibootmgr not installed"
fi

if [ "$IS_VIVOBOOK_X1E" -eq 1 ] && [ -x "$REPO_DIR/tools/selftest.sh" ]; then
    sect "Upstream vivobook-s15-fedora selftest.sh"
    bash "$REPO_DIR/tools/selftest.sh" || warn "selftest.sh reported warnings/failures"
fi

sect "Summary"
echo "  PASS: $PASS | WARN: $WARN | FAIL: $FAIL"
if [ "$IS_VIVOBOOK_X1E" -eq 1 ] && [ -d "$REPO_DIR/userspace/howdy" ]; then
    echo
    echo "Optional Howdy IR face login commands:"
    echo "  cd \"$REPO_DIR\""
    echo "  sudo userspace/howdy/install-howdy.sh add \"\$USER\""
    echo "  sudo userspace/howdy/install-howdy.sh test-cam"
    echo "  sudo userspace/howdy/install-howdy.sh pam"
fi
echo
echo "Recovery reminder: If using Silverblue and an image fails to boot, pick the previous GRUB entry and run: sudo bootc rollback"
