# Manual Dual-Boot Cheat Sheet — Snapdragon WoA + Fedora 45

When using the **Custom Auto-Boot ISO** built inside `SnapdragonFedoraPrep.exe` (via WSL2 `mkksiso`), **GRUB editing and Anaconda user/locale/Wi-Fi prompts are already automated**. Only UEFI Secure Boot and booting the USB remain manual.

## 0. Before Rebooting (Verify in Windows)
- [ ] **BitLocker** is **OFF** on `C:`.
- [ ] **Fast Startup** is **OFF**.
- [ ] **Unallocated space** created on Disk 0:
  - **Minimum:** `80 GB` (Tier 1 / Workstation / pre-baked OCI)
  - **Recommended:** `120–150 GB` (full local `kernel-vivobook` + Silverblue `bootc` image build on `S5507QAD`)
- [ ] **Qualcomm-compatible GPT + FAT32 USB created** using the built-in **"Create Qualcomm GPT + FAT32 Bootable USB"** button in `SnapdragonFedoraPrep.exe` (Step 4) — *or* `-CreateQualcommUsbDisk <N>` in `scripts\01-snapdragon-windows-prep.ps1` (or patch an existing USB in place with `-FixUsbDrive E`).
  - *Why not Fedora Media Writer / `dd`?* Raw-written ISO9660 images show up as MBR/FAT16 offset-0 media that Qualcomm Snapdragon UEFI refuses to boot. GPT + FAT32 (`FEDORA45`) with patched `EFI\BOOT\grub.cfg` boots natively!
  - *Silverblue 45 ISO bug (auto-fixed):* `Fedora-Silverblue-Installer-45-1.4.aarch64.iso` ships a plain `kernel-core` `vmlinuz` (0 Stubble `.dtbauto` sections), causing Snapdragon X laptops to black-screen and reboot. The tool automatically detects the exact kernel version from `initrd.img`, downloads the matching official Fedora `kernel-uki-dtbloader` RPM, extracts `vmlinuz-dtbloader.efi` with Windows 11's built-in `tar.exe`, swaps it in (saving `vmlinuz.stock-bak`), adds `pd_ignore_unused`, and removes `quiet` from the primary install entry.
- [ ] *(Optional — if pre-baked Vivobook OCI > 3.8 GB)*: Copy `iso\oemdrv-payload\vivobook\` onto an exFAT/ext4 USB partition labeled **`OEMDRV`**.

---

## 1. Disable Secure Boot in UEFI
- Click **"Reboot Straight to UEFI Settings"** in Step 6 of the GUI (`shutdown /r /fw /t 0`), **OR** hold your device's BIOS key at power-on (`F2` ASUS/Dell/Acer/Samsung, `F1` ThinkPad, `F10` HP, `Vol Up + Power` Surface).
- Under **Security → Secure Boot**, set **Secure Boot** to **Disabled**. Save & Exit.

---

## 2. Boot the Fedora 45 `aarch64` USB
- **Plug the USB drive into a USB-A port (not USB-C)** to avoid the early-boot Snapdragon X USB-C disconnect bug (`rhbz#2524935`).
- Open the Boot Menu (`ESC` ASUS, `F12` Lenovo/Dell/Acer, `F9` HP, `F10` Samsung, `Vol Down + Power` Surface) and choose **`UEFI: <your USB drive>`**.
- **GPT + FAT32 USB / Custom Auto-ISO:** Just press **Enter** on **`Install Fedora 45`** — device kernel args (and optional Kickstart) are already baked in! *(Expect a ~30 s black screen while the display driver initializes.)*
- **Stock raw ISO only:** Highlight top entry, press **`e`**, append your device kernel args to the `linux` line, and press **`Ctrl+X`**:
  - Snapdragon X Elite / X Plus: `clk_ignore_unused pd_ignore_unused systemd.tpm2_wait=0`
  - Snapdragon 8cx Gen 3 (`SC8280XP`): `clk_ignore_unused pd_ignore_unused systemd.tpm2_wait=0 efi=noruntime arm64.nopauth`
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
