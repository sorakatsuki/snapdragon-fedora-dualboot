# ASUS Vivobook S 15 (S5507QAD) — Fedora Silverblue 45 Dual-Boot Kit

Complete automation scripts, native Windows 11 ARM64 GUI tool, verified installer ISO, and step-by-step instructions for dual-booting **Fedora Silverblue 45 (`aarch64`)** alongside Windows 11 Pro on the **ASUS Vivobook S 15 `S5507QAD`** (Snapdragon X Elite `X1E78100`, 32 GB RAM) using [`BurninChrome/vivobook-s15-fedora`](https://github.com/BurninChrome/vivobook-s15-fedora).

## Contents

| Path | Description |
|---|---|
| `dist\VivobookFedoraPrep.exe` | **Windows 11 ARM64 GUI tool** — system audit, variable storage slider + guarded `C:` shrink, ISO download/SHA-256 verify, Fedora Media Writer launcher, firmware/BSP staging, tailored Linux bundle export, and interactive BIOS/GRUB checklist |
| `iso\Fedora-Silverblue-Installer-45-1.4.aarch64.iso` | Official Fedora Silverblue 45 `aarch64` installer ISO (SHA-256 verified) |
| `scripts\01-windows-preflight-and-prep.ps1` | Standalone PowerShell CLI equivalent of the GUI tool |
| `scripts\02-fedora-silverblue-setup.sh` | Idempotent Fedora Silverblue 45 post-install script (`--full` default, `--ec yes`, `--howdy yes`, `--wifi yes`, `--stage1-fast` option) |
| `scripts\03-verify-hardware.sh` | Post-reboot hardware verification (`bootc`, cmdline, modules, battery, audio, cameras, GPU, Wi-Fi, UEFI entries) |
| `MANUAL-STEPS-CHEATSHEET.md` | Exact keystrokes for BIOS (`F2`), USB boot (`ESC`), GRUB (`e`), Anaconda, and rollback |
| `VivobookFedoraPrep\` | Source code for the `.NET 9` WPF ARM64 GUI application |
| `CREDITS.md` | Full attribution for upstream projects and Snapdragon X Elite Linux contributors |

## Building from Source

The compiled binary (`dist\`), downloaded Fedora ISO (`iso\`), vendor firmware (`firmware-backup\`), and ASUS BSP (`bsp\`) are excluded from git. To build the native Windows 11 ARM64 single-file executable (requires .NET 9 SDK):

```powershell
dotnet publish VivobookFedoraPrep\VivobookFedoraPrep.csproj -c Release -r win-arm64 --self-contained false -p:PublishSingleFile=true -o dist
```

Then run `dist\VivobookFedoraPrep.exe` (or `dist\VivobookFedoraPrep.exe --self-test` for a headless JSON self-check).

## Quick Start

1. Double-click **`dist\VivobookFedoraPrep.exe`** on Windows 11.
2. Walk through the 5 tabs:
   - **System Audit** — confirms model, BIOS, BitLocker, Fast Startup, Disk 0 layout, and USB drives.
   - **Storage & Features** — choose Fedora disk size (`80 GB` min, `120–150 GB` recommended) and optionally run guarded `C:` shrink.
   - **ISO & USB Media** — confirms the SHA-256 verified Fedora Silverblue 45 ISO and launches **Fedora Media Writer**.
   - **Firmware & Bundle** — stages local DriverStore firmware / optional ASUS BSP 1.367 (`~170 MB`), and exports your pre-configured Linux transfer bundle.
   - **BIOS & Checklist** — step-by-step manual handoff with one-click Copy buttons.
3. Follow [`MANUAL-STEPS-CHEATSHEET.md`](MANUAL-STEPS-CHEATSHEET.md) to boot USB, install Fedora Silverblue 45, and run `bash 02-fedora-silverblue-setup.sh`.

## CLI Usage

```powershell
# Safe read-only audit on Windows
.\scripts\01-windows-preflight-and-prep.ps1 -CheckOnly

# Export bundle to a USB drive or folder
.\scripts\01-windows-preflight-and-prep.ps1 -StageFirmware -ExportBundle "E:\vivobook-bundle"
```

```bash
# On Fedora Silverblue 45 after first boot (full hardware + EC/s2idle + Howdy + Wi-Fi watchdog)
bash 02-fedora-silverblue-setup.sh

# Or fast ~15 min Stage 1 first (stock kernel + audio/GPU/battery/Wi-Fi/BT)
bash 02-fedora-silverblue-setup.sh --stage1-fast

# Verify hardware after reboot
bash 03-verify-hardware.sh
```

## Credits & Acknowledgements

This tool is built on top of the open-source Snapdragon X Elite Linux ecosystem — see [CREDITS.md](CREDITS.md) for the complete list of authors, links, and licenses. Special thanks to:

- **[BurninChrome/vivobook-s15-fedora](https://github.com/BurninChrome/vivobook-s15-fedora)** — Silverblue 45 `bootc` image, DT overlays, `kernel-vivobook` patches, EC/s2idle notes, Howdy, Wi-Fi watchdog, and self-test tooling.
- **Fedora Project / Snapdragon WoA** — [Snapdragon WoA Laptop Install Guide](https://fedoraproject.org/wiki/Snapdragon_WoA_Laptop_Install), Fedora `releases.json` feed, Stubble `.dtbauto` boot, and [Fedora Media Writer](https://github.com/FedoraQt/MediaWriter).
- **The `#aarch64-laptops` & Snapdragon X Elite Linux community** — including `bingo1991`, `HurlyDesousa`, `Ramshouriesh R`, `Anvesh Jain P`, `Alexandru Marc Serdeliuc`, `Icecream95`, `Jens Glathe`, `Nicolas Derumigny`, `Aleksandrs Vinarskis`, `Elliot Huang`, `boltgolt`, and `starfish`.

## License

MIT — see [LICENSE](LICENSE). Unofficial community tool; no ASUS, Qualcomm, or Fedora binaries are redistributed.
