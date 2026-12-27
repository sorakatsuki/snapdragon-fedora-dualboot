<#
.SYNOPSIS
    Windows 11 pre-flight audit and preparation helper for dual-booting
    Fedora 45 (aarch64, Silverblue or Workstation) on Snapdragon Windows-on-ARM laptops.

.DESCRIPTION
    Safe by default (-CheckOnly). Destructive disk shrinking requires elevation,
    explicit -ShrinkCGB, and interactive "YES" confirmation.
    Never modifies EFI, Recovery, MYASUS, or wipes any USB drive automatically.

.EXAMPLE
    .\01-snapdragon-windows-prep.ps1 -CheckOnly
    .\01-snapdragon-windows-prep.ps1 -DownloadIso -StageFirmware
    .\01-snapdragon-windows-prep.ps1 -DownloadBsp -ExportBundle "E:\vivobook-fedora"
    .\01-snapdragon-windows-prep.ps1 -ShrinkCGB 150
#>
[CmdletBinding()]
param(
    [switch]$CheckOnly,
    [switch]$DownloadIso,
    [switch]$StageFirmware,
    [switch]$DownloadBsp,
    [int]$ShrinkCGB = 0,
    [switch]$InstallMediaWriter,
    [string]$ExportBundle = "",
    [ValidateSet("yes", "no")][string]$EcMode = "yes",
    [ValidateSet("yes", "no")][string]$HowdyMode = "yes",
    [ValidateSet("yes", "no")][string]$WifiMode = "yes",
    [ValidateSet("full", "stage1")][string]$SetupMode = "full"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# Project root is parent of scripts\
$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$ProjectRoot = Split-Path -Parent $ScriptDir
$IsoDir = Join-Path $ProjectRoot "iso"
$FwDir = Join-Path $ProjectRoot "firmware-backup"
$BspDir = Join-Path $ProjectRoot "bsp"

# Verified defaults (auto-updated from Fedora releases.json when downloading)
$FallbackIsoName = "Fedora-Silverblue-Installer-45-1.4.aarch64.iso"
$FallbackIsoUrl = "https://download.fedoraproject.org/pub/fedora/linux/releases/45/Silverblue/aarch64/iso/$FallbackIsoName"
$FallbackIsoSha256 = "907ff9ed6e7c2c374f760e9adf8da5bb92c468359e0573e6288295c7a9f764c2"
$FallbackIsoSize = [int64]3076206592

$BspFileName = "SOCPackage_forWebSite_Qualcomm_Z_V1.367.7800.0_44984.exe"
$BspUrl = "https://dlcdnets.asus.com/pub/ASUS/nb/Image/Driver/DriverPackage/44984/$BspFileName"
$BspSha256 = "90bb38a0e60085ce5cd43ab8583d84843c36cc7763d457241f022c8b032867bc"

$RequiredFwNames = @(
    "qcadsp8380.mbn",
    "adsp_dtbs.elf",
    "qccdsp8380.mbn",
    "cdsp_dtbs.elf",
    "qcdxkmsuc8380.mbn",
    "qcvss8380.mbn"
)

$MinFedoraGB = 80
$RecFedoraGB = 120
$WinReserveGB = 30

function Test-IsAdmin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    $p = New-Object Security.Principal.WindowsPrincipal($id)
    return $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Write-Section([string]$Title) {
    Write-Host "`n=== $Title ===" -ForegroundColor Cyan
}

function Get-Fedora45Metadata {
    try {
        $rels = Invoke-RestMethod -Uri "https://fedoraproject.org/releases.json" -Headers @{ "User-Agent" = "SnapdragonFedoraPrep" } -TimeoutSec 15
        $match = $rels | Where-Object {
            $_.version -eq "45" -and $_.arch -eq "aarch64" -and $_.variant -eq "Silverblue" -and $_.link -match '\.iso$'
        } | Select-Object -First 1
        if ($match) {
            return [PSCustomObject]@{
                Name   = [IO.Path]::GetFileName($match.link)
                Url    = [string]$match.link
                Sha256 = ([string]$match.sha256).ToLowerInvariant()
                Size   = [int64]$match.size
            }
        }
    } catch {
        Write-Warning "Could not refresh releases.json ($($_.Exception.Message)); using verified pinned Fedora 45-1.4 metadata."
    }
    return [PSCustomObject]@{
        Name   = $FallbackIsoName
        Url    = $FallbackIsoUrl
        Sha256 = $FallbackIsoSha256
        Size   = $FallbackIsoSize
    }
}

function Invoke-Audit {
    $isAdmin = Test-IsAdmin
    Write-Section "System & Hardware Audit"
    $cs = Get-CimInstance Win32_ComputerSystem
    $cpu = Get-CimInstance Win32_Processor | Select-Object -First 1
    $bios = Get-CimInstance Win32_BIOS
    $ramGB = [math]::Round($cs.TotalPhysicalMemory / 1GB, 1)

    Write-Host "  Model:        $($cs.Manufacturer) $($cs.Model)"
    Write-Host "  CPU:          $($cpu.Name) ($($cpu.NumberOfCores) cores)"
    Write-Host "  RAM:          $ramGB GB"
    Write-Host "  BIOS:         $($bios.SMBIOSBIOSVersion)"
    Write-Host "  Arch:         $env:PROCESSOR_ARCHITECTURE"
    Write-Host "  Admin:        $isAdmin"

    if ($cpu.Name -notmatch "Snapdragon|Oryon|8cx") {
        Write-Warning "CPU '$($cpu.Name)' may not be a Snapdragon Windows-on-ARM processor."
    }

    # Secure Boot (admin only)
    if ($isAdmin) {
        try {
            $sb = Confirm-SecureBootUEFI
            $sbColor = if ($sb) { "Yellow" } else { "Green" }
            Write-Host "  Secure Boot:  $sb $(if ($sb) { '(MUST disable in BIOS F2)' } else { '(Ready)' })" -ForegroundColor $sbColor
        } catch {
            Write-Host "  Secure Boot:  Unable to read ($($_.Exception.Message))" -ForegroundColor Yellow
        }
    } else {
        Write-Host "  Secure Boot:  Requires Administrator to query (check in BIOS via F2)" -ForegroundColor DarkGray
    }

    # BitLocker via Shell.Application (works non-elevated)
    try {
        $blCode = (New-Object -ComObject Shell.Application).NameSpace("C:").Self.ExtendedProperty("System.Volume.BitLockerProtection")
        $blText = switch ($blCode) {
            1 { "ON (Disable or suspend before resizing/installing!)" }
            2 { "OFF (Ready)" }
            default { "Code $blCode (Verify in Control Panel)" }
        }
        Write-Host "  BitLocker C:: $blText" -ForegroundColor $(if ($blCode -eq 2) { "Green" } else { "Yellow" })
    } catch {
        Write-Host "  BitLocker C:: Could not query" -ForegroundColor Yellow
    }

    # Fast Startup
    try {
        $hiber = (Get-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power" -Name HiberbootEnabled -ErrorAction Stop).HiberbootEnabled
        Write-Host "  Fast Startup: $(if ($hiber -eq 0) { 'OFF (Ready)' } else { 'ON (Disable in Control Panel -> Power Options)' })" -ForegroundColor $(if ($hiber -eq 0) { "Green" } else { "Yellow" })
    } catch {
        Write-Host "  Fast Startup: Could not query" -ForegroundColor Yellow
    }

    Write-Section "Storage & Partitions (Disk 0)"
    $cVol = Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='C:'"
    $cTotalGB = [math]::Round($cVol.Size / 1GB, 2)
    $cFreeGB = [math]::Round($cVol.FreeSpace / 1GB, 2)
    $maxShrinkGB = [math]::Max(0, [math]::Floor($cFreeGB - $WinReserveGB))
    Write-Host "  C: Volume:    $cTotalGB GB total, $cFreeGB GB free"
    Write-Host "  Max Shrink:   ~$maxShrinkGB GB (preserving $WinReserveGB GB free on Windows)"
    Write-Host "  Recommended:  $RecFedoraGB-150 GB for full kernel build (minimum $MinFedoraGB GB)"

    $parts = Get-CimInstance Win32_DiskPartition -Filter "DiskIndex=0" | Sort-Object StartingOffset
    foreach ($p in $parts) {
        $szGB = [math]::Round($p.Size / 1GB, 2)
        $offGB = [math]::Round($p.StartingOffset / 1GB, 2)
        $note = ""
        if ($p.Type -match "System" -and $szGB -ge 1.0) {
            $note = " <-- Large EFI/System partition (possible previous Linux install!)"
        } elseif ($p.Type -match "Unknown" -and $szGB -ge 10.0) {
            $note = " <-- Existing non-Windows partition (possible previous Linux root!)"
        }
        Write-Host ("  Part #{0,-2}  {1,-16}  {2,7:N2} GB @ {3,7:N2} GB{4}" -f $p.Index, $p.Type, $szGB, $offGB, $note)
    }

    Write-Section "Connected USB Drives"
    $usbDrives = Get-CimInstance Win32_DiskDrive | Where-Object { $_.InterfaceType -eq "USB" }
    if ($usbDrives) {
        foreach ($u in $usbDrives) {
            Write-Host ("  Disk #{0}: {1} ({2:N2} GB)" -f $u.Index, $u.Model.Trim(), ($u.Size / 1GB))
        }
    } else {
        Write-Host "  No USB drives detected." -ForegroundColor DarkGray
    }

    Write-Section "Staged Artifacts"
    $isoPath = Join-Path $IsoDir $FallbackIsoName
    if (Test-Path $isoPath) {
        $sz = (Get-Item $isoPath).Length
        if ($sz -eq $FallbackIsoSize) {
            Write-Host "  ISO present:  $isoPath ($([math]::Round($sz/1GB, 2)) GB)" -ForegroundColor Green
            $hash = (Get-FileHash -Path $isoPath -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($hash -eq $FallbackIsoSha256) {
                Write-Host "  ISO SHA-256:  VERIFIED ($hash)" -ForegroundColor Green
            } else {
                Write-Host "  ISO SHA-256:  MISMATCH ($hash)" -ForegroundColor Red
            }
        } else {
            Write-Host "  ISO partial:  $isoPath ($sz / $FallbackIsoSize bytes)" -ForegroundColor Yellow
        }
    } else {
        Write-Host "  ISO missing:  $isoPath" -ForegroundColor DarkGray
    }

    $bspPath = Join-Path $BspDir $BspFileName
    if (Test-Path $bspPath) {
        $bHash = (Get-FileHash -Path $bspPath -Algorithm SHA256).Hash.ToLowerInvariant()
        Write-Host "  ASUS BSP:     $bspPath (SHA-256 match: $($bHash -eq $BspSha256))" -ForegroundColor $(if ($bHash -eq $BspSha256) { "Green" } else { "Yellow" })
    } else {
        Write-Host "  ASUS BSP:     Not downloaded" -ForegroundColor DarkGray
    }

    $fwCount = 0
    foreach ($fn in $RequiredFwNames) {
        if (Test-Path (Join-Path $FwDir $fn)) { $fwCount++ }
    }
    Write-Host "  FW Backup:    $fwCount / $($RequiredFwNames.Count) files in $FwDir"
}

function Invoke-IsoDownload {
    Write-Section "Download & Verify Fedora Silverblue 45 (aarch64)"
    $meta = Get-Fedora45Metadata
    New-Item -ItemType Directory -Force -Path $IsoDir | Out-Null
    $target = Join-Path $IsoDir $meta.Name

    if ((Test-Path $target) -and ((Get-Item $target).Length -eq $meta.Size)) {
        Write-Host "ISO already complete; verifying SHA-256..."
        $existingHash = (Get-FileHash -Path $target -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($existingHash -eq $meta.Sha256) {
            Write-Host "SHA-256 VERIFIED: $existingHash" -ForegroundColor Green
            return
        }
        Write-Warning "Checksum mismatch; removing corrupt file and re-downloading."
        Remove-Item $target -Force
    }

    Write-Host "Downloading $($meta.Url) -> $target"
    & curl.exe -fL --retry 3 -C - -o $target $meta.Url
    if ($LASTEXITCODE -ne 0) { throw "curl.exe failed with exit code $LASTEXITCODE" }

    Write-Host "Verifying SHA-256..."
    $hash = (Get-FileHash -Path $target -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($hash -ne $meta.Sha256) {
        throw "SHA-256 mismatch! Expected $($meta.Sha256), got $hash"
    }
    Write-Host "SHA-256 VERIFIED: $hash" -ForegroundColor Green
}

function Invoke-FirmwareStage {
    Write-Section "Stage DriverStore Firmware Backup"
    New-Item -ItemType Directory -Force -Path $FwDir | Out-Null
    $dsRoot = "C:\Windows\System32\DriverStore\FileRepository"
    $copied = 0
    foreach ($name in $RequiredFwNames) {
        $match = Get-ChildItem -Path $dsRoot -Recurse -Filter $name -File -ErrorAction SilentlyContinue |
                 Sort-Object LastWriteTime -Descending |
                 Select-Object -First 1
        if ($match) {
            Copy-Item -Path $match.FullName -Destination (Join-Path $FwDir $name) -Force
            Write-Host "  [COPIED] $name <- $($match.FullName)" -ForegroundColor Green
            $copied++
        } else {
            Write-Host "  [MISS]   $name (not in DriverStore; use -DownloadBsp for full offline set)" -ForegroundColor Yellow
        }
    }
    Write-Host "Staged $copied / $($RequiredFwNames.Count) files in $FwDir"
}

function Invoke-BspDownload {
    Write-Section "Download & Verify ASUS BSP 1.367 (~170 MB)"
    New-Item -ItemType Directory -Force -Path $BspDir | Out-Null
    $target = Join-Path $BspDir $BspFileName
    if (Test-Path $target) {
        $h = (Get-FileHash -Path $target -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($h -eq $BspSha256) {
            Write-Host "ASUS BSP already present and verified: $target" -ForegroundColor Green
            return
        }
        Remove-Item $target -Force
    }
    & curl.exe -fL --retry 3 -C - -o $target $BspUrl
    if ($LASTEXITCODE -ne 0) { throw "curl.exe failed with exit code $LASTEXITCODE" }
    $hash = (Get-FileHash -Path $target -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($hash -ne $BspSha256) {
        throw "ASUS BSP SHA-256 mismatch! Expected $BspSha256, got $hash"
    }
    Write-Host "ASUS BSP VERIFIED: $hash" -ForegroundColor Green
}

function Invoke-SafeShrink([int]$ShrinkGB) {
    Write-Section "Shrink C: Volume (Guarded)"
    if ($ShrinkGB -lt $MinFedoraGB) {
        throw "Minimum Fedora size is $MinFedoraGB GB (requested $ShrinkGB GB). Recommended: $RecFedoraGB-150 GB."
    }
    if (-not (Test-IsAdmin)) {
        throw "Shrinking C: requires Administrator privileges. Re-run PowerShell as Administrator."
    }

    $cVol = Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='C:'"
    $cFreeGB = [math]::Floor($cVol.FreeSpace / 1GB)
    $maxSafe = $cFreeGB - $WinReserveGB
    if ($ShrinkGB -gt $maxSafe) {
        throw "Requested shrink ($ShrinkGB GB) exceeds safe limit ($maxSafe GB, keeping $WinReserveGB GB free on C:)."
    }

    $part = Get-Partition -DriveLetter C
    $supported = Get-PartitionSupportedSize -DriveLetter C
    $currentBytes = $part.Size
    $targetBytes = $currentBytes - ([int64]$ShrinkGB * 1GB)
    if ($targetBytes -lt $supported.SizeMin) {
        $maxOsGB = [math]::Floor(($currentBytes - $supported.SizeMin) / 1GB)
        throw "Windows reports C: can only be shrunk by up to ~$maxOsGB GB right now (unmovable files)."
    }

    Write-Host "About to shrink C: from $([math]::Round($currentBytes/1GB,2)) GB to $([math]::Round($targetBytes/1GB,2)) GB" -ForegroundColor Yellow
    Write-Host "This will leave $ShrinkGB GB of unallocated space for Fedora Silverblue 45." -ForegroundColor Yellow
    Write-Host "EFI, Recovery, and MYASUS partitions will NOT be modified."
    $confirm = Read-Host "Type YES to proceed"
    if ($confirm -cne "YES") {
        Write-Host "Aborted. No disk changes made."
        return
    }
    Resize-Partition -DriveLetter C -Size $targetBytes
    Write-Host "Done! Shrunk C: by $ShrinkGB GB." -ForegroundColor Green
}

function Invoke-MediaWriter {
    Write-Section "Fedora Media Writer"
    $candidates = @(
        "$env:ProgramFiles\Fedora Media Writer\mediawriter.exe",
        "${env:ProgramFiles(x86)}\Fedora Media Writer\mediawriter.exe",
        "$env:LOCALAPPDATA\Programs\Fedora Media Writer\mediawriter.exe"
    )
    $exe = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $exe) {
        Write-Host "Installing Fedora Media Writer via winget..."
        & winget install --id Fedora.FedoraMediaWriter --exact --accept-package-agreements --accept-source-agreements
        $exe = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    }
    if ($exe) {
        Write-Host "Launching $exe..."
        Start-Process -FilePath $exe
    } else {
        Write-Warning "Installed Fedora Media Writer; launch it from the Start Menu."
    }
}

function Invoke-Export([string]$DestDir) {
    Write-Section "Export Linux Transfer Bundle -> $DestDir"
    New-Item -ItemType Directory -Force -Path $DestDir | Out-Null

    # Export customized 02a-vivobook-s15-silverblue-setup.sh with LF line endings
    $srcSetup = Join-Path $ScriptDir "02a-vivobook-s15-silverblue-setup.sh"
    $content = [IO.File]::ReadAllText($srcSetup).Replace("`r`n", "`n")
    $content = $content -replace 'MODE="full"', "MODE=`"$SetupMode`""
    $content = $content -replace 'EC_MODE="yes"', "EC_MODE=`"$EcMode`""
    $content = $content -replace 'HOWDY_MODE="yes"', "HOWDY_MODE=`"$HowdyMode`""
    $content = $content -replace 'WIFI_MODE="yes"', "WIFI_MODE=`"$WifiMode`""
    [IO.File]::WriteAllText((Join-Path $DestDir "02a-vivobook-s15-silverblue-setup.sh"), $content, (New-Object Text.UTF8Encoding($false)))

    # Copy verify script (LF)
    $srcVerify = Join-Path $ScriptDir "03-snapdragon-verify-hardware.sh"
    $vContent = [IO.File]::ReadAllText($srcVerify).Replace("`r`n", "`n")
    [IO.File]::WriteAllText((Join-Path $DestDir "03-snapdragon-verify-hardware.sh"), $vContent, (New-Object Text.UTF8Encoding($false)))

    # Copy cheat sheet
    $csPath = Join-Path $ProjectRoot "MANUAL-STEPS-CHEATSHEET.md"
    if (Test-Path $csPath) { Copy-Item $csPath (Join-Path $DestDir "MANUAL-STEPS-CHEATSHEET.md") -Force }

    # Copy firmware-backup if present
    if (Test-Path $FwDir) {
        $dstFw = Join-Path $DestDir "firmware-backup"
        New-Item -ItemType Directory -Force -Path $dstFw | Out-Null
        Copy-Item (Join-Path $FwDir "*") $dstFw -Force -ErrorAction SilentlyContinue
    }

    # Copy verified BSP .exe if present
    $bspPath = Join-Path $BspDir $BspFileName
    if (Test-Path $bspPath) {
        Copy-Item $bspPath (Join-Path $DestDir $BspFileName) -Force
    }

    Write-Host "Bundle exported successfully to $DestDir" -ForegroundColor Green
}

# Main dispatch
$didAction = $false
if ($DownloadIso)        { Invoke-IsoDownload; $didAction = $true }
if ($StageFirmware)      { Invoke-FirmwareStage; $didAction = $true }
if ($DownloadBsp)        { Invoke-BspDownload; $didAction = $true }
if ($ShrinkCGB -gt 0)    { Invoke-SafeShrink -ShrinkGB $ShrinkCGB; $didAction = $true }
if ($InstallMediaWriter) { Invoke-MediaWriter; $didAction = $true }
if ($ExportBundle)       { Invoke-Export -DestDir $ExportBundle; $didAction = $true }

if ($CheckOnly -or -not $didAction) {
    Invoke-Audit
}
