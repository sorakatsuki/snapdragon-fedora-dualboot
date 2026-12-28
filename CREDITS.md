# Credits & Sources

This Windows 11 ARM64 WPF prep tool and dual-boot automation kit builds directly
on the research, tooling, and open-source contributions of the Fedora Project
and the Snapdragon X Elite / `#aarch64-laptops` Linux community.

> **Disclaimer:** This is an unofficial community project and is **not**
> affiliated with or endorsed by ASUS, Qualcomm, Microsoft, or the Fedora
> Project. No proprietary ASUS/Qualcomm firmware, BIOS images, Windows drivers,
> or Fedora ISO images are redistributed in this repository.

## Primary Inspiration & Backend Integration

| Project | Author(s) | Source | License | Role in This Repo |
|---|---|---|---|---|
| **vivobook-s15-fedora** | BurninChrome & contributors | https://github.com/BurninChrome/vivobook-s15-fedora | MIT (scripts/hooks/UCM/docs), BSD-3-Clause (DT), GPL-2.0-only (kernel patches) | Primary inspiration and Linux bring-up backend: Fedora Silverblue 45 `bootc` image workflow, DT overlays merged into UKI `.dtbauto`, `kernel-vivobook` patch series, ASUS BSP 1.367 firmware extraction metadata, `qcom-hamoa-ec` / `s2idle` safety notes, Howdy IR setup, Wi-Fi watchdog, and `tools/selftest.sh` |
| **Fedora Snapdragon WoA Install Guide** | Fedora Project, Hans de Goede & contributors | https://fedoraproject.org/wiki/Snapdragon_WoA_Laptop_Install | CC-BY-SA-4.0 (docs) | Official Fedora `aarch64` Snapdragon installation guidance, `releases.json` metadata feed, `clk_ignore_unused pd_ignore_unused systemd.tpm2_wait=0` (+ `efi=noruntime arm64.nopauth` on `8cx Gen 3`), `scmi-cpufreq`, and `qcom-firmware-extract` |
| **Fedora `kernel-uki-dtbloader` & `stubble`** | Fedora Project / Ubuntu / systemd contributors | https://github.com/ubuntu/stubble | GPL-2.0-only (kernel), LGPL-2.1-or-later (`stubble` / `systemd-stub`), BSD-3-Clause / GPL-2.0-only (DTBs) | Automatic CHID-to-DTB `.dtbauto` boot stub downloaded directly from Fedora mirrors when an ISO ships plain `kernel-core` `vmlinuz` |
| **Omarchy Linux** | DHH / Basecamp & contributors | https://omarchy.org | MIT (conceptual inspiration only) | UX inspiration for single-form automated installation and `cidata`/Kickstart-style unattended provisioning (no source code copied) |
| **Fedora `lorax` (`mkksiso`) & Anaconda Kickstart** | Fedora Project | https://github.com/weldr/lorax | GPL-2.0-or-later | Automated ISO remastering to embed Kickstart, kernel args, and setup bundles directly into bootable Fedora 45 media |
| **`qcom-firmware-extract`** | Debian / Ubuntu / Fedora Qualcomm laptop maintainers | https://fedoraproject.org/wiki/Snapdragon_WoA_Laptop_Install | Upstream package license | Device model mapping and automated Windows DriverStore firmware extraction for Tier 2 Snapdragon laptops |
| **Fedora Media Writer** | FedoraQt / Fedora Project | https://github.com/FedoraQt/MediaWriter | GPL-2.0-or-later | Recommended cross-platform USB flashing utility installed/launched via `winget` (`Fedora.FedoraMediaWriter`) |

## Upstream Snapdragon X Elite & ASUS Vivobook S 15 Contributors

