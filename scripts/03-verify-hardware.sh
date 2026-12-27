#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
#
# Post-reboot hardware verification for Fedora Silverblue 45 on ASUS Vivobook S 15 (S5507QAD).

set -u

REPO_DIR="${HOME}/vivobook-s15-fedora"
PASS=0
WARN=0
FAIL=0

pass() { printf '  \033[1;32m[PASS]\033[0m %s\n' "$*"; PASS=$((PASS + 1)); }
warn() { printf '  \033[1;33m[WARN]\033[0m %s\n' "$*"; WARN=$((WARN + 1)); }
fail() { printf '  \033[1;31m[FAIL]\033[0m %s\n' "$*"; FAIL=$((FAIL + 1)); }
sect() { printf '\n\033[1;34m=== %s ===\033[0m\n' "$*"; }

sect "Deployment & Kernel"
echo "  Kernel: $(uname -r) ($(uname -m))"
if command -v bootc >/dev/null 2>&1; then
    bootc status 2>/dev/null | sed 's/^/  /' || warn "bootc status failed (try sudo bootc status)"
else
    warn "bootc command not available"
fi

CMDLINE="$(cat /proc/cmdline)"
echo "  Cmdline: $CMDLINE"
[[ "$CMDLINE" == *"systemd.tpm2_wait=0"* ]] && pass "systemd.tpm2_wait=0 present" || warn "systemd.tpm2_wait=0 missing (may add 90s boot delay)"
[[ "$CMDLINE" == *"qcom_hamoa_ec.allow_suspend=1"* ]] && pass "qcom_hamoa_ec.allow_suspend=1 present (s2idle enabled)" || warn "qcom_hamoa_ec.allow_suspend=1 not present"

sect "Kernel Modules"
MODULES="$(lsmod | awk '{print $1}')"
for m in scmi_cpufreq ath12k qcom_hamoa_ec; do
    if printf '%s\n' "$MODULES" | grep -qx "$m"; then
        pass "Module loaded: $m"
    else
        if [ "$m" = "qcom_hamoa_ec" ]; then
            warn "Module not loaded: $m (expected if --ec no or stock kernel)"
        else
            warn "Module not loaded: $m"
        fi
    fi
done

sect "Battery & Power"
if command -v upower >/dev/null 2>&1; then
    BAT_DEV="$(upower -e 2>/dev/null | grep -i battery | head -n1 || true)"
    if [ -n "$BAT_DEV" ]; then
        pass "Battery detected: $BAT_DEV"
        upower -i "$BAT_DEV" | grep -E 'state|percentage|energy-rate|time to' | sed 's/^/    /' || true
    else
        fail "No battery device reported by upower (check QAD ADSP firmware)"
    fi
else
    warn "upower not installed"
fi

sect "Audio (Speakers / Headphone / Mics)"
if command -v aplay >/dev/null 2>&1; then
    if aplay -l 2>/dev/null | grep -qi 'Vivobook'; then
        pass "ALSA card X1E80100-ASUS-Vivobook-S15 detected"
    else
        fail "Vivobook ALSA card not found (check DT overlay 10-audio & UCM)"
        aplay -l 2>/dev/null | sed 's/^/    /' || true
    fi
else
    warn "aplay not installed"
fi
if command -v wpctl >/dev/null 2>&1; then
    wpctl status 2>/dev/null | sed -n '/Sinks:/,/Filters:/p' | sed 's/^/    /' || true
fi

sect "Cameras & Video Nodes"
VIDEO_NODES="$(find /dev -maxdepth 1 -name 'video*' 2>/dev/null | sort)"
if [ -n "$VIDEO_NODES" ]; then
    VIDEO_COUNT="$(printf '%s\n' "$VIDEO_NODES" | wc -l | tr -d ' ')"
    pass "Found $VIDEO_COUNT V4L2 /dev/video* nodes"
else
    warn "No /dev/video* nodes found (requires patched kernel-vivobook)"
fi
if command -v cam >/dev/null 2>&1; then
    cam -l 2>/dev/null | sed 's/^/    /' || true
fi

sect "GPU & Graphics"
if command -v glxinfo >/dev/null 2>&1; then
    RENDERER="$(glxinfo -B 2>/dev/null | grep -i 'OpenGL renderer' || true)"
    if printf '%s' "$RENDERER" | grep -qiE 'adreno|freedreno|turnip'; then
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

if [ -x "$REPO_DIR/tools/selftest.sh" ]; then
    sect "Upstream vivobook-s15-fedora selftest.sh"
    bash "$REPO_DIR/tools/selftest.sh" || warn "selftest.sh reported warnings/failures"
fi

sect "Summary"
echo "  PASS: $PASS | WARN: $WARN | FAIL: $FAIL"
if [ -d "$REPO_DIR/userspace/howdy" ]; then
    echo
    echo "Optional Howdy IR face login commands:"
    echo "  cd \"$REPO_DIR\""
    echo "  sudo userspace/howdy/install-howdy.sh add \"\$USER\""
    echo "  sudo userspace/howdy/install-howdy.sh test-cam"
    echo "  sudo userspace/howdy/install-howdy.sh pam"
fi
echo
echo "Recovery reminder: If any future image fails to boot, pick the previous GRUB entry and run: sudo bootc rollback"
