// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using SnapdragonFedoraPrep.Models;

namespace SnapdragonFedoraPrep.Services;

public static class SystemInspector
{
    public static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static SystemAuditResult Inspect(string projectRoot)
    {
        var result = new SystemAuditResult
        {
            OsArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            IsAdmin = IsElevated()
        };

        // Computer System
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Manufacturer, Model, TotalPhysicalMemory FROM Win32_ComputerSystem");
            foreach (ManagementObject obj in searcher.Get())
            {
                result.Manufacturer = obj["Manufacturer"]?.ToString()?.Trim() ?? "";
                result.Model = obj["Model"]?.ToString()?.Trim() ?? "";
                if (obj["TotalPhysicalMemory"] is ulong mem)
                    result.RamGB = Math.Round(mem / (1024.0 * 1024.0 * 1024.0), 1);
                break;
            }
        }
        catch { }

        result.IsS5507 = result.Model.Contains("S5507", StringComparison.OrdinalIgnoreCase);

        // CPU
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores FROM Win32_Processor");
            foreach (ManagementObject obj in searcher.Get())
            {
                result.CpuName = obj["Name"]?.ToString()?.Trim() ?? "";
                if (obj["NumberOfCores"] is uint cores) result.CpuCores = (int)cores;
                break;
            }
        }
        catch { }

        result.DetectedDeviceId = SnapdragonCatalog.Detect(result.Manufacturer, result.Model, result.CpuName).Id;

        // BIOS
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT SMBIOSBIOSVersion FROM Win32_BIOS");
            foreach (ManagementObject obj in searcher.Get())
            {
                result.BiosVersion = obj["SMBIOSBIOSVersion"]?.ToString()?.Trim() ?? "";
                break;
            }
        }
        catch { }

        // BitLocker (works non-elevated via Shell.Application)
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType != null)
            {
                dynamic shell = Activator.CreateInstance(shellType)!;
                dynamic ns = shell.NameSpace("C:");
                object? val = ns.Self.ExtendedProperty("System.Volume.BitLockerProtection");
                if (val != null)
                {
                    result.BitLockerCode = Convert.ToInt32(val);
                    result.BitLockerText = result.BitLockerCode switch
                    {
                        2 => "OFF (Ready)",
                        1 => "ON (Suspend/disable before shrinking!)",
                        _ => $"Code {result.BitLockerCode} (Verify in Settings)"
                    };
                }
            }
        }
        catch
        {
            result.BitLockerText = "Unable to query";
        }

        // Fast Startup
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power");
            if (key?.GetValue("HiberbootEnabled") is int val)
            {
                result.FastStartupValue = val;
                result.FastStartupText = val == 0 ? "OFF (Ready)" : "ON (Disable in Power Options)";
            }
        }
        catch
        {
            result.FastStartupText = "Unable to query";
        }

        // Secure Boot (admin only)
        if (result.IsAdmin)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -Command \"Confirm-SecureBootUEFI\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    var output = proc.StandardOutput.ReadToEnd().Trim();
                    proc.WaitForExit(5000);
                    if (proc.ExitCode == 0 && bool.TryParse(output, out var enabled))
                    {
                        result.SecureBootEnabled = enabled;
                        result.SecureBootText = enabled ? "ON (Disable in BIOS via F2)" : "OFF (Ready)";
                    }
                    else
                    {
                        result.SecureBootText = "Unable to read";
                    }
                }
            }
            catch
            {
                result.SecureBootText = "Unable to read";
            }
        }
        else
        {
            result.SecureBootText = "Admin needed to query (check via F2)";
        }

        // C: logical disk
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Size, FreeSpace FROM Win32_LogicalDisk WHERE DeviceID='C:'");
            foreach (ManagementObject obj in searcher.Get())
            {
                if (obj["Size"] is ulong size) result.CTotalGB = Math.Round(size / (1024.0 * 1024.0 * 1024.0), 2);
                if (obj["FreeSpace"] is ulong free) result.CFreeGB = Math.Round(free / (1024.0 * 1024.0 * 1024.0), 2);
                result.MaxSafeShrinkGB = Math.Max(0, (int)Math.Floor(result.CFreeGB - AppConstants.WindowsReserveGB));
                break;
            }
        }
        catch { }

        // Disk 0 partitions
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Index, Type, Size, StartingOffset FROM Win32_DiskPartition WHERE DiskIndex=0");
            var list = new List<PartitionInfo>();
            foreach (ManagementObject obj in searcher.Get())
            {
                var idx = Convert.ToInt32(obj["Index"]);
                var type = obj["Type"]?.ToString() ?? "Unknown";
                var sz = obj["Size"] is ulong s ? Math.Round(s / (1024.0 * 1024.0 * 1024.0), 2) : 0;
                var off = obj["StartingOffset"] is ulong o ? Math.Round(o / (1024.0 * 1024.0 * 1024.0), 2) : 0;
                bool notable = false;
                string note = "";

                if (type.Contains("System", StringComparison.OrdinalIgnoreCase) && sz >= 1.0)
                {
                    notable = true;
                    note = "Large EFI (possible prior Linux install)";
                }
                else if (type.Contains("Unknown", StringComparison.OrdinalIgnoreCase) && sz >= 10.0)
                {
                    notable = true;
                    note = "Non-Windows data (possible prior Linux root)";
                }
                else if (type.Contains("Basic Data", StringComparison.OrdinalIgnoreCase) && sz >= 50.0)
                {
                    note = "Windows C: OS Volume";
                }

                list.Add(new PartitionInfo
                {
                    Index = idx,
                    Type = type,
                    SizeGB = sz,
                    OffsetGB = off,
                    IsNotableExisting = notable,
                    Note = note
                });
            }
            result.Disk0Partitions = list.OrderBy(p => p.OffsetGB).ToList();
        }
        catch { }

        // USB Drives
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Index, Model, Size FROM Win32_DiskDrive WHERE InterfaceType='USB'");
            foreach (ManagementObject obj in searcher.Get())
            {
                result.UsbDrives.Add(new UsbDriveInfo
                {
                    Index = Convert.ToInt32(obj["Index"]),
                    Model = obj["Model"]?.ToString()?.Trim() ?? "USB Drive",
                    SizeGB = obj["Size"] is ulong s ? Math.Round(s / (1024.0 * 1024.0 * 1024.0), 2) : 0
                });
            }
        }
        catch { }

        // Firmware status
        result.FirmwareFiles = ScanFirmware(projectRoot);
        return result;
    }

    public static List<FirmwareFileStatus> ScanFirmware(string projectRoot)
    {
        var backupDir = Path.Combine(projectRoot, "firmware-backup");
        var dsRoot = @"C:\Windows\System32\DriverStore\FileRepository";
        var statuses = new List<FirmwareFileStatus>();

        foreach (var fileName in AppConstants.RequiredFirmwareFiles)
        {
            string? foundPath = null;
            try
            {
                if (Directory.Exists(dsRoot))
                {
                    foundPath = Directory.EnumerateFiles(dsRoot, fileName, SearchOption.AllDirectories)
                        .Select(p => new FileInfo(p))
                        .OrderByDescending(fi => fi.LastWriteTimeUtc)
                        .Select(fi => fi.FullName)
                        .FirstOrDefault();
                }
            }
            catch { }

            statuses.Add(new FirmwareFileStatus
            {
                FileName = fileName,
                InDriverStore = foundPath != null,
                DriverStorePath = foundPath,
                InBackup = File.Exists(Path.Combine(backupDir, fileName))
            });
        }
        return statuses;
    }
}
