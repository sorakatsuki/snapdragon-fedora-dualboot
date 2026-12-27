#!/usr/bin/env bash
# SPDX-License-Identifier: MIT
#
# Omarchy-style automated Fedora 45 aarch64 ISO remastering script (WSL2 ARM64).
# Uses Fedora's official `lorax` / `mkksiso` inside a throwaway Fedora 45 container
# to embed Kickstart (snapdragon-auto.ks), device-specific GRUB kernel args, and
# your setup bundle directly into a bootable ISO.
#
# Optional: --prebake-vivobook compiles BurninChrome/vivobook-s15-fedora kernel +
# Silverblue 45 OCI archive inside WSL2 so Boot #1 has complete hardware working.

set -euo pipefail

BASE_ISO=""
KS_FILE=""
KARGS="clk_ignore_unused systemd.tpm2_wait=0"
BUNDLE_DIR=""
OUT_ISO=""
PREBAKE_VIVOBOOK=0
EC_MODE="yes"
HOWDY_MODE="yes"
WIFI_MODE="yes"
BSP_EXE=""
FEDORA_IMAGE="${FEDORA_IMAGE:-registry.fedoraproject.org/fedora:45}"

while [ $# -gt 0 ]; do
    case "$1" in
        --base-iso) BASE_ISO="${2:?}"; shift 2 ;;
        --ks) KS_FILE="${2:?}"; shift 2 ;;
        --kargs) KARGS="${2:?}"; shift 2 ;;
        --bundle-dir) BUNDLE_DIR="${2:?}"; shift 2 ;;
        --out-iso) OUT_ISO="${2:?}"; shift 2 ;;
        --prebake-vivobook) PREBAKE_VIVOBOOK=1; shift ;;
        --ec) EC_MODE="${2:?}"; shift 2 ;;
        --howdy) HOWDY_MODE="${2:?}"; shift 2 ;;
        --wifi) WIFI_MODE="${2:?}"; shift 2 ;;
        --bsp-exe) BSP_EXE="${2:?}"; shift 2 ;;
        -h|--help) sed -n '2,12p' "$0" | sed 's/^# \?//'; exit 0 ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done

[ -n "$BASE_ISO" ] && [ -f "$BASE_ISO" ] || { echo "ERROR: --base-iso not found: $BASE_ISO" >&2; exit 1; }
[ -n "$KS_FILE" ] && [ -f "$KS_FILE" ] || { echo "ERROR: --ks not found: $KS_FILE" >&2; exit 1; }
[ -n "$OUT_ISO" ] || { echo "ERROR: --out-iso is required" >&2; exit 1; }

ARCH="$(uname -m)"
echo "==> Host arch: $ARCH"
if [ "$ARCH" != "aarch64" ]; then
    echo "WARNING: Expected aarch64 WSL2 host for native kernel builds; detected $ARCH." >&2
fi

if ! command -v podman >/dev/null 2>&1; then
    echo "==> podman not found in WSL2. Attempting to install podman..."
    if command -v apt-get >/dev/null 2>&1; then
        sudo apt-get update && sudo apt-get install -y podman
    elif command -v dnf >/dev/null 2>&1; then
        sudo dnf install -y podman
    else
        echo "ERROR: Install podman in WSL2 first and re-run." >&2
        exit 1
    fi
fi

WORK_DIR="$(mktemp -d "${HOME}/snapdragon-iso-build.XXXXXX")"
STAGE_DIR="$WORK_DIR/stage"
mkdir -p "$STAGE_DIR/snapdragon-bundle"
trap 'rm -rf "$WORK_DIR"' EXIT

if [ -n "$BUNDLE_DIR" ] && [ -d "$BUNDLE_DIR" ]; then
    echo "==> Staging bundle files from $BUNDLE_DIR"
    cp -a "$BUNDLE_DIR/." "$STAGE_DIR/snapdragon-bundle/"
fi

OUT_DIR="$(dirname "$OUT_ISO")"
mkdir -p "$OUT_DIR"

