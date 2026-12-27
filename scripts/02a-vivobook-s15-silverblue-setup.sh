#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
#
# Automated post-install bring-up for Fedora Silverblue 45 (aarch64)
# on ASUS Vivobook S 15 S5507QAD (Snapdragon X Elite X1E78100).
#
# Uses https://github.com/BurninChrome/vivobook-s15-fedora
# Defaults match user configuration: Full kernel build + EC/s2idle ON + Howdy ON + Wi-Fi watchdog ON.
#
# Usage:
#   bash 02a-vivobook-s15-silverblue-setup.sh [options]
#
# Options:
#   --full                 Build kernel-vivobook + complete Silverblue image (default)
#   --stage1-fast          Skip kernel build (~15 min; stock kernel + overlays + firmware + audio/GPU/Wi-Fi)
#   --rebuild-kernel       Force rebuilding kernel-vivobook even if RPMs already exist
#   --ec yes|no            EC fan control + s2idle suspend (default: yes)
#   --howdy yes|no         Howdy IR face login support (default: yes)
#   --wifi yes|no          Wi-Fi 7 (ath12k) power-save off + stall watchdog (default: yes)
#   --bsp-exe PATH         Use local official ASUS BSP .exe for firmware & logo
#   --firmware-dir PATH    Use local directory containing the 6 S5507QAD firmware files
#   --repo-dir PATH        Checkout directory (default: $HOME/vivobook-s15-fedora)
#   --no-logo              Skip ASUS boot logo extraction
#   --no-reboot            Do not prompt to reboot after switching
#   -y, --yes              Non-interactive confirmation for prompts
#   -h, --help             Show this help

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_URL="https://github.com/BurninChrome/vivobook-s15-fedora.git"
REPO_DIR="${HOME}/vivobook-s15-fedora"
DEFAULT_BSP_NAME="SOCPackage_forWebSite_Qualcomm_Z_V1.367.7800.0_44984.exe"
DEFAULT_BSP_SHA256="90bb38a0e60085ce5cd43ab8583d84843c36cc7763d457241f022c8b032867bc"

REQUIRED_FW=(
    "qcadsp8380.mbn"
    "adsp_dtbs.elf"
    "qccdsp8380.mbn"
    "cdsp_dtbs.elf"
    "qcdxkmsuc8380.mbn"
    "qcvss8380.mbn"
)

MODE="full"
REBUILD_KERNEL=0
EC_MODE="yes"
HOWDY_MODE="yes"
WIFI_MODE="yes"
BSP_EXE=""
FW_DIR=""
NO_LOGO=0
NO_REBOOT=0
ASSUME_YES=0

while [ $# -gt 0 ]; do
    case "$1" in
        --full) MODE="full"; shift ;;
        --stage1-fast) MODE="stage1"; shift ;;
        --rebuild-kernel) REBUILD_KERNEL=1; shift ;;
        --ec) EC_MODE="${2:?missing value for --ec}"; shift 2 ;;
        --howdy) HOWDY_MODE="${2:?missing value for --howdy}"; shift 2 ;;
        --wifi) WIFI_MODE="${2:?missing value for --wifi}"; shift 2 ;;
        --bsp-exe) BSP_EXE="${2:?missing value for --bsp-exe}"; shift 2 ;;
        --firmware-dir) FW_DIR="${2:?missing value for --firmware-dir}"; shift 2 ;;
        --repo-dir) REPO_DIR="${2:?missing value for --repo-dir}"; shift 2 ;;
        --no-logo) NO_LOGO=1; shift ;;
        --no-reboot) NO_REBOOT=1; shift ;;
        -y|--yes) ASSUME_YES=1; shift ;;
        -h|--help) sed -n '2,28p' "$0" | sed 's/^# \?//'; exit 0 ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done

for opt_name in EC_MODE HOWDY_MODE WIFI_MODE; do
    val="${!opt_name}"
    if [[ "$val" != "yes" && "$val" != "no" ]]; then
        echo "ERROR: $opt_name must be 'yes' or 'no', got '$val'." >&2
        exit 2
    fi
