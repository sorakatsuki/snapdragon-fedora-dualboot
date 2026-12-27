using System.IO;

namespace VivobookFedoraPrep.Models;

public static class AppConstants
{
    public const string FallbackIsoName = "Fedora-Silverblue-Installer-45-1.4.aarch64.iso";
    public const string FallbackIsoUrl = "https://download.fedoraproject.org/pub/fedora/linux/releases/45/Silverblue/aarch64/iso/" + FallbackIsoName;
    public const string FallbackIsoSha256 = "907ff9ed6e7c2c374f760e9adf8da5bb92c468359e0573e6288295c7a9f764c2";
    public const long FallbackIsoSize = 3076206592L;

    public const string BspFileName = "SOCPackage_forWebSite_Qualcomm_Z_V1.367.7800.0_44984.exe";
    public const string BspUrl = "https://dlcdnets.asus.com/pub/ASUS/nb/Image/Driver/DriverPackage/44984/" + BspFileName;
    public const string BspSha256 = "90bb38a0e60085ce5cd43ab8583d84843c36cc7763d457241f022c8b032867bc";

    public const string GrubKargs = "clk_ignore_unused systemd.tpm2_wait=0";
    public const string SetupCmd = "bash 02-fedora-silverblue-setup.sh";
    public const string VerifyCmd = "bash 03-verify-hardware.sh";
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
    public string FileName { get; set; } = AppConstants.FallbackIsoName;
    public string Url { get; set; } = AppConstants.FallbackIsoUrl;
    public string Sha256 { get; set; } = AppConstants.FallbackIsoSha256;
    public long SizeBytes { get; set; } = AppConstants.FallbackIsoSize;
    public bool FromLiveFeed { get; set; }
}

public sealed class SetupOptions
{
    public int FedoraSizeGB { get; set; } = 150;
    public bool FullKernelBuild { get; set; } = true;
    public bool EnableEcSuspend { get; set; } = true;
    public bool EnableHowdy { get; set; } = true;
    public bool EnableWifiWatchdog { get; set; } = true;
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
                File.Exists(Path.Combine(dir.FullName, "scripts", "02-fedora-silverblue-setup.sh")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        return baseDir;
    }
}
