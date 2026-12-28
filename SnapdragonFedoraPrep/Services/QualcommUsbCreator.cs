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

            if (toAppend.Count == 0) continue;

            var appendStr = string.Join(" ", toAppend);
            if (Regex.IsMatch(line, @"\s+quiet\s*$"))
                line = Regex.Replace(line, @"\s+quiet\s*$", $" {appendStr} quiet");
            else
                line = line.TrimEnd() + " " + appendStr;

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
            log("Staged Omarchy Kickstart (snapdragon-auto.ks) for FAT32 USB root.");
        }

        var logPath = Path.Combine(tempDir, "usb-create.log");
        var psPath = Path.Combine(tempDir, "create-qualcomm-usb.ps1");

        var escapedIso = EscapePsSingle(isoPath);
        var escapedBundle = EscapePsSingle(bundleStage);
        var escapedKs = EscapePsSingle(ksPath ?? "");
        var escapedLog = EscapePsSingle(logPath);
        var escapedKargs = EscapePsSingle(device.KernelArgs);
        var escapedLabel = EscapePsSingle(DefaultFat32Label);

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

    Write-Host '=== Qualcomm Snapdragon GPT + FAT32 USB Creator ===' -ForegroundColor Cyan
    $disk = Get-Disk -Number $DiskNumber
    if ($DiskNumber -eq 0 -or $disk.BusType -ne 'USB') {{
        throw ""SAFETY ABORT: Disk $DiskNumber ($($disk.FriendlyName), BusType=$($disk.BusType)) is NOT a USB drive!""
    }}

    $sizeMB = [math]::Floor($disk.Size / 1MB)
    Write-Host ""Target: Disk $DiskNumber — $($disk.FriendlyName) ($sizeMB MB)"" -ForegroundColor Yellow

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
            $add = New-Object System.Collections.Generic.List[string]
            foreach ($tok in $tokens) {{ if (-not $line.Contains($tok)) {{ $add.Add($tok) }} }}
            if ($IncludeKs -and (-not $isRescue) -and ($line -notmatch 'inst\.ks=')) {{ $add.Add($ksToken) }}
            if ($add.Count -gt 0) {{
                $addStr = ($add -join ' ')
                if ($line -match '\s+quiet\s*$') {{ $line = [regex]::Replace($line, '\s+quiet\s*$', "" $addStr quiet"") }}
                else {{ $line = $line.TrimEnd() + ' ' + $addStr }}
                $lines[$i] = $line
            }}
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
