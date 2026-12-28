# Snapdragon WoA — Fedora 45 Auto-Installer (Omarchy-Style)

Windows 11 ARM64 WPF GUI tool, Kickstart generator, WSL2 `mkksiso` ISO remastering pipeline, and universal Linux setup scripts for dual-booting **Fedora 45 (`aarch64`, Silverblue or Workstation)** alongside Windows 11 on **24 Snapdragon Windows-on-ARM laptop profiles** — including full hardware bring-up for the **ASUS Vivobook S 15 (`S5507QAD`)** via [`BurninChrome/vivobook-s15-fedora`](https://github.com/BurninChrome/vivobook-s15-fedora).

> [!IMPORTANT]
> **Testers Needed:** This tool and its automation scripts have **only been tested on the author's system configuration**:
> - **Model:** ASUS Vivobook S 15 (`S5507QAD` / `S5507QA_S5507QAD`)
> - **SoC:** Snapdragon X Elite (`X1E78100`)
> - **RAM:** 32 GB
> - **BIOS:** `S5507QAD.368`
> - **OS:** Windows 11 Pro + Fedora Silverblue 45 (`aarch64`)
>
> All other Snapdragon laptop models, RAM/BIOS variants, and **Fedora Workstation 45** setups are **untested**. If you try this on a different configuration, please open an issue or pull request with your results (model, BIOS version, Fedora edition, and output from `03-snapdragon-verify-hardware.sh`).

## Supported Snapdragon Laptops (24 Profiles)

Auto-detects the local laptop or lets you target any model manually. *(Profiles other than `S5507QAD` / 32 GB / BIOS `.368` / Silverblue 45 are based on upstream Fedora/kernel documentation and still need community testing.)*

- **ASUS:** Vivobook S 15 (`S5507QAD`/`S5507QA` X1E — full custom OCI + EC/s2idle + Howdy), Vivobook S 15 (`X1P-42-100` Purwa), Zenbook A14 (`UX3407QA`/`UX3407RA`), Zenbook A16 (`UX3607OA`)
- **Lenovo:** ThinkPad T14s Gen 6 (**Tier 1**), ThinkPad T14s Gen 7, Yoga Slim 7x (**Tier 1**), ThinkBook 16 Gen 7 QOY, ThinkPad X13s Gen 1 (`8cx Gen 3`, **Tier 1**)
- **Dell:** XPS 13 9345 (**Tier 1**), Inspiron 14 Plus 7441, Latitude 7455
- **Microsoft Surface:** Surface Laptop 7 (13.8" & 15"), Surface Pro (11th Edition), Windows Dev Kit 2023 (`8cx Gen 3`)
- **HP:** EliteBook Ultra G1q, OmniBook X 14, EliteBook 6 G1q, OmniBook 5
- **Acer:** Swift 14 AI (`SF14-11`), Swift Go 14 AI (`SFG14-01`)
- **Samsung:** Galaxy Book4 Edge (14" & 16")
- **Generic Fallback:** Any Snapdragon X / 8cx laptop via Fedora 45 Stubble CHID-to-DTB auto-selection

## Omarchy-Style Automation Features

- **1-Click Qualcomm-Compatible GPT + FAT32 Bootable USB Creator:** Raw-written ISO9660 images (Fedora Media Writer / `dd`) often appear as MBR/FAT16 offset-0 media that Qualcomm Snapdragon UEFI refuses to boot. `SnapdragonFedoraPrep.exe` (and `-CreateQualcommUsbDisk <N>`) formats your USB drive as **GPT + FAT32 (`FEDORA45`)**, extracts the ISO natively (`Mount-DiskImage` + `robocopy`, with `7z` fallback), automatically detects whether `images\pxeboot\vmlinuz` is missing Stubble `.dtbauto` sections (as shipped on `Fedora-Silverblue-Installer-45-1.4.aarch64.iso`, which causes a black-screen reboot on Snapdragon X) and swaps in the exact matching official Fedora `kernel-uki-dtbloader` (`vmlinuz-dtbloader.efi`) via Windows 11's built-in `tar.exe`, patches `EFI\BOOT\grub.cfg` with `clk_ignore_unused pd_ignore_unused systemd.tpm2_wait=0` (and strips `quiet` on the primary install entry), optionally adds `inst.ks=hd:LABEL=FEDORA45:/snapdragon-auto.ks` (unattended install **without needing WSL2**!), and bundles `snapdragon-setup\`. You can also patch an existing USB in place with `scripts\01-snapdragon-windows-prep.ps1 -FixUsbDrive E`. *(Tip: boot from a USB-A port, not USB-C, on Snapdragon X laptops.)*
- **Single-form Kickstart generator (`snapdragon-auto.ks`):** Name, username, locally SHA-512 hashed password (`$6$`, pure C# verified byte-for-byte against `openssl passwd -6`), hostname, timezone, keyboard, optional Wi-Fi SSID/PSK, LUKS2 encryption, and Safe Confirm vs. Full Unattended free-space dual-boot (**never emits `clearpart`** — Windows `C:`, EFI, Recovery, and OEM partitions stay intact).
- **Automated ISO remastering via WSL2 (`scripts/build-snapdragon-auto-iso-wsl.sh`):** Uses Fedora's official `lorax`/`mkksiso` inside a throwaway `fedora:45` container to bake Kickstart + device-specific GRUB kernel args (`clk_ignore_unused pd_ignore_unused systemd.tpm2_wait=0`, plus `efi=noruntime arm64.nopauth` on `8cx Gen 3`) directly into `iso/Fedora-45-<device>-Auto.iso` — eliminating manual GRUB `e` editing.
- **Optional Vivobook S 15 S5507QAD OCI Pre-Bake:** Compiles `kernel-vivobook` + builds the Silverblue 45 OCI image inside WSL2 *before* rebooting so Boot #1 has complete hardware working (automatically splits >3.8 GB archives into `oemdrv-payload/` for an `OEMDRV` USB partition).
- **1-Click UEFI Reboot Shortcut:** Guarded `shutdown /r /fw /t 0` button to jump straight into UEFI settings to disable Secure Boot.
- **Universal Linux scripts:** `02-snapdragon-fedora-setup.sh` auto-detects the laptop and routes `S5507QAD`/`S5507QA` (X1E) to `02a-vivobook-s15-silverblue-setup.sh` and all other models to `scmi-cpufreq` + persistent kernel args + `qcom-firmware-extract`.

## Contents

| Path | Description |
|---|---|
| `SnapdragonFedoraPrep\` | Source code for the `.NET 9` WPF ARM64 6-step GUI app |
| `scripts\build-snapdragon-auto-iso-wsl.sh` | WSL2 ARM64 `lorax`/`mkksiso` ISO remastering + optional Vivobook OCI pre-bake |
| `scripts\01-snapdragon-windows-prep.ps1` | Standalone PowerShell CLI pre-flight & prep helper |
| `scripts\02-snapdragon-fedora-setup.sh` | Universal post-install setup script for all Snapdragon X / 8cx laptops |
| `scripts\02a-vivobook-s15-silverblue-setup.sh` | Dedicated `S5507QAD` Silverblue 45 + `BurninChrome/vivobook-s15-fedora` setup |
| `scripts\03-snapdragon-verify-hardware.sh` | Universal post-reboot hardware verification |
| `MANUAL-STEPS-CHEATSHEET.md` | Quick reference for UEFI, USB boot, and recovery |
| `CREDITS.md` | Full attribution for upstream projects and contributors |

## System Requirements (Windows 11 WPF GUI Tool)

- **OS & Architecture:** Windows 11 ARM64 (`win-arm64`)
- **Runtime (to run `SnapdragonFedoraPrep.exe`):** `.NET 9 Desktop Runtime (ARM64)` (`Microsoft.WindowsDesktop.App 9.x`)
- **SDK (to build from source):** `.NET 9 SDK`
- **Privileges:**
  - *Standard user* is sufficient for read-only hardware/disk audit, ISO download & SHA-256 verification, Kickstart generation, and bundle export.
  - *Administrator (UAC)* is required only for Secure Boot status checks, guarded `C:` partition shrinking, and the 1-click UEFI reboot shortcut (`shutdown /r /fw /t 0`).
- **Optional dependencies:**
  - **WSL2 (ARM64 distro, e.g. Ubuntu) + `podman`:** Needed only for automated ISO remastering (`lorax`/`mkksiso`) and optional `S5507QAD` Silverblue OCI pre-bake (`~60 GB` free inside WSL2 if compiling `kernel-vivobook`).
  - **`winget`:** Needed only for 1-click installation of Fedora Media Writer (manual flashing works too).
- **Storage, USB & Network:**
  - `80 GB+` unallocated space for Fedora (`120–150 GB` recommended if compiling `kernel-vivobook` locally on `S5507QAD`)
  - `~3–6 GB` free on Windows for the base Fedora ISO and remastered Auto-ISO
  - `8 GB+` USB flash drive (`16 GB+` if embedding or pairing a pre-baked OCI archive on an `OEMDRV` partition)
  - Internet connection for downloading Fedora ISOs, optional ASUS BSP 1.367 (`~170 MB`), and container packages

## Building from Source

```powershell
dotnet publish SnapdragonFedoraPrep\SnapdragonFedoraPrep.csproj -c Release -r win-arm64 --self-contained false -p:PublishSingleFile=true -o dist
dist\SnapdragonFedoraPrep.exe --self-test
```

## Credits & Acknowledgements

See [CREDITS.md](CREDITS.md) for the complete list of authors, links, and licenses. Built on the work of:

- **[BurninChrome/vivobook-s15-fedora](https://github.com/BurninChrome/vivobook-s15-fedora)** — Silverblue 45 `bootc` image, DT overlays, `kernel-vivobook`, EC/s2idle, Howdy, Wi-Fi watchdog, and self-test tooling.
- **[Omarchy Linux](https://omarchy.org)** — Inspiration for the single-form configuration and `cidata`/Kickstart unattended install experience.
- **Fedora Project / Snapdragon WoA** — [Snapdragon WoA Laptop Install Guide](https://fedoraproject.org/wiki/Snapdragon_WoA_Laptop_Install), Fedora `releases.json` feed, Stubble `.dtbauto` boot, `lorax`/`mkksiso`, Anaconda Kickstart, and [Fedora Media Writer](https://github.com/FedoraQt/MediaWriter).
- **`qcom-firmware-extract` & the `#aarch64-laptops` community** — Including `bingo1991`, `HurlyDesousa`, Ramshouriesh R, Anvesh Jain P, Alexandru Marc Serdeliuc, `Icecream95`, Jens Glathe, Nicolas Derumigny, Aleksandrs Vinarskis, Elliot Huang, `boltgolt`, and `starfish`.

## License

MIT — see [LICENSE](LICENSE). Bundled `.NET` NuGet dependency notices, the public-domain SHA-512 crypt specification, and external runtime component licenses are documented in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Unofficial community tool; no ASUS, Qualcomm, Microsoft, or Fedora binaries are redistributed.
