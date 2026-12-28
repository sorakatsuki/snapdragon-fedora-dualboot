// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SnapdragonFedoraPrep.Models;

namespace SnapdragonFedoraPrep.Services;

public static class QualcommUsbCreator
{
    public const string DefaultFat32Label = "FEDORA45";

    /// <summary>
    /// Counts Stubble .dtbauto PE sections inside an aarch64 vmlinuz image.
    /// Returns -1 if the file is missing or not a valid PE binary, 0 if plain kernel-core.
    /// </summary>
    public static int CountDtbAutoSections(string filePath)
    {
        if (!File.Exists(filePath)) return -1;
        return CountDtbAutoSections(File.ReadAllBytes(filePath));
    }

    public static int CountDtbAutoSections(byte[] peBytes)
    {
        if (peBytes.Length < 0x40 || peBytes[0] != (byte)'M' || peBytes[1] != (byte)'Z')
            return -1;
        int peOff = BitConverter.ToInt32(peBytes, 0x3C);
        if (peOff < 0 || peOff + 24 > peBytes.Length) return -1;
        if (peBytes[peOff] != (byte)'P' || peBytes[peOff + 1] != (byte)'E' ||
            peBytes[peOff + 2] != 0 || peBytes[peOff + 3] != 0)
            return -1;
        ushort numSec = BitConverter.ToUInt16(peBytes, peOff + 6);
        ushort optSize = BitConverter.ToUInt16(peBytes, peOff + 20);
        int secOff = peOff + 24 + optSize;
        if (secOff < 0 || secOff + (numSec * 40) > peBytes.Length) return -1;
        int count = 0;
        for (int i = 0; i < numSec; i++)
        {
            int o = secOff + (i * 40);
            var name = Encoding.ASCII.GetString(peBytes, o, 8).TrimEnd('\0');
            if (string.Equals(name, ".dtbauto", StringComparison.Ordinal))
                count++;
        }
        return count;
    }

    /// <summary>
    /// Patches Fedora's EFI/BOOT/grub.cfg for booting from an extracted GPT + FAT32 USB stick
    /// on Qualcomm Snapdragon UEFI (which rejects raw ISO9660/MBR media).
    /// </summary>
    public static string PatchGrubCfgForFat32(
        string grubCfg,
        string fat32Label,
        string deviceKernelArgs,
        bool includeKickstart)
    {
        var text = grubCfg.Replace("\r\n", "\n").Replace("\r", "\n");

        // Replace any Fedora ISO9660 volume label with the short FAT32 label (max 11 chars)
        text = Regex.Replace(text, @"(-l\s+')Fedora[^']+'", $"$1{fat32Label}'", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"(LABEL=)Fedora[^\s'""]+", $"$1{fat32Label}", RegexOptions.IgnoreCase);

        // Default to entry 0 ("Install Fedora 45") instead of entry 1 (rd.live.check media test)
        text = Regex.Replace(text, @"set\s+default\s*=\s*""1""", "set default=\"0\"");

        var extraTokens = deviceKernelArgs
            .Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .ToList();
        var ksToken = $"inst.ks=hd:LABEL={fat32Label}:/snapdragon-auto.ks";

        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].TrimStart();
            if (!trimmed.StartsWith("linux ", StringComparison.Ordinal) &&
                !trimmed.StartsWith("linuxefi ", StringComparison.Ordinal))
            {
                continue;
            }

            var line = lines[i];
            var isRescue = line.Contains("inst.rescue", StringComparison.OrdinalIgnoreCase);
            var isPrimaryInstall = !isRescue &&
                !line.Contains("rd.live.check", StringComparison.OrdinalIgnoreCase) &&
                !line.Contains("nomodeset", StringComparison.OrdinalIgnoreCase);

            var toAppend = new List<string>();
            foreach (var token in extraTokens)
            {
                if (!line.Contains(token, StringComparison.Ordinal))
                    toAppend.Add(token);
            }
            if (includeKickstart && !isRescue && !line.Contains("inst.ks=", StringComparison.OrdinalIgnoreCase))
            {
                toAppend.Add(ksToken);
            }