done

log()  { printf '\n\033[1;34m==>\033[0m %s\n' "$*"; }
warn() { printf '\033[1;33m[WARN]\033[0m %s\n' "$*" >&2; }
err()  { printf '\033[1;31m[ERROR]\033[0m %s\n' "$*" >&2; }

confirm() {
    local prompt="$1"
    if [ "$ASSUME_YES" -eq 1 ]; then
        return 0
    fi
    local ans
    read -r -p "$prompt [y/N]: " ans
    [[ "$ans" =~ ^[Yy]([Ee][Ss])?$ ]]
}

if [ "$(id -u)" -eq 0 ]; then
    err "Run this script as your normal user (not sudo). It will invoke sudo only for image/build.sh --switch."
    exit 1
fi

# Auto-detect offline BSP package or firmware-backup directory alongside the script
if [ -z "$BSP_EXE" ]; then
    for candidate in \
        "$SCRIPT_DIR/$DEFAULT_BSP_NAME" \
        "$SCRIPT_DIR/../firmware/$DEFAULT_BSP_NAME" \
        "$SCRIPT_DIR/firmware/$DEFAULT_BSP_NAME"; do
        if [ -f "$candidate" ]; then
            BSP_EXE="$(readlink -f "$candidate")"
            break
        fi
    done
fi

if [ -z "$FW_DIR" ]; then
    for candidate in \
        "$SCRIPT_DIR/firmware-backup" \
        "$SCRIPT_DIR/../firmware-backup" \
        "$SCRIPT_DIR/firmware"; do
        if [ -d "$candidate" ]; then
            FW_DIR="$(readlink -f "$candidate")"
            break
        fi
    done
fi

log "Pre-flight checks"
ARCH="$(uname -m)"
if [ "$ARCH" != "aarch64" ]; then
    err "Expected aarch64 architecture, detected: $ARCH"
    exit 1
fi

if [ -f /etc/os-release ]; then
    # shellcheck disable=SC1091
    . /etc/os-release
    echo "OS: ${PRETTY_NAME:-unknown} (VARIANT_ID=${VARIANT_ID:-unknown})"
    if [[ "${ID:-}" != "fedora" ]]; then
        warn "Expected Fedora; continuing anyway."
    fi
fi

if ! command -v rpm-ostree >/dev/null 2>&1 && ! command -v bootc >/dev/null 2>&1; then
    err "Neither bootc nor rpm-ostree found. This script targets Fedora Silverblue 45."
    exit 1
fi

for tool in git podman df; do
    if ! command -v "$tool" >/dev/null 2>&1; then
        err "Required tool missing: $tool"
        exit 1
    fi
done

PRODUCT_NAME=""
if [ -r /sys/class/dmi/id/product_name ]; then
    PRODUCT_NAME="$(tr -d '\0' </sys/class/dmi/id/product_name)"
fi
BIOS_VER=""
if [ -r /sys/class/dmi/id/bios_version ]; then
    BIOS_VER="$(tr -d '\0' </sys/class/dmi/id/bios_version)"
fi
echo "Hardware: ${PRODUCT_NAME:-unknown} | BIOS: ${BIOS_VER:-unknown} | Kernel: $(uname -r)"
if [[ "$PRODUCT_NAME" != *"S5507"* ]]; then
    warn "DMI product name '$PRODUCT_NAME' does not contain 'S5507'."
    confirm "Continue anyway?" || exit 1
fi

# Check free disk space in /var
VAR_FREE_KB="$(df -Pk /var | awk 'NR==2 {print $4}')"
VAR_FREE_GB="$((VAR_FREE_KB / 1024 / 1024))"
echo "Free space on /var: ${VAR_FREE_GB} GB"

EXISTING_RPMS=0
if [ -d "$REPO_DIR/image/local/rpms" ]; then
    EXISTING_RPMS="$(find "$REPO_DIR/image/local/rpms" -maxdepth 1 -name '*.vivobook*.aarch64.rpm' 2>/dev/null | wc -l | tr -d ' ')"
fi

