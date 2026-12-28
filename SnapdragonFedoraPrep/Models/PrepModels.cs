// SPDX-License-Identifier: MIT
using System.IO;

namespace SnapdragonFedoraPrep.Models;

public enum FedoraEdition
{
    Silverblue45,
    Workstation45
}

public enum DiskInstallMode
{
    SafeConfirmDisk,
    FullUnattendedFreeSpace
}

public static class AppConstants
{
    public const string FallbackSilverblueIsoName = "Fedora-Silverblue-Installer-45-1.4.aarch64.iso";
    public const string FallbackSilverblueIsoUrl = "https://download.fedoraproject.org/pub/fedora/linux/releases/45/Silverblue/aarch64/iso/" + FallbackSilverblueIsoName;
    public const string FallbackSilverblueIsoSha256 = "907ff9ed6e7c2c374f760e9adf8da5bb92c468359e0573e6288295c7a9f764c2";
    public const long FallbackSilverblueIsoSize = 3076206592L;

    public const string FallbackWorkstationIsoName = "Fedora-Workstation-Live-45-1.4.aarch64.iso";
    public const string FallbackWorkstationIsoUrl = "https://download.fedoraproject.org/pub/fedora/linux/releases/45/Workstation/aarch64/iso/" + FallbackWorkstationIsoName;

    // Backwards-compatible aliases used by existing helpers
    public const string FallbackIsoName = FallbackSilverblueIsoName;
    public const string FallbackIsoUrl = FallbackSilverblueIsoUrl;
    public const string FallbackIsoSha256 = FallbackSilverblueIsoSha256;
    public const long FallbackIsoSize = FallbackSilverblueIsoSize;

    public const string BspFileName = "SOCPackage_forWebSite_Qualcomm_Z_V1.367.7800.0_44984.exe";
    public const string BspUrl = "https://dlcdnets.asus.com/pub/ASUS/nb/Image/Driver/DriverPackage/44984/" + BspFileName;
    public const string BspSha256 = "90bb38a0e60085ce5cd43ab8583d84843c36cc7763d457241f022c8b032867bc";

    public const string GrubKargs = "clk_ignore_unused systemd.tpm2_wait=0";
    public const string SetupCmd = "bash 02-snapdragon-fedora-setup.sh";
    public const string VerifyCmd = "bash 03-snapdragon-verify-hardware.sh";
    public const string HowdyCmd = "cd ~/vivobook-s15-fedora && sudo userspace/howdy/install-howdy.sh add \"$USER\" && sudo userspace/howdy/install-howdy.sh test-cam && sudo userspace/howdy/install-howdy.sh pam";

    public const int MinFedoraGB = 80;
    public const int RecommendedFedoraGB = 120;
    public const int WindowsReserveGB = 30;

    public static readonly string[] RequiredFirmwareFiles =
    [
        "qcadsp8380.mbn",
        "adsp_dtbs.elf",
        "qccdsp8380.mbn",
        "cdsp_dtbs.elf",
        "qcdxkmsuc8380.mbn",
        "qcvss8380.mbn"
    ];
}

public sealed class PartitionInfo
{
    public int Index { get; set; }
    public string Type { get; set; } = "";
    public double SizeGB { get; set; }
    public double OffsetGB { get; set; }
    public bool IsNotableExisting { get; set; }
    public string Note { get; set; } = "";
    public string DisplayTitle => $"Partition #{Index} — {Type}";
    public string DisplayDetail => $"{SizeGB:F2} GB @ {OffsetGB:F2} GB{(string.IsNullOrEmpty(Note) ? "" : $"  •  {Note}")}";
}

public sealed class UsbDriveInfo
{
    public int Index { get; set; }
    public string Model { get; set; } = "";
    public double SizeGB { get; set; }
    public string DisplayText => $"Disk #{Index}: {Model} ({SizeGB:F1} GB)";
}

