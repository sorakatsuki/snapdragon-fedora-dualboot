#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
#
# Universal post-install bring-up for ANY Snapdragon Windows-on-ARM laptop
# running Fedora 45 (Silverblue or Workstation, aarch64).
#
# Auto-detects the laptop via /proc/device-tree/model, compatible string, and DMI:
#   - ASUS Vivobook S 15 S5507QAD / S5507QA (X1E) on Silverblue -> runs 02a-vivobook-s15-silverblue-setup.sh
#   - All other Snapdragon X Elite / X Plus / 8cx Gen 3 laptops -> configures scmi-cpufreq,
#     persistent kernel args, and runs qcom-firmware-extract (or guides toolbox on Silverblue).

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

log()  { printf '\n\033[1;34m==>\033[0m %s\n' "$*"; }
warn() { printf '\033[1;33m[WARN]\033[0m %s\n' "$*" >&2; }

ARCH="$(uname -m)"
if [ "$ARCH" != "aarch64" ]; then
    echo "ERROR: Expected aarch64, got $ARCH" >&2
    exit 1
fi

MODEL=""
[ -r /proc/device-tree/model ] && MODEL="$(tr -d '\0' </proc/device-tree/model)"
[ -z "$MODEL" ] && [ -r /sys/class/dmi/id/product_name ] && MODEL="$(tr -d '\0' </sys/class/dmi/id/product_name)"

COMPAT=""
[ -r /proc/device-tree/compatible ] && COMPAT="$(tr '\0' ' ' </proc/device-tree/compatible)"

IS_OSTREE=0
[ -f /run/ostree-booted ] && IS_OSTREE=1

# Load profile marker if written by Kickstart %post
if [ -f /etc/snapdragon-fedora-profile.conf ]; then
    # shellcheck disable=SC1091
    . /etc/snapdragon-fedora-profile.conf
fi

log "Detected Snapdragon Hardware"
echo "  Model:      ${MODEL:-unknown}"
echo "  Compatible: ${COMPAT:-unknown}"
echo "  Variant:    $([ "$IS_OSTREE" -eq 1 ] && echo 'Fedora Silverblue (ostree/bootc)' || echo 'Fedora Workstation (dnf)')"

# Route ASUS Vivobook S 15 S5507QAD / S5507QA (X1E80100, NOT Purwa X1P42100) to full bring-up
if [[ "$MODEL" == *"S5507QAD"* || "$MODEL" == *"S5507QA"* || "$COMPAT" == *"x1e80100-asus-vivobook-s15"* ]] \
   && [[ "$COMPAT" != *"x1p42100"* ]]; then
    if [ "${PREBAKED_OCI:-no}" = "yes" ]; then
        log "This Vivobook S 15 was installed from a pre-baked OCI image!"
        echo "Running hardware verification..."
        exec bash "$SCRIPT_DIR/03-snapdragon-verify-hardware.sh"
    fi
    if [ "$IS_OSTREE" -eq 1 ] && [ -f "$SCRIPT_DIR/02a-vivobook-s15-silverblue-setup.sh" ]; then
        log "Routing to Vivobook S 15 Silverblue 45 full bring-up script..."
        exec bash "$SCRIPT_DIR/02a-vivobook-s15-silverblue-setup.sh" "$@"
    fi
fi

# 1. Persistent scmi-cpufreq module
log "Step 1/3: Enabling scmi-cpufreq CPU frequency scaling"
echo scmi-cpufreq | sudo tee /etc/modules-load.d/scmi-cpufreq.conf >/dev/null
sudo modprobe scmi_cpufreq 2>/dev/null || warn "Could not modprobe scmi_cpufreq yet (will load on reboot)"

# 2. Persistent kernel arguments
log "Step 2/3: Checking persistent kernel command-line arguments"
KARGS_NEEDED=(clk_ignore_unused systemd.tpm2_wait=0)
if [[ "$COMPAT" == *"sc8280xp"* || "${SOC_FAMILY:-}" == "Snapdragon8cxGen3" ]]; then
    KARGS_NEEDED+=(efi=noruntime arm64.nopauth)
fi

CMDLINE="$(cat /proc/cmdline)"
MISSING_KARGS=()
for k in "${KARGS_NEEDED[@]}"; do
    [[ "$CMDLINE" == *"$k"* ]] || MISSING_KARGS+=("$k")
done

if [ ${#MISSING_KARGS[@]} -gt 0 ]; then
    echo "Adding missing kernel args: ${MISSING_KARGS[*]}"
    if [ "$IS_OSTREE" -eq 1 ] && command -v rpm-ostree >/dev/null 2>&1; then
        ARGS=()
        for k in "${MISSING_KARGS[@]}"; do ARGS+=("--append-if-missing=$k"); done
        sudo rpm-ostree kargs "${ARGS[@]}"
    elif command -v grubby >/dev/null 2>&1; then
        sudo grubby --update-kernel=ALL --args="${MISSING_KARGS[*]}"
    else
        warn "Could not update bootloader automatically; add manually: ${MISSING_KARGS[*]}"
    fi
else
    echo "All required kernel args are already active."
fi

# 3. Qualcomm firmware extraction
log "Step 3/3: Firmware check & extraction (qcom-firmware-extract)"
if [ "$IS_OSTREE" -eq 1 ]; then
    warn "Fedora Silverblue has a read-only /usr."
    echo "For Tier 1 laptops (ThinkPad T14s Gen 6, X13s, Yoga Slim 7x, Dell XPS 13 9345), upstream linux-firmware is usually enough."
    echo "If GPU/audio/battery firmware is missing, extract it from Windows inside a toolbox and stage into /usr/lib/firmware/updates/ via a local bootc layer."
else
    if ! command -v qcom-firmware-extract >/dev/null 2>&1; then
        echo "Installing qcom-firmware-extract from updates-testing..."
        sudo dnf --enable-repo=updates-testing install -y qcom-firmware-extract || \
            warn "Could not install qcom-firmware-extract; ensure internet is connected."
    fi
    if command -v qcom-firmware-extract >/dev/null 2>&1; then
        sudo qcom-firmware-extract || warn "qcom-firmware-extract reported an error (ensure BitLocker is off on Windows)."
        sudo dracut --regenerate-all --force
    fi
fi

log "Setup complete! Reboot to apply changes, then run:"
echo "  bash \"$SCRIPT_DIR/03-snapdragon-verify-hardware.sh\""