NEED_KERNEL_BUILD=0
if [ "$MODE" = "full" ] && { [ "$REBUILD_KERNEL" -eq 1 ] || [ "$EXISTING_RPMS" -lt 6 ]; }; then
    NEED_KERNEL_BUILD=1
fi

if [ "$NEED_KERNEL_BUILD" -eq 1 ]; then
    MIN_GB=75
else
    MIN_GB=15
fi

if [ "$VAR_FREE_GB" -lt "$MIN_GB" ]; then
    err "Insufficient free space in /var: ${VAR_FREE_GB} GB available, at least ${MIN_GB} GB required."
    if [ "$NEED_KERNEL_BUILD" -eq 1 ]; then
        echo "Tip: Free space or re-run with --stage1-fast (needs only 15 GB)." >&2
    fi
    exit 1
fi

# Check for layered rpm-ostree packages (bootc switch refuses dirty deployments)
if command -v rpm-ostree >/dev/null 2>&1; then
    if rpm-ostree status 2>/dev/null | grep -qE '^\s*(LayeredPackages|LocalPackages):'; then
        warn "Locally layered packages detected in rpm-ostree status."
        warn "bootc switch refuses deployments with local layering. You may need: sudo rpm-ostree reset && systemctl reboot"
        confirm "Continue anyway?" || exit 1
    fi
fi

# Print summary and EC warning
echo
echo "Planned configuration:"
echo "  Mode:          $MODE $([ "$NEED_KERNEL_BUILD" -eq 1 ] && echo '(will compile kernel-vivobook — several hours)' || echo '(no kernel compile this run)')"
echo "  EC + s2idle:   $EC_MODE"
echo "  Howdy IR:      $HOWDY_MODE"
echo "  Wi-Fi watch:   $WIFI_MODE"
echo "  Repo dir:      $REPO_DIR"
echo "  Local BSP exe: ${BSP_EXE:-none (will download from ASUS)}"
echo "  Firmware dir:  ${FW_DIR:-none}"

if [ "$EC_MODE" = "yes" ]; then
    echo
    printf '\033[1;33m*** IMPORTANT EC SAFETY WARNING (qcom_hamoa_ec) ***\033[0m\n'
    echo "With --ec yes enabled, the EC expects a continuous SoC Tj temperature stream."
    echo "The patched kernel driver handles this safely (including s2idle enter/exit),"
    echo "but you must NEVER manually unload (rmmod) or blacklist qcom_hamoa_ec."
    echo "Without Tj updates the fans ramp to 100% after ~70s and the laptop hard-resets at ~130-210s."
    echo
fi

confirm "Proceed with setup?" || { echo "Aborted."; exit 0; }

# 1. Clone or update vivobook-s15-fedora
log "Step 1/4: Fetching BurninChrome/vivobook-s15-fedora"
if [ -d "$REPO_DIR/.git" ]; then
    echo "Updating existing checkout at $REPO_DIR..."
    git -C "$REPO_DIR" pull --ff-only
else
    git clone "$REPO_URL" "$REPO_DIR"
fi

cd "$REPO_DIR"
mkdir -p image/local/firmware image/local/logo image/local/rpms

# 2. Populate firmware and logo
log "Step 2/4: Staging firmware and boot logo"
FW_READY=1
for f in "${REQUIRED_FW[@]}"; do
    if [ ! -f "image/local/firmware/$f" ]; then
        FW_READY=0
        break
    fi
done

if [ "$FW_READY" -eq 1 ] && { [ "$NO_LOGO" -eq 1 ] || [ -f "image/local/logo/bgrt-fallback.png" ]; }; then
    echo "image/local/firmware (and logo) already populated."
elif [ -n "$BSP_EXE" ]; then
    echo "Using local ASUS BSP package: $BSP_EXE"
    ACTUAL_SHA="$(sha256sum "$BSP_EXE" | awk '{print tolower($1)}')"
    if [ "$ACTUAL_SHA" != "$DEFAULT_BSP_SHA256" ]; then
        err "SHA-256 mismatch for $BSP_EXE"
        err "  Expected: $DEFAULT_BSP_SHA256"
        err "  Actual:   $ACTUAL_SHA"
        exit 1
    fi
    FETCH_ARGS=(--exe "$BSP_EXE")
    [ "$NO_LOGO" -eq 1 ] && FETCH_ARGS+=(--no-logo)
    image/fetch-local.sh "${FETCH_ARGS[@]}"