The hardware enablement provided by `BurninChrome/vivobook-s15-fedora` (which our Linux setup script installs and configures) credits the following upstream projects and authors (see [`docs/credits.md`](https://github.com/BurninChrome/vivobook-s15-fedora/blob/main/docs/credits.md) for license details):

| Area | Author(s) | Source | License |
|---|---|---|---|
| Audio bring-up, DTB-in-UKI delivery, ALSA UCM base, `patch-vmlinuz-dtb.py` | bingo1991 & contributors | https://github.com/bingo1991/qcom-x1e-vivobook-s15 | MIT (scripts), BSD-3-Clause (DT) |
| CCI GDSC camera power-on fix | Grokbot (via HurlyDesousa) | https://github.com/HurlyDesousa/linux-aarch64-vivobook PR #22 | GPL-2.0 |
| HM1092 IR camera binding & driver | Ramshouriesh R | `linux-media` (v6 2026-08; [v5 on lore.kernel.org](https://lore.kernel.org/all/20260709-hm1092-driver-v5-0-a1f5baa6fe08@gmail.com/)) | GPL-2.0 / BSD-2-Clause |
| `qcom-hamoa-ec` driver extensions | Anvesh Jain P (Qualcomm) | [lore.kernel.org](https://lore.kernel.org/all/20260728-ec_add_more_commands-v1-0-771abd65ee1a@oss.qualcomm.com/) | GPL-2.0 |
| ASUS EC HID driver (`hid-asus-ec` basis) | Alexandru Marc Serdeliuc | `linux-input`, 2025-12-21 | GPL-2.0 |
| HID-BPF keyboard program & protocol details | Icecream95 | https://github.com/icecream95/udev-hid-bpf (`519dadad5420`) | GPL-2.0 |
| PS883x DP pin F / Vivobook S 15 DT work | Jens Glathe | https://github.com/jglathe/linux_ms_dev_kit (`jg/ubuntu-qcom-x1e-7.3rc`) | GPL-2.0 |
| EC protocol research (Zenbook A14 / Vivobook S 15) | Nicolas Derumigny | https://github.com/NicolasDerumigny/asus-zenbook-a14-ec | see repository |
| Decoded ACPI / AeoB resources | Aleksandrs Vinarskis & contributors | https://github.com/alexVinarskis/qcom-aeob-dumps | see repository |
| Microphone routing (DMIC on `MIC BIAS3`) | Elliot Huang | LKML 2025-06-02 (`arm64: dts: qcom: support sound on Asus Vivobook S15`) | BSD-3-Clause (DT) |
| Howdy IR face authentication | boltgolt & contributors | https://github.com/boltgolt/howdy | MIT |
| Howdy Fedora `aarch64` COPR packages (used, not redistributed) | starfish | https://copr.fedorainfracloud.org/coprs/starfish/howdy-beta/ | see packages |
| `#aarch64-laptops` community & Linux kernel authors | Community contributors | Linux kernel upstream | GPL-2.0 |

## Windows 11 GUI & Platform Foundations

- **Microsoft .NET 9 WPF (`win-arm64`)**, **`System.Management` (`9.0.0`)**, and **`System.CodeDom` (`9.0.0`)** (*MIT License*) — Native ARM64 desktop UI framework and WMI hardware inspection.
- **Ulrich Drepper — *Unix crypt using SHA-256 and SHA-512*** (*Public Domain*, <https://www.akkadia.org/drepper/SHA-crypt.txt>) — Specification used for the clean-room managed C# SHA-512 (`$6$`) implementation in `Sha512Crypt.cs`.
- **Windows 11 Fluent Design System** — Visual design language inspiring the dark palette (`#141519` / `#20232B` / `#4CC2FF`), spacing, typography (`Segoe UI Variable Text`), and navigation rail.
- **Win32 DWM API (`dwmapi.dll`)** — Native Windows 11 dark title bar (`DwmSetWindowAttribute`).
- **Windows `Shell.Application` & Registry APIs** — Non-elevated BitLocker and Fast Startup pre-flight checks.

For full license notices (including MIT text for bundled `.NET` NuGet dependencies and runtime-invoked external tools), see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and [LICENSE](LICENSE).