# Optional Vivobook S 15 S5507QAD OCI Pre-Bake (runs BurninChrome/vivobook-s15-fedora in WSL2)
if [ "$PREBAKE_VIVOBOOK" -eq 1 ]; then
    REPO_DIR="$HOME/vivobook-s15-fedora"
    echo "==> Pre-baking BurninChrome/vivobook-s15-fedora Silverblue 45 OCI image..."
    if [ -d "$REPO_DIR/.git" ]; then
        git -C "$REPO_DIR" pull --ff-only
    else
        git clone https://github.com/BurninChrome/vivobook-s15-fedora.git "$REPO_DIR"
    fi

    if [ -n "$BSP_EXE" ] && [ -f "$BSP_EXE" ]; then
        "$REPO_DIR/image/fetch-local.sh" --exe "$BSP_EXE"
    else
        "$REPO_DIR/image/fetch-local.sh"
    fi

    EXISTING_RPMS="$(find "$REPO_DIR/image/local/rpms" -maxdepth 1 -name '*.vivobook*.aarch64.rpm' 2>/dev/null | wc -l | tr -d ' ')"
    if [ "$EXISTING_RPMS" -lt 6 ]; then
        echo "==> Compiling kernel-vivobook on all cores (this takes several hours)..."
        "$REPO_DIR/image/build-kernel.sh"
    else
        echo "==> Found $EXISTING_RPMS existing kernel-vivobook RPMs; skipping recompile."
    fi

    OCI_OUT="$WORK_DIR/vivobook-s15-silverblue-45.oci.tar"
    sudo "$REPO_DIR/image/build.sh" --ec "$EC_MODE" --howdy "$HOWDY_MODE" --wifi "$WIFI_MODE" --oci-archive "$OCI_OUT"

    OCI_BYTES="$(stat -c %s "$OCI_OUT")"
    # ISO9660 single-file limit is ~4 GiB without large-file caveats; place >3.8 GiB into oemdrv-payload/
    if [ "$OCI_BYTES" -le 3900000000 ]; then
        echo "==> Embedding OCI archive inside ISO (/vivobook/vivobook-s15-silverblue-45.oci.tar)"
        mkdir -p "$STAGE_DIR/vivobook"
        mv "$OCI_OUT" "$STAGE_DIR/vivobook/vivobook-s15-silverblue-45.oci.tar"
    else
        OEM_DIR="$OUT_DIR/oemdrv-payload/vivobook"
        mkdir -p "$OEM_DIR"
        mv "$OCI_OUT" "$OEM_DIR/vivobook-s15-silverblue-45.oci.tar"
        echo "NOTE: OCI archive exceeds 3.8 GB ($OCI_BYTES bytes)."
        echo "      Saved separately to: $OEM_DIR/vivobook-s15-silverblue-45.oci.tar"
        echo "      Copy the 'vivobook/' folder onto an exFAT/ext4 USB partition labeled OEMDRV."
    fi
fi

# Remaster official Fedora 45 aarch64 ISO with mkksiso inside Fedora 45 container
echo "==> Remastering ISO with Fedora lorax/mkksiso..."
rm -f "$OUT_ISO"
cp "$KS_FILE" "$WORK_DIR/snapdragon-auto.ks"

podman run --rm --privileged \
    -v "$BASE_ISO:/in/base.iso:ro" \
    -v "$WORK_DIR/snapdragon-auto.ks:/in/snapdragon-auto.ks:ro" \
    -v "$STAGE_DIR:/in/add:ro" \
    -v "$OUT_DIR:/out" \
    -e "KARGS=$KARGS" \
    -e "OUT_NAME=$(basename "$OUT_ISO")" \
    "$FEDORA_IMAGE" bash -euc '
        dnf -y -q install lorax >/dev/null
        echo "Running mkksiso with cmdline: $KARGS"
        mkksiso --ks /in/snapdragon-auto.ks --cmdline "$KARGS" --add /in/add /in/base.iso "/out/$OUT_NAME"
    '

echo "==> Done! Output ISO: $OUT_ISO"
sha256sum "$OUT_ISO"