            if (isPrimaryInstall)
            {
                line = Regex.Replace(line, @"\s+quiet\s*$", "");
                if (toAppend.Count > 0) line = line.TrimEnd() + " " + string.Join(" ", toAppend);
            }
            else if (toAppend.Count > 0)
            {
                var appendStr = string.Join(" ", toAppend);
                if (Regex.IsMatch(line, @"\s+quiet\s*$"))
                    line = Regex.Replace(line, @"\s+quiet\s*$", $" {appendStr} quiet");
                else
                    line = line.TrimEnd() + " " + appendStr;
            }

            lines[i] = line;
        }

        return string.Join("\n", lines);
    }

    public static async Task<(bool Ok, string Message)> CreateBootableUsbAsync(
        int usbDiskNumber,
        string isoPath,
        string projectRoot,
        SnapdragonDeviceProfile device,
        AutoInstallConfig autoConfig,
        SetupOptions setupOptions,
        bool includeKickstart,
        Action<string> log)
    {
        if (usbDiskNumber <= 0)
            return (false, "SAFETY ABORT: Refusing to modify Disk 0 (internal OS drive). Select a USB flash drive.");

        if (!File.Exists(isoPath))
            return (false, $"ISO file not found: {isoPath}");

        var tempDir = Path.Combine(Path.GetTempPath(), "snapdragon-usb-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);

        var bundleStage = Path.Combine(tempDir, "snapdragon-setup");
        PrepOperations.ExportLinuxBundle(projectRoot, bundleStage, setupOptions, log);

        string? ksPath = null;
        if (includeKickstart)
        {
            ksPath = Path.Combine(tempDir, "snapdragon-auto.ks");
            var ksText = KickstartGenerator.Generate(device, autoConfig, setupOptions);
            File.WriteAllText(ksPath, ksText, new UTF8Encoding(false));
            log("Staged Kickstart (snapdragon-auto.ks) for FAT32 USB root.");
        }

        var logPath = Path.Combine(tempDir, "usb-create.log");
        var psPath = Path.Combine(tempDir, "create-qualcomm-usb.ps1");

        var escapedIso = EscapePsSingle(isoPath);
        var escapedBundle = EscapePsSingle(bundleStage);
        var escapedKs = EscapePsSingle(ksPath ?? "");
        var escapedLog = EscapePsSingle(logPath);
        var escapedKargs = EscapePsSingle(device.KernelArgs);
        var escapedLabel = EscapePsSingle(DefaultFat32Label);
        var escapedDtbCache = EscapePsSingle(Path.Combine(projectRoot, "iso", "dtbloader"));

        var script = $@"
$ErrorActionPreference = 'Stop'
Start-Transcript -Path '{escapedLog}' -Force | Out-Null
try {{
    $DiskNumber = {usbDiskNumber}
    $IsoPath = '{escapedIso}'
    $BundleDir = '{escapedBundle}'
    $KsPath = '{escapedKs}'
    $Fat32Label = '{escapedLabel}'
    $DeviceKargs = '{escapedKargs}'
    $IncludeKs = ${(includeKickstart ? "true" : "false")}
    $DtbCacheDir = '{escapedDtbCache}'

    function Get-PeDtbAutoCount([string]$Path) {{
        if (-not (Test-Path $Path)) {{ return -1 }}
        $peBytes = [IO.File]::ReadAllBytes($Path)
        if ($peBytes.Length -lt 0x40 -or $peBytes[0] -ne 0x4D -or $peBytes[1] -ne 0x5A) {{ return -1 }}
        $peOff = [BitConverter]::ToInt32($peBytes, 0x3C)
        if ($peOff -lt 0 -or ($peOff + 24) -gt $peBytes.Length) {{ return -1 }}
        if ($peBytes[$peOff] -ne 0x50 -or $peBytes[$peOff + 1] -ne 0x45 -or $peBytes[$peOff + 2] -ne 0 -or $peBytes[$peOff + 3] -ne 0) {{ return -1 }}
        $numSec = [BitConverter]::ToUInt16($peBytes, $peOff + 6)
        $optSize = [BitConverter]::ToUInt16($peBytes, $peOff + 20)
        $secOff = $peOff + 24 + $optSize
        if ($secOff -lt 0 -or ($secOff + ($numSec * 40)) -gt $peBytes.Length) {{ return -1 }}
        $count = 0
        for ($i = 0; $i -lt $numSec; $i++) {{
            $o = $secOff + ($i * 40)
            $name = [Text.Encoding]::ASCII.GetString($peBytes, $o, 8).TrimEnd([char]0)
            if ($name -eq '.dtbauto') {{ $count++ }}
        }}
        return $count
    }}

    Write-Host '=== Qualcomm Snapdragon GPT + FAT32 USB Creator ===' -ForegroundColor Cyan
    $disk = Get-Disk -Number $DiskNumber
    if ($DiskNumber -eq 0 -or $disk.BusType -ne 'USB') {{
        throw ""SAFETY ABORT: Disk $DiskNumber ($($disk.FriendlyName), BusType=$($disk.BusType)) is NOT a USB drive!""
    }}

    $sizeMB = [math]::Floor($disk.Size / 1MB)
    Write-Host ""Target: Disk $DiskNumber - $($disk.FriendlyName) ($sizeMB MB)"" -ForegroundColor Yellow

    if ($sizeMB -gt 16600) {{
        $partLine = 'create partition primary size=16384'
    }} else {{
        $partLine = 'create partition primary'
    }}

    Write-Host 'Wiping USB and creating GPT + FAT32 partition...' -ForegroundColor Cyan
    $dpScript = @(
        ""select disk $DiskNumber"",
        'clean',
        'convert gpt',
        $partLine,
        ""format fs=fat32 quick label=$Fat32Label"",
        'assign',
        'exit'
    ) -join ""`r`n""
    $dpOutput = $dpScript | diskpart
    $dpOutput | Write-Host
    if ($LASTEXITCODE -ne 0) {{ throw ""diskpart failed with exit code $LASTEXITCODE"" }}

    Start-Sleep -Seconds 2
    $usbPart = Get-Partition -DiskNumber $DiskNumber | Where-Object {{ $_.Type -ne 'Reserved' }} | Sort-Object Size -Descending | Select-Object -First 1
    if (-not $usbPart.DriveLetter) {{
        $usbPart | Add-PartitionAccessPath -AssignDriveLetter
        Start-Sleep -Seconds 1
        $usbPart = Get-Partition -DiskNumber $DiskNumber | Where-Object {{ $_.Type -ne 'Reserved' }} | Sort-Object Size -Descending | Select-Object -First 1
    }}
    $usbRoot = ""$($usbPart.DriveLetter):\""
    Write-Host ""USB mounted at: $usbRoot (Label: $Fat32Label)"" -ForegroundColor Green

    Write-Host 'Extracting Fedora ISO onto FAT32 USB...' -ForegroundColor Cyan
    $mounted = $false
    try {{
        $img = Mount-DiskImage -ImagePath $IsoPath -PassThru
        $mounted = $true
        Start-Sleep -Seconds 1
        $isoVol = $img | Get-Volume | Select-Object -First 1
        if (-not $isoVol -or -not $isoVol.DriveLetter) {{ throw 'Mounted ISO has no drive letter.' }}
        $isoRoot = ""$($isoVol.DriveLetter):\""
        & robocopy $isoRoot $usbRoot /E /NFL /NDL /NJH /NP /R:2 /W:1 | Out-Host
        if ($LASTEXITCODE -ge 8) {{ throw ""robocopy failed with exit code $LASTEXITCODE"" }}
    }} catch {{
        Write-Warning ""Mount-DiskImage/robocopy failed ($($_.Exception.Message)); falling back to 7z...""
        $sevenZip = Get-Command 7z -ErrorAction SilentlyContinue
        if (-not $sevenZip) {{ throw '7z not found and Mount-DiskImage failed.' }}
        & $sevenZip.Source x $IsoPath ""-o$usbRoot"" -y | Out-Host
        if ($LASTEXITCODE -ne 0) {{ throw ""7z extraction failed with exit code $LASTEXITCODE"" }}
    }} finally {{
        if ($mounted) {{ Dismount-DiskImage -ImagePath $IsoPath -ErrorAction SilentlyContinue | Out-Null }}
    }}

    Write-Host 'Checking images\pxeboot\vmlinuz for Stubble .dtbauto sections...' -ForegroundColor Cyan
    $vmlinuzPath = Join-Path $usbRoot 'images\pxeboot\vmlinuz'
    $initrdPath = Join-Path $usbRoot 'images\pxeboot\initrd.img'
    $dtbCount = Get-PeDtbAutoCount $vmlinuzPath
    if ($dtbCount -gt 0) {{
        Write-Host ""  [OK] vmlinuz already embeds Stubble .dtbauto sections ($dtbCount) -- no swap needed."" -ForegroundColor Green
    }} elseif ($dtbCount -eq 0) {{
        Write-Warning 'ISO shipped plain kernel-core vmlinuz (0 .dtbauto sections), which causes Snapdragon X laptops to black-screen and reboot.'
        Write-Host 'Detecting exact kernel version from initrd.img...' -ForegroundColor Cyan
        $tarExe = Get-Command tar.exe -ErrorAction SilentlyContinue
        if (-not $tarExe) {{ throw 'Windows built-in tar.exe not found; cannot inspect initrd.img.' }}
        $tarOut = & $tarExe.Source -tf $initrdPath 2>$null
        $kMatch = $tarOut | ForEach-Object {{ [regex]::Match($_, 'lib/modules/([0-9]+\.[0-9]+\.[0-9]+-[^/\s]+\.fc(\d+)\.aarch64)') }} | Where-Object {{ $_.Success }} | Select-Object -First 1
        if (-not $kMatch) {{ throw 'Could not detect exact kernel version from images\pxeboot\initrd.img.' }}
        $kver = $kMatch.Groups[1].Value
        $fcVer = $kMatch.Groups[2].Value
        Write-Host ""  Detected kernel: $kver (Fedora $fcVer)"" -ForegroundColor Green

        New-Item -ItemType Directory -Force -Path $DtbCacheDir | Out-Null
        $rpmName = ""kernel-uki-dtbloader-$kver.rpm""
        $rpmPath = Join-Path $DtbCacheDir $rpmName
        if (-not (Test-Path $rpmPath) -or (Get-Item $rpmPath).Length -lt 1048576) {{
            $mirrors = @(
                'https://mirror.fcix.net/fedora/linux',
                'https://ftp2.osuosl.org/pub/fedora/linux',
                'https://mirror.web-ster.com/fedora',
                'https://dtw-mirror.rackgenius.com/fedora/linux'
            )
            $relPaths = @(
                ""releases/$fcVer/Everything/aarch64/os/Packages/k/$rpmName"",
                ""updates/$fcVer/Everything/aarch64/Packages/k/$rpmName"",
                ""development/$fcVer/Everything/aarch64/os/Packages/k/$rpmName""
            )
            $ProgressPreference = 'SilentlyContinue'
            $gotRpm = $false
            foreach ($rp in $relPaths) {{
                foreach ($m in $mirrors) {{
                    $url = ""$m/$rp""
                    try {{
                        Write-Host ""  Downloading $url ...""
                        Invoke-WebRequest -Uri $url -OutFile $rpmPath -UseBasicParsing -TimeoutSec 120
                        if ((Test-Path $rpmPath) -and (Get-Item $rpmPath).Length -ge 1048576) {{
                            $gotRpm = $true
                            break
                        }}
                    }} catch {{
                        if (Test-Path $rpmPath) {{ Remove-Item $rpmPath -Force -ErrorAction SilentlyContinue }}
                    }}
                }}
                if ($gotRpm) {{ break }}
            }}
            if (-not $gotRpm) {{ throw ""Failed to download $rpmName from Fedora mirrors."" }}
        }} else {{
            Write-Host ""  Reusing cached $rpmPath"" -ForegroundColor Green
        }}

        $extractDir = Join-Path $env:TEMP ('dtb-extract-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
        New-Item -ItemType Directory -Force -Path $extractDir | Out-Null
        try {{
            & $tarExe.Source -xf $rpmPath -C $extractDir '*vmlinuz-dtbloader.efi'
            if ($LASTEXITCODE -ne 0) {{
                $sevenZip = Get-Command 7z -ErrorAction SilentlyContinue
                if (-not $sevenZip) {{ throw ""tar.exe failed extracting $rpmName (exit $LASTEXITCODE) and 7z is unavailable."" }}
                & $sevenZip.Source x $rpmPath ""-o$extractDir"" -y | Out-Null
                $cpioFile = Get-ChildItem -Path $extractDir -Filter '*.cpio' -File | Select-Object -First 1
                if (-not $cpioFile) {{ throw 'No .cpio payload extracted from RPM via 7z.' }}
                & $sevenZip.Source x $cpioFile.FullName ""-o$extractDir\unpacked"" -y -r '*vmlinuz-dtbloader.efi' | Out-Null
            }}
            $efiFile = Get-ChildItem -Path $extractDir -Recurse -Filter 'vmlinuz-dtbloader.efi' -File | Select-Object -First 1
            if (-not $efiFile) {{ throw ""vmlinuz-dtbloader.efi not found inside $rpmName."" }}
            $newDtbCount = Get-PeDtbAutoCount $efiFile.FullName
            if ($newDtbCount -le 0) {{ throw ""Extracted vmlinuz-dtbloader.efi has $newDtbCount .dtbauto sections (expected > 0)."" }}

            $bakPath = ""$vmlinuzPath.stock-bak""
            if (-not (Test-Path $bakPath)) {{
                Copy-Item -Path $vmlinuzPath -Destination $bakPath -Force
            }}
            Copy-Item -Path $efiFile.FullName -Destination $vmlinuzPath -Force
            Write-Host ""  [OK] Swapped in Fedora Stubble kernel-uki-dtbloader-$kver ($newDtbCount .dtbauto sections)."" -ForegroundColor Green
        }} finally {{
            if (Test-Path $extractDir) {{ Remove-Item $extractDir -Recurse -Force -ErrorAction SilentlyContinue }}
        }}
    }} else {{
        throw ""Failed to inspect PE headers of $vmlinuzPath (count=$dtbCount).""
    }}

    Write-Host 'Patching EFI\BOOT\grub.cfg for FAT32 + Snapdragon kernel args...' -ForegroundColor Cyan
    $grubPath = Join-Path $usbRoot 'EFI\BOOT\grub.cfg'
    if (-not (Test-Path $grubPath)) {{ throw ""Missing $grubPath after extraction!"" }}
    $cfg = [IO.File]::ReadAllText($grubPath).Replace(""`r`n"", ""`n"").Replace(""`r"", ""`n"")
    $cfg = [regex]::Replace($cfg, ""(-l\s+')Fedora[^']+'"" , ""`$1$Fat32Label'"", 'IgnoreCase')
    $cfg = [regex]::Replace($cfg, '(LABEL=)Fedora[^\s''""]+', ""`$1$Fat32Label"", 'IgnoreCase')
    $cfg = [regex]::Replace($cfg, 'set\s+default\s*=\s*""1""', 'set default=""0""')
    $tokens = @($DeviceKargs -split '\s+' | Where-Object {{ $_ }})
    $ksToken = ""inst.ks=hd:LABEL=${{Fat32Label}}:/snapdragon-auto.ks""
    $lines = $cfg -split ""`n""
    for ($i = 0; $i -lt $lines.Count; $i++) {{
        $t = $lines[$i].TrimStart()
        if ($t.StartsWith('linux ') -or $t.StartsWith('linuxefi ')) {{
            $line = $lines[$i]
            $isRescue = $line -match 'inst\.rescue'
            $isPrimary = (-not $isRescue) -and ($line -notmatch 'rd\.live\.check') -and ($line -notmatch 'nomodeset')
            $add = New-Object System.Collections.Generic.List[string]
            foreach ($tok in $tokens) {{ if (-not $line.Contains($tok)) {{ $add.Add($tok) }} }}
            if ($IncludeKs -and (-not $isRescue) -and ($line -notmatch 'inst\.ks=')) {{ $add.Add($ksToken) }}
            if ($isPrimary) {{
                $line = [regex]::Replace($line, '\s+quiet\s*$', '')
                if ($add.Count -gt 0) {{ $line = $line.TrimEnd() + ' ' + ($add -join ' ') }}
            }} elseif ($add.Count -gt 0) {{
                $addStr = ($add -join ' ')
                if ($line -match '\s+quiet\s*$') {{ $line = [regex]::Replace($line, '\s+quiet\s*$', "" $addStr quiet"") }}
                else {{ $line = $line.TrimEnd() + ' ' + $addStr }}
            }}
            $lines[$i] = $line
        }}
    }}
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [IO.File]::WriteAllText($grubPath, ($lines -join ""`n""), $utf8NoBom)

    if ($IncludeKs -and $KsPath -and (Test-Path $KsPath)) {{
        Copy-Item -Path $KsPath -Destination (Join-Path $usbRoot 'snapdragon-auto.ks') -Force
        Write-Host 'Copied snapdragon-auto.ks to USB root.' -ForegroundColor Green
    }}

    if (Test-Path $BundleDir) {{
        $dstBundle = Join-Path $usbRoot 'snapdragon-setup'
        New-Item -ItemType Directory -Force -Path $dstBundle | Out-Null
        Copy-Item -Path (Join-Path $BundleDir '*') -Destination $dstBundle -Recurse -Force
        Write-Host 'Copied snapdragon-setup\ bundle to USB.' -ForegroundColor Green
    }}

    Write-Host 'Verifying required UEFI boot files...' -ForegroundColor Cyan
    foreach ($req in @('EFI\BOOT\BOOTAA64.EFI', 'EFI\BOOT\grub.cfg', 'images\pxeboot\vmlinuz')) {{
        $fullReq = Join-Path $usbRoot $req
        if (-not (Test-Path $fullReq)) {{ throw ""Verification failed: missing $fullReq"" }}
        Write-Host ""  [OK] $fullReq"" -ForegroundColor Green
    }}
    $finalDtbCount = Get-PeDtbAutoCount (Join-Path $usbRoot 'images\pxeboot\vmlinuz')
    Write-Host ""  [OK] vmlinuz .dtbauto sections: $finalDtbCount"" -ForegroundColor Green
    Write-VolumeCache -DriveLetter $usbPart.DriveLetter -ErrorAction SilentlyContinue

    Write-Host ''
    Write-Host 'SUCCESS! Qualcomm-compatible GPT + FAT32 USB is ready.' -ForegroundColor Green
    Write-Host 'Reminder: Plug into a USB-A port (not USB-C) when booting Snapdragon X laptops!' -ForegroundColor Yellow
}} finally {{
    Stop-Transcript | Out-Null
}}
";

        File.WriteAllText(psPath, script, new UTF8Encoding(false));
        log($"Launching elevated Qualcomm USB creator for Disk #{usbDiskNumber}...");

        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{psPath}\"",
            UseShellExecute = true,
            Verb = SystemInspector.IsElevated() ? "" : "runas"
        };

        try
        {
            using var proc = Process.Start(psi);
            if (proc == null) return (false, "Could not launch elevated PowerShell.");
            await proc.WaitForExitAsync();

            if (File.Exists(logPath))
            {
                foreach (var line in await File.ReadAllLinesAsync(logPath))
                {
                    if (!string.IsNullOrWhiteSpace(line) && !line.StartsWith("****"))
                        log(line);
                }
            }

            return proc.ExitCode == 0
                ? (true, $"Qualcomm-compatible GPT + FAT32 bootable USB created on Disk #{usbDiskNumber} (label {DefaultFat32Label}). Plug into a USB-A port and boot!")
                : (false, $"USB creator exited with code {proc.ExitCode}. Check Activity Log for details.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }
    }

    private static string EscapePsSingle(string s) => s.Replace("'", "''");
}