public sealed class FirmwareFileStatus
{
    public string FileName { get; set; } = "";
    public bool InDriverStore { get; set; }
    public string? DriverStorePath { get; set; }
    public bool InBackup { get; set; }
    public string StatusText => InBackup ? "Staged in backup" : (InDriverStore ? "Found in DriverStore" : "Missing locally (use BSP)");
}

public sealed class SystemAuditResult
{
    public string Manufacturer { get; set; } = "";
    public string Model { get; set; } = "";
    public string CpuName { get; set; } = "";
    public int CpuCores { get; set; }
    public double RamGB { get; set; }
    public string BiosVersion { get; set; } = "";
    public string OsArchitecture { get; set; } = "";
    public bool IsAdmin { get; set; }
    public bool IsS5507 { get; set; }
    public string DetectedDeviceId { get; set; } = "generic-snapdragon";

    public int BitLockerCode { get; set; } = -1;
    public string BitLockerText { get; set; } = "Unknown";
    public bool BitLockerOk => BitLockerCode == 2;

    public int FastStartupValue { get; set; } = -1;
    public string FastStartupText { get; set; } = "Unknown";
    public bool FastStartupOk => FastStartupValue == 0;

    public bool? SecureBootEnabled { get; set; }
    public string SecureBootText { get; set; } = "Requires Admin";

    public double CTotalGB { get; set; }
    public double CFreeGB { get; set; }
    public int MaxSafeShrinkGB { get; set; }

    public List<PartitionInfo> Disk0Partitions { get; set; } = [];
    public List<UsbDriveInfo> UsbDrives { get; set; } = [];
    public List<FirmwareFileStatus> FirmwareFiles { get; set; } = [];
}

public sealed class IsoMetadata
{
    public FedoraEdition Edition { get; set; } = FedoraEdition.Silverblue45;
    public string FileName { get; set; } = AppConstants.FallbackSilverblueIsoName;
    public string Url { get; set; } = AppConstants.FallbackSilverblueIsoUrl;
    public string Sha256 { get; set; } = AppConstants.FallbackSilverblueIsoSha256;
    public long SizeBytes { get; set; } = AppConstants.FallbackSilverblueIsoSize;
    public bool FromLiveFeed { get; set; }
}

public sealed class SetupOptions
{
    public string DeviceProfileId { get; set; } = "asus-vivobook-s15-qad";
    public FedoraEdition Edition { get; set; } = FedoraEdition.Silverblue45;
    public int FedoraSizeGB { get; set; } = 150;
    public bool FullKernelBuild { get; set; } = true;
    public bool EnableEcSuspend { get; set; } = true;
    public bool EnableHowdy { get; set; } = true;
    public bool EnableWifiWatchdog { get; set; } = true;
}

public sealed class AutoInstallConfig
{
    public string DeviceProfileId { get; set; } = "asus-vivobook-s15-qad";
    public FedoraEdition Edition { get; set; } = FedoraEdition.Silverblue45;
    public DiskInstallMode DiskMode { get; set; } = DiskInstallMode.SafeConfirmDisk;
    public string FullName { get; set; } = "Fedora User";
    public string Username { get; set; } = "user";
    public string Password { get; set; } = "";
    public string Hostname { get; set; } = "snapdragon-fedora";
    public string Timezone { get; set; } = "America/Los_Angeles";
    public string KeyboardLayout { get; set; } = "us";
    public bool EnableLuks { get; set; } = true;
    public string LuksPassphrase { get; set; } = "";
    public string WifiSsid { get; set; } = "";
    public string WifiPassword { get; set; } = "";
    public bool PrebakeVivobookOci { get; set; } = true;
}

public static class ProjectPaths
{
    public static string FindProjectRoot()
    {
        var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var dir = new DirectoryInfo(baseDir);
        for (int i = 0; i < 6 && dir != null; i++)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "scripts")) &&
                File.Exists(Path.Combine(dir.FullName, "scripts", "02-snapdragon-fedora-setup.sh")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        return baseDir;
    }
}