else
    # Try official ASUS BSP download via fetch-local.sh; fall back to firmware-backup if present
    FETCH_ARGS=()
    [ "$NO_LOGO" -eq 1 ] && FETCH_ARGS+=(--no-logo)
    if ! image/fetch-local.sh "${FETCH_ARGS[@]}"; then
        warn "fetch-local.sh failed (possibly no access to ASUS CDN)."
        if [ -n "$FW_DIR" ]; then
            COPIED=0
            for f in "${REQUIRED_FW[@]}"; do
                if [ -f "$FW_DIR/$f" ]; then
                    cp -v "$FW_DIR/$f" image/local/firmware/
                    COPIED=$((COPIED + 1))
                fi
            done
            if [ "$COPIED" -eq "${#REQUIRED_FW[@]}" ]; then
                echo "Copied all 6 required firmware files from $FW_DIR."
            else
                err "Only found $COPIED of ${#REQUIRED_FW[@]} required firmware files in $FW_DIR."
                echo "Missing firmware files (expected in image/local/firmware/):" >&2
                printf '  %s\n' "${REQUIRED_FW[@]}" >&2
                exit 1
            fi
        else
            err "No offline firmware directory found. Pass --bsp-exe or --firmware-dir."
            exit 1
        fi
    fi
fi

# 3. Kernel build (Full mode only)
log "Step 3/4: Kernel preparation"
if [ "$NEED_KERNEL_BUILD" -eq 1 ]; then
    echo "Building kernel-vivobook in a Fedora container (this takes several hours — keep plugged into AC power)..."
    image/build-kernel.sh
else
    if [ "$MODE" = "full" ]; then
        echo "Found $EXISTING_RPMS existing kernel-vivobook RPMs in image/local/rpms/; skipping rebuild."
    else
        echo "Stage 1 fast mode: keeping stock Fedora 45 kernel (audio, GPU, battery, Wi-Fi, BT work; cameras/Fn/EC need --full)."
    fi
fi

# 4. Build Silverblue image and switch
log "Step 4/4: Building Silverblue image and staging deployment"
if ! sudo image/build.sh --ec "$EC_MODE" --howdy "$HOWDY_MODE" --wifi "$WIFI_MODE" --switch; then
    warn "image/build.sh --switch returned an error."
    echo "If the image finished building but 'bootc switch' refused, you can try the rpm-ostree fallback:"
    echo "  sudo rpm-ostree rebase ostree-unverified-image:containers-storage:localhost/vivobook-s15-silverblue:45"
    echo "  sudo rpm-ostree kargs --append-if-missing=systemd.tpm2_wait=0 --append-if-missing=plymouth.force-scale=2"
    exit 1
fi

log "Complete!"
echo "Next steps after reboot:"
echo "  1. Reboot into the new deployment (stock Silverblue remains in GRUB as fallback / 'sudo bootc rollback')."
echo "  2. Run verification:  bash \"$SCRIPT_DIR/03-snapdragon-verify-hardware.sh\""
if [ "$HOWDY_MODE" = "yes" ]; then
    echo "  3. Optional Howdy IR face login enrollment:"
    echo "       cd \"$REPO_DIR\""
    echo "       sudo userspace/howdy/install-howdy.sh add \"\$USER\""
    echo "       sudo userspace/howdy/install-howdy.sh test-cam"
    echo "       sudo userspace/howdy/install-howdy.sh pam"
fi
if [ "$MODE" = "stage1" ]; then
    echo "  4. When ready for cameras, Fn keys, video decode, and EC/suspend, re-run with --full."
fi

if [ "$NO_REBOOT" -eq 0 ]; then
    if confirm "Reboot now into the new Fedora Silverblue 45 image?"; then
        systemctl reboot
    fi
fi
