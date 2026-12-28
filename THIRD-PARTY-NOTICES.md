# Third-Party Notices

This repository is licensed under the [MIT License](LICENSE). It links against, implements public-domain specifications of, or invokes external third-party software governed by their own respective licenses.

---

## 1. Bundled / Linked NuGet Dependencies (`SnapdragonFedoraPrep.exe`)

When built as a single-file Windows 11 ARM64 executable (`--self-contained false`), the following Microsoft / .NET Foundation NuGet packages are bundled or referenced:

| Package | Version | License | Copyright |
|---|---|---|---|
| `System.Management` | `9.0.0` | MIT | © Microsoft Corporation. All rights reserved. |
| `System.CodeDom` | `9.0.0` | MIT | © Microsoft Corporation. All rights reserved. |
| `.NET 9 Desktop Runtime` / `WPF` *(external runtime dependency, not bundled)* | `9.x` | MIT | © .NET Foundation and Contributors / Microsoft Corporation |
| `Microsoft.NET.ILLink.Tasks` *(build-time only, not redistributed)* | `9.0.9` | MIT | © Microsoft Corporation. All rights reserved. |

### MIT License Notice for Bundled `.NET` Packages (`System.Management`, `System.CodeDom`)

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors
Copyright (c) Microsoft Corporation. All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

## 2. Public-Domain Algorithm Specification

- **Ulrich Drepper — *Unix crypt using SHA-256 and SHA-512***
  - Specification: <https://www.akkadia.org/drepper/SHA-crypt.txt>
  - Status: **Public Domain**
  - Usage: Clean-room managed C# implementation in `SnapdragonFedoraPrep/Services/Sha512Crypt.cs` for offline SHA-512 (`$6$`) Kickstart password hashing.

---

## 3. External Runtime-Invoked / User-Downloaded Components

The following projects are **not vendored, copied, or statically linked** in this repository. They are downloaded or invoked separately at runtime by the user under their own licenses:

| Component | License | Source / Notes |
|---|---|---|
| **`BurninChrome/vivobook-s15-fedora`** | **MIT** (scripts, hooks, packaging, UCM, docs), **BSD-3-Clause** (device tree fragments), **GPL-2.0-only** (kernel patches & modules) | <https://github.com/BurninChrome/vivobook-s15-fedora> |
| **Fedora `kernel-uki-dtbloader` RPM & Linux kernel** | **GPL-2.0-only** (Linux kernel), **LGPL-2.1-or-later** (`stubble` / `systemd-stub` EFI boot stub), **BSD-3-Clause / GPL-2.0-only** (DTBs) | Downloaded directly from Fedora HTTPS mirrors when an ISO ships plain `kernel-core` `vmlinuz` |
| **Fedora `lorax` (`mkksiso`)** | **GPL-2.0-or-later** | <https://github.com/weldr/lorax> — runs inside a throwaway `fedora:45` container in WSL2 |
| **GNU GRUB 2** | **GPL-3.0-or-later** | User's USB `EFI\BOOT\grub.cfg` is patched locally for FAT32 labels and Snapdragon kernel args |
| **Fedora Media Writer** | **GPL-2.0-or-later** | <https://github.com/FedoraQt/MediaWriter> — optional external install via `winget` |
| **`qcom-firmware-extract`** | Upstream Fedora / Ubuntu package license | Invoked on the booted Linux system for Tier 2 Snapdragon devices |
| **Omarchy Linux** | **MIT** | <https://omarchy.org> — conceptual UX inspiration only; no source code is copied |

---

## 4. Proprietary / Non-Redistributable Materials

This repository **never** redistributes:
- ASUS BSP installer packages (e.g., `SOCPackage_forWebSite_Qualcomm_*.exe`)
- Qualcomm firmware binaries (`*.mbn`, `*.elf`) or Windows DriverStore files
- BIOS / UEFI images or ACPI dumps
- Fedora Linux installation ISOs or RPM packages

Users obtain or extract these locally on their own machines solely for personal use, subject to each respective vendor's license and redistribution terms.
