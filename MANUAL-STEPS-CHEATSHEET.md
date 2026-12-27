# Manual Dual-Boot Cheat Sheet — ASUS Vivobook S 15 (S5507QAD) + Fedora Silverblue 45

This sheet covers only the steps that cannot run automatically inside Windows or Linux (UEFI/BIOS, USB boot, GRUB edit, and Anaconda disk selection).

## 0. Before Rebooting (Verify in Windows)
- [ ] **BitLocker** is **OFF** on `C:`.
- [ ] **Fast Startup** is **OFF**.
- [ ] **Unallocated space** created on Disk 0:
  - **Minimum:** `80 GB` (Stage 1 / external kernel RPMs)
  - **Recommended:** `120–150 GB` (full local `kernel-vivobook` + Silverblue `bootc` image build)
  - *Note on this laptop:* Disk 0 currently has an existing **2.00 GB System/EFI** partition + **46.83 GB Unknown** partition after `C:`. Decide whether to reuse/delete them in Anaconda or leave them untouched and shrink `C:`.
- [ ] **Fedora Silverblue 45 `aarch64` ISO** flashed to a USB drive using **Fedora Media Writer** (`Fedora-Silverblue-Installer-45-1.4.aarch64.iso`, SHA-256 verified).
- [ ] **Linux Transfer Bundle** (`02-fedora-silverblue-setup.sh`, `03-verify-hardware.sh`, and optional `firmware-backup/` or ASUS BSP `.exe`) copied to a separate FAT32/exFAT USB stick or accessible folder.

---

## 1. Disable Secure Boot in ASUS UEFI
1. Reboot the laptop and **hold/tap `F2`** until ASUS UEFI BIOS Utility appears.
2. Press **`F7`** (Advanced Mode) if needed → **Security** → **Secure Boot**.
3. Set **Secure Boot Control** to **Disabled** *(required for the unsigned patched `kernel-vivobook` kernel)*.
4. Press **`F10`** → **Save & Exit**.

---

## 2. Boot the Fedora Silverblue 45 `aarch64` USB
1. Plug in the flashed Fedora USB stick.
2. Power on and **tap `ESC`** to open the boot device menu.
3. Select your **USB Flash Drive** (UEFI).

---

## 3. Edit GRUB Boot Entry (Required Workaround)
1. Highlight **`Install Fedora 45`** (top entry).
2. Press **`e`** to edit.
3. Move to the end of the line starting with `linux` (or `linuxefi`) and append:
   ```text
   clk_ignore_unused systemd.tpm2_wait=0
   ```
4. Press **`Ctrl+X`** to boot.
5. **Expected:** The screen may stay black for ~30 seconds before the installer appears. This is normal.

---

## 4. Install Fedora Silverblue 45 Alongside Windows (Anaconda)
1. Select language/keyboard and enter **Installation Destination**.
2. Select the internal NVMe SSD (`MTFDKBA1T0QFM-1BD1AABGB`).
3. Choose **Custom** / **Automatic using free unallocated space**:
   - **DO NOT** format or delete `C:` (`OS` NTFS), the **Windows EFI** partition, **Recovery**, or **`MYASUS`**.
   - Mount/assign only your **new unallocated space** for Fedora Silverblue.
   - *(Tip: Sharing the existing EFI partition at `/boot/efi` without formatting it keeps Windows Boot Manager intact.)*
4. Finish installation and reboot (remove the USB stick when prompted).

---

## 5. First Boot into Stock Fedora Silverblue 45
1. Complete the welcome wizard (Wi-Fi + create your user account).
2. **IMPORTANT:** Do **NOT** run `rpm-ostree install` on stock Silverblue! `bootc switch` refuses deployments with locally layered packages (if you did, run `sudo rpm-ostree reset && systemctl reboot`).

---

## 6. Run the Automated Hardware Bring-Up Script
Plug in your USB transfer bundle (or copy the `vivobook-bundle` folder into `~/`), open **Terminal**, and run:

```bash
cd /path/to/your/bundle
bash 02-fedora-silverblue-setup.sh
```

By default, your exported script is configured with:
- `--full` — compiles `kernel-vivobook` in a Fedora container (**several hours, keep plugged into AC power!**)
- `--ec yes` — enables experimental `qcom-hamoa-ec` fan control + `s2idle` suspend
- `--howdy yes` — includes Howdy IR face login support
- `--wifi yes` — disables Wi-Fi power save + installs `ath12k` stall watchdog

*(Optional fast path first: `bash 02-fedora-silverblue-setup.sh --stage1-fast` takes ~15 min using the stock kernel for GPU, battery, audio, mics, Wi-Fi, and Bluetooth; run `--full` later.)*

---

## 7. Verify Everything After Reboot
```bash
bash 03-verify-hardware.sh
```

### Optional: Enroll Howdy IR Face Login
```bash
cd ~/vivobook-s15-fedora
sudo userspace/howdy/install-howdy.sh add "$USER"
sudo userspace/howdy/install-howdy.sh test-cam
sudo userspace/howdy/install-howdy.sh pam
```

---

## Safety Warnings & Recovery
- **EC Watchdog (`qcom_hamoa_ec`):** With `--ec yes`, **never** manually run `rmmod qcom_hamoa_ec` or blacklist it. Without continuous SoC temperature (`Tj`) updates, the fans ramp to 100% after ~70 s and the laptop **hard-resets** after ~130–210 s.
- **Rollback:** Stock Silverblue stays in GRUB as the fallback entry. If a build fails to boot, pick the previous entry in GRUB and run:
  ```bash
  sudo bootc rollback
  ```
- **Updates:** To update later:
  ```bash
  cd ~/vivobook-s15-fedora && git pull && sudo image/build.sh --ec yes --switch && systemctl reboot
  ```
