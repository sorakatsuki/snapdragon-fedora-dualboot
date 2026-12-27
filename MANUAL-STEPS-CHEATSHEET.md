# Manual Dual-Boot Cheat Sheet — Snapdragon WoA + Fedora 45

When using the **Custom Auto-Boot ISO** built inside `SnapdragonFedoraPrep.exe` (via WSL2 `mkksiso`), **GRUB editing and Anaconda user/locale/Wi-Fi prompts are already automated**. Only UEFI Secure Boot and booting the USB remain manual.

## 0. Before Rebooting (Verify in Windows)
- [ ] **BitLocker** is **OFF** on `C:`.
- [ ] **Fast Startup** is **OFF**.
- [ ] **Unallocated space** created on Disk 0:
  - **Minimum:** `80 GB` (Tier 1 / Workstation / pre-baked OCI)
  - **Recommended:** `120–150 GB` (full local `kernel-vivobook` + Silverblue `bootc` image build on `S5507QAD`)
- [ ] **ISO flashed to USB** with **Fedora Media Writer** (pick `iso\Fedora-45-<device>-Auto.iso` for Omarchy-style automation, or the official Fedora 45 ISO for manual install).
- [ ] *(If pre-baked Vivobook OCI > 3.8 GB)*: Copy `iso\oemdrv-payload\vivobook\` onto an exFAT/ext4 USB partition labeled **`OEMDRV`**.

---

## 1. Disable Secure Boot in UEFI
- Click **"Reboot Straight to UEFI Settings"** in Step 6 of the GUI (`shutdown /r /fw /t 0`), **OR** hold your device's BIOS key at power-on (`F2` ASUS/Dell/Acer/Samsung, `F1` ThinkPad, `F10` HP, `Vol Up + Power` Surface).
- Under **Security → Secure Boot**, set **Secure Boot** to **Disabled**. Save & Exit.

---

## 2. Boot the Fedora 45 `aarch64` USB
- Open the Boot Menu (`ESC` ASUS, `F12` Lenovo/Dell/Acer, `F9` HP, `F10` Samsung, `Vol Down + Power` Surface) and choose your USB stick.
- **Custom Auto-Boot ISO:** Just press **Enter** — Kickstart & device kernel args are already baked in!
- **Stock Fedora ISO only:** Highlight top entry, press **`e`**, append your device kernel args to the `linux` line, and press **`Ctrl+X`**:
  - Snapdragon X Elite / X Plus: `clk_ignore_unused systemd.tpm2_wait=0`
  - Snapdragon 8cx Gen 3 (`SC8280XP`): `clk_ignore_unused systemd.tpm2_wait=0 efi=noruntime arm64.nopauth`
  - *(A ~30 s black screen during boot is normal.)*

---

## 3. Install & First Boot
- **Full Unattended Free-Space mode:** Automatically preserves Windows `C:`, EFI (`--noformat`), Recovery, and OEM partitions and installs into unallocated space.
- **Safe Confirm Disk mode:** Confirm only the unallocated free space in Anaconda (never format Windows `C:` or EFI).
- After rebooting into Fedora:
  - **Pre-baked Vivobook S 15 OCI:** Already has full hardware working! Verify with `bash ~/snapdragon-setup/03-snapdragon-verify-hardware.sh`.
  - **All other Snapdragon laptops / stock ISO:** Run:
    ```bash
    bash ~/snapdragon-setup/02-snapdragon-fedora-setup.sh
    bash ~/snapdragon-setup/03-snapdragon-verify-hardware.sh
    ```
  - **Optional Howdy IR face login (`S5507QAD`):**
    ```bash
    cd ~/vivobook-s15-fedora
    sudo userspace/howdy/install-howdy.sh add "$USER"
    sudo userspace/howdy/install-howdy.sh test-cam
    sudo userspace/howdy/install-howdy.sh pam
    ```

## Safety Warnings & Recovery
- **EC Watchdog (`qcom_hamoa_ec`, `S5507QAD` with `--ec yes`):** **Never** manually run `rmmod qcom_hamoa_ec` or blacklist it. Without continuous SoC `Tj` updates, fans hit 100% after ~70 s and the laptop hard-resets at ~130–210 s.
- **Rollback (Silverblue):** Pick the previous entry in GRUB and run `sudo bootc rollback`.
