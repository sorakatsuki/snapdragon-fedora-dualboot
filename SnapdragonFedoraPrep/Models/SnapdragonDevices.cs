// SPDX-License-Identifier: MIT
namespace SnapdragonFedoraPrep.Models;

public enum SoCFamily
{
    SnapdragonXElite,
    SnapdragonXPlus,
    Snapdragon8cxGen3,
    GenericSnapdragon
}

public enum FirmwareTier
{
    UpstreamLinuxFirmware,
    WindowsExtractRequired,
    VivobookCustomOci
}

public sealed class SnapdragonDeviceProfile
{
    public string Id { get; init; } = "";
    public string Vendor { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string SoC { get; init; } = "";
    public SoCFamily SoCFamily { get; init; }
    public string DtbName { get; init; } = "";
    public FirmwareTier FirmwareTier { get; init; }
    public string BiosKey { get; init; } = "F2";
    public string BootMenuKey { get; init; } = "ESC / F12";
    public string[] MatchPatterns { get; init; } = [];
    public bool SupportsVivobookOci { get; init; }
    public string Notes { get; init; } = "";

    public string KernelArgs => SoCFamily == SoCFamily.Snapdragon8cxGen3
        ? "clk_ignore_unused pd_ignore_unused systemd.tpm2_wait=0 efi=noruntime arm64.nopauth"
        : "clk_ignore_unused pd_ignore_unused systemd.tpm2_wait=0";

    public string FirmwareTierBadge => FirmwareTier switch
    {
        FirmwareTier.UpstreamLinuxFirmware => "Tier 1: Upstream linux-firmware",
        FirmwareTier.VivobookCustomOci => "Tier 2+: Full Custom OCI (BurninChrome)",
        _ => "Tier 2: qcom-firmware-extract from Windows"
    };

    public string DropdownLabel => $"{Vendor} — {DisplayName} ({SoC})";

    public override string ToString() => DropdownLabel;
}

public static class SnapdragonCatalog
{
    public static readonly IReadOnlyList<SnapdragonDeviceProfile> All =
    [
        // === ASUS ===
        new()
        {
            Id = "asus-vivobook-s15-qad",
            Vendor = "ASUS",
            DisplayName = "Vivobook S 15 (S5507QAD / S5507QA)",
            SoC = "Snapdragon X Elite X1E-78-100",
            SoCFamily = SoCFamily.SnapdragonXElite,
            DtbName = "qcom/x1e80100-asus-vivobook-s15.dtb",
            FirmwareTier = FirmwareTier.VivobookCustomOci,
            BiosKey = "F2",
            BootMenuKey = "ESC",
            MatchPatterns = ["S5507QAD", "S5507QA", "Vivobook S 15 S5507"],
            SupportsVivobookOci = true,
            Notes = "Full hardware support via BurninChrome/vivobook-s15-fedora (audio, mics, RGB/IR cameras, Howdy, Fn keys/backlight, iris decode, optional EC/s2idle). Optional WSL2 OCI pre-bake puts all of this directly into Boot #1!"
        },
        new()
        {
            Id = "asus-vivobook-s15-x1p",
            Vendor = "ASUS",
            DisplayName = "Vivobook S 15 (X1P-42-100 Purwa)",
            SoC = "Snapdragon X Plus X1P-42-100",
            SoCFamily = SoCFamily.SnapdragonXPlus,
            DtbName = "qcom/x1p42100-asus-vivobook-s15.dtb",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F2",
            BootMenuKey = "ESC",
            MatchPatterns = ["S5507", "X1P-42-100", "X1P42100"],
            Notes = "Uses the Purwa (X1P-42-100) device tree — do NOT apply the S5507QAD X1E80100 overlays or custom OCI image. Extract firmware via qcom-firmware-extract."
        },
        new()
        {
            Id = "asus-zenbook-a14",
            Vendor = "ASUS",
            DisplayName = "Zenbook A14 (UX3407QA / UX3407RA)",
            SoC = "Snapdragon X / X Elite",
            SoCFamily = SoCFamily.SnapdragonXElite,
            DtbName = "qcom/x1e80100-asus-zenbook-a14.dtb",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F2",
            BootMenuKey = "ESC",
            MatchPatterns = ["UX3407", "Zenbook A14"],
            Notes = "Boots via Fedora 45 Stubble. Run qcom-firmware-extract after first boot to load GPU/DSP/audio firmware from Windows."
        },
        new()
        {
            Id = "asus-zenbook-a16",
            Vendor = "ASUS",
            DisplayName = "Zenbook A16 (UX3607OA)",
            SoC = "Snapdragon X Elite",
            SoCFamily = SoCFamily.SnapdragonXElite,
            DtbName = "qcom/x1e80100-asus-zenbook-a16.dtb",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F2",
            BootMenuKey = "ESC",
            MatchPatterns = ["UX3607", "Zenbook A16"],
            Notes = "Uses Fedora 45 Stubble automatic DTB selection with firmware extracted from Windows."
        },

        // === LENOVO ===
        new()
        {
            Id = "lenovo-thinkpad-t14s-g6",
            Vendor = "Lenovo",
            DisplayName = "ThinkPad T14s Gen 6 (Snapdragon)",
            SoC = "Snapdragon X Elite X1E-78-100",
            SoCFamily = SoCFamily.SnapdragonXElite,
            DtbName = "qcom/x1e78100-lenovo-thinkpad-t14s.dtb",
            FirmwareTier = FirmwareTier.UpstreamLinuxFirmware,
            BiosKey = "F1",
            BootMenuKey = "F12",
            MatchPatterns = ["21N1", "21N2", "ThinkPad T14s Gen 6"],
            Notes = "Tier 1 flagship support! Core firmware ships in upstream linux-firmware; running qcom-firmware-extract is optional to grab newer Windows blobs."
        },
        new()
        {
            Id = "lenovo-thinkpad-t14s-g7",
            Vendor = "Lenovo",
            DisplayName = "ThinkPad T14s Gen 7 (Snapdragon)",
            SoC = "Snapdragon X Elite / Plus",
            SoCFamily = SoCFamily.SnapdragonXElite,
            DtbName = "auto (Stubble)",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F1",
            BootMenuKey = "F12",
            MatchPatterns = ["ThinkPad T14s Gen 7"],
            Notes = "Uses Fedora 45 Stubble automatic DTB selection. Run qcom-firmware-extract after first boot."
        },
        new()
        {
            Id = "lenovo-yoga-slim-7x",
            Vendor = "Lenovo",
            DisplayName = "Yoga Slim 7x (14Q8X9)",
            SoC = "Snapdragon X Elite X1E-78-100",
            SoCFamily = SoCFamily.SnapdragonXElite,
            DtbName = "qcom/x1e80100-lenovo-yoga-slim7x.dtb",
            FirmwareTier = FirmwareTier.UpstreamLinuxFirmware,
            BiosKey = "F2 (or Novo)",
            BootMenuKey = "F12 (or Novo)",
            MatchPatterns = ["83ED", "14Q8X9", "Yoga Slim 7x"],
            Notes = "Tier 1 support! Core firmware is already in upstream linux-firmware; qcom-firmware-extract is optional for newer versions."
        },
        new()
        {
            Id = "lenovo-thinkbook-16-g7",
            Vendor = "Lenovo",
            DisplayName = "ThinkBook 16 Gen 7 QOY",
            SoC = "Snapdragon X Plus X1P-42-100",
            SoCFamily = SoCFamily.SnapdragonXPlus,
            DtbName = "qcom/x1p42100-lenovo-thinkbook-16.dtb",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F2",
            BootMenuKey = "F12",
            MatchPatterns = ["21NH", "ThinkBook 16 G7 QOY", "ThinkBook 16 Gen 7"],
            Notes = "Requires qcom-firmware-extract from the Windows partition after install."
        },
        new()
        {
            Id = "lenovo-thinkpad-x13s",
            Vendor = "Lenovo",
            DisplayName = "ThinkPad X13s Gen 1",
            SoC = "Snapdragon 8cx Gen 3 (SC8280XP)",
            SoCFamily = SoCFamily.Snapdragon8cxGen3,
            DtbName = "qcom/sc8280xp-lenovo-thinkpad-x13s.dtb",
            FirmwareTier = FirmwareTier.UpstreamLinuxFirmware,
            BiosKey = "F1",
            BootMenuKey = "F12",
            MatchPatterns = ["21BX", "21BY", "ThinkPad X13s"],
            Notes = "Tier 1 8cx Gen 3 support! Automatically adds efi=noruntime arm64.nopauth to GRUB and bootloader kernel args."
        },

        // === DELL ===
        new()
        {
            Id = "dell-xps-13-9345",
            Vendor = "Dell",
            DisplayName = "XPS 13 (9345)",
            SoC = "Snapdragon X Elite",
            SoCFamily = SoCFamily.SnapdragonXElite,
            DtbName = "qcom/x1e80100-dell-xps13-9345.dtb",
            FirmwareTier = FirmwareTier.UpstreamLinuxFirmware,
            BiosKey = "F2",
            BootMenuKey = "F12",
            MatchPatterns = ["XPS 13 9345", "XPS 9345"],
            Notes = "Tier 1 support! Core firmware is included in upstream linux-firmware; qcom-firmware-extract is optional."
        },
        new()
        {
            Id = "dell-inspiron-14-plus-7441",
            Vendor = "Dell",
            DisplayName = "Inspiron 14 Plus (7441)",
            SoC = "Snapdragon X Plus / Elite",
            SoCFamily = SoCFamily.SnapdragonXPlus,
            DtbName = "qcom/x1e80100-dell-inspiron-14-plus-7441.dtb",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F2",
            BootMenuKey = "F12",
            MatchPatterns = ["7441", "Inspiron 14 Plus 7441"],
            Notes = "Boots via Fedora 45 Stubble. Run qcom-firmware-extract after first boot."
        },
        new()
        {
            Id = "dell-latitude-7455",
            Vendor = "Dell",
            DisplayName = "Latitude 7455",
            SoC = "Snapdragon X Elite / Plus",
            SoCFamily = SoCFamily.SnapdragonXElite,
            DtbName = "qcom/x1e80100-dell-latitude-7455.dtb",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F2",
            BootMenuKey = "F12",
            MatchPatterns = ["Latitude 7455"],
            Notes = "Boots via Fedora 45 Stubble. Run qcom-firmware-extract after first boot."
        },

        // === MICROSOFT SURFACE ===
        new()
        {
            Id = "microsoft-surface-laptop-7-13",
            Vendor = "Microsoft",
            DisplayName = "Surface Laptop 7 (13.8-inch)",
            SoC = "Snapdragon X Plus / Elite",
            SoCFamily = SoCFamily.SnapdragonXElite,
            DtbName = "qcom/x1e80100-microsoft-romulus13.dtb",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "Vol Up + Power",
            BootMenuKey = "Vol Down + Power",
            MatchPatterns = ["Surface Laptop, 7th Edition", "Romulus13"],
            Notes = "Hold Volume Up while pressing Power to enter Surface UEFI and disable Secure Boot. Extract firmware via qcom-firmware-extract."
        },
        new()
        {
            Id = "microsoft-surface-laptop-7-15",
            Vendor = "Microsoft",
            DisplayName = "Surface Laptop 7 (15-inch)",
            SoC = "Snapdragon X Elite",
            SoCFamily = SoCFamily.SnapdragonXElite,
            DtbName = "qcom/x1e80100-microsoft-romulus15.dtb",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "Vol Up + Power",
            BootMenuKey = "Vol Down + Power",
            MatchPatterns = ["Romulus15"],
            Notes = "Hold Volume Up while pressing Power to enter Surface UEFI and disable Secure Boot. Extract firmware via qcom-firmware-extract."
        },
        new()
        {
            Id = "microsoft-surface-pro-11",
            Vendor = "Microsoft",
            DisplayName = "Surface Pro (11th Edition)",
            SoC = "Snapdragon X Plus / Elite",
            SoCFamily = SoCFamily.SnapdragonXElite,
            DtbName = "qcom/x1e80100-microsoft-denali.dtb",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "Vol Up + Power",
            BootMenuKey = "Vol Down + Power",
            MatchPatterns = ["Surface Pro, 11th Edition", "Denali"],
            Notes = "Hold Volume Up while pressing Power for Surface UEFI. Extract firmware via qcom-firmware-extract; OLED/5G sensors may need newer kernels."
        },
        new()
        {
            Id = "microsoft-dev-kit-2023",
            Vendor = "Microsoft",
            DisplayName = "Windows Dev Kit 2023 (Volterra)",
            SoC = "Snapdragon 8cx Gen 3 (SC8280XP)",
            SoCFamily = SoCFamily.Snapdragon8cxGen3,
            DtbName = "qcom/sc8280xp-microsoft-blackrock.dtb",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "Vol Up + Power",
            BootMenuKey = "Vol Down + Power",
            MatchPatterns = ["Dev Kit 2023", "Blackrock", "Volterra"],
            Notes = "Automatically adds efi=noruntime arm64.nopauth to GRUB and bootloader kernel args."
        },

        // === HP ===
        new()
        {
            Id = "hp-elitebook-ultra-g1q",
            Vendor = "HP",
            DisplayName = "EliteBook Ultra G1q",
            SoC = "Snapdragon X Elite",
            SoCFamily = SoCFamily.SnapdragonXElite,
            DtbName = "qcom/x1e80100-hp-elitebook-ultra-g1q.dtb",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F10",
            BootMenuKey = "F9",
            MatchPatterns = ["EliteBook Ultra G1q"],
            Notes = "Boots via Fedora 45 Stubble. Run qcom-firmware-extract after first boot."
        },
        new()
        {
            Id = "hp-omnibook-x-14",
            Vendor = "HP",
            DisplayName = "OmniBook X 14 (14-fe1xxx)",
            SoC = "Snapdragon X Elite / Plus",
            SoCFamily = SoCFamily.SnapdragonXElite,
            DtbName = "qcom/x1p42100-hp-omnibook-x14.dtb",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F10",
            BootMenuKey = "F9",
            MatchPatterns = ["OmniBook X", "14-fe1"],
            Notes = "Boots via Fedora 45 Stubble. Run qcom-firmware-extract after first boot."
        },
        new()
        {
            Id = "hp-elitebook-6-g1q",
            Vendor = "HP",
            DisplayName = "EliteBook 6 G1q",
            SoC = "Snapdragon X / X Plus",
            SoCFamily = SoCFamily.SnapdragonXPlus,
            DtbName = "auto (Stubble)",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F10",
            BootMenuKey = "F9",
            MatchPatterns = ["EliteBook 6 G1q"],
            Notes = "Uses Fedora 45 Stubble automatic DTB selection. Run qcom-firmware-extract after first boot."
        },
        new()
        {
            Id = "hp-omnibook-5",
            Vendor = "HP",
            DisplayName = "OmniBook 5 (16\" OLED Snapdragon)",
            SoC = "Snapdragon X / X Plus",
            SoCFamily = SoCFamily.SnapdragonXPlus,
            DtbName = "auto (Stubble)",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F10",
            BootMenuKey = "F9",
            MatchPatterns = ["OmniBook 5"],
            Notes = "Uses Fedora 45 Stubble automatic DTB selection. Run qcom-firmware-extract after first boot."
        },

        // === ACER ===
        new()
        {
            Id = "acer-swift-14-ai",
            Vendor = "Acer",
            DisplayName = "Swift 14 AI (SF14-11)",
            SoC = "Snapdragon X Plus X1P-64-100",
            SoCFamily = SoCFamily.SnapdragonXPlus,
            DtbName = "qcom/x1p64100-acer-swift-sf14-11.dtb",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F2",
            BootMenuKey = "F12",
            MatchPatterns = ["SF14-11", "Swift 14 AI"],
            Notes = "Boots via Fedora 45 Stubble. Run qcom-firmware-extract after first boot."
        },
        new()
        {
            Id = "acer-swift-go-14-ai",
            Vendor = "Acer",
            DisplayName = "Swift Go 14 AI (SFG14-01)",
            SoC = "Snapdragon X Plus",
            SoCFamily = SoCFamily.SnapdragonXPlus,
            DtbName = "auto (Stubble)",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F2",
            BootMenuKey = "F12",
            MatchPatterns = ["SFG14-01", "Swift Go 14 AI"],
            Notes = "Uses Fedora 45 Stubble automatic DTB selection. Run qcom-firmware-extract after first boot."
        },

        // === SAMSUNG ===
        new()
        {
            Id = "samsung-galaxy-book4-edge",
            Vendor = "Samsung",
            DisplayName = "Galaxy Book4 Edge (14\" / 16\")",
            SoC = "Snapdragon X Elite",
            SoCFamily = SoCFamily.SnapdragonXElite,
            DtbName = "qcom/x1e80100-samsung-galaxy-book4-edge.dtb",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F2",
            BootMenuKey = "F10",
            MatchPatterns = ["940XMA", "960XMA", "Galaxy Book4 Edge"],
            Notes = "Boots via Fedora 45 Stubble. Run qcom-firmware-extract after first boot."
        },

        // === GENERIC FALLBACK ===
        new()
        {
            Id = "generic-snapdragon",
            Vendor = "Generic",
            DisplayName = "Generic Snapdragon X / 8cx Laptop (Auto Stubble)",
            SoC = "Snapdragon X1E / X1P / SC8280XP",
            SoCFamily = SoCFamily.GenericSnapdragon,
            DtbName = "auto (Fedora 45 Stubble)",
            FirmwareTier = FirmwareTier.WindowsExtractRequired,
            BiosKey = "F2 / F1 / F10",
            BootMenuKey = "ESC / F12 / F9",
            MatchPatterns = [],
            Notes = "Fallback profile using Fedora 45 Stubble CHID-to-DTB auto-selection and qcom-firmware-extract. If your laptop uses Snapdragon 8cx Gen 3, select ThinkPad X13s or Dev Kit 2023 so efi=noruntime arm64.nopauth are included."
        }
    ];

    public static SnapdragonDeviceProfile Detect(string manufacturer, string model, string cpuName)
    {
        var haystack = $"{manufacturer} {model} {cpuName}";
        foreach (var profile in All)
        {
            if (profile.MatchPatterns.Length == 0) continue;
            if (profile.MatchPatterns.Any(p => haystack.Contains(p, StringComparison.OrdinalIgnoreCase)))
                return profile;
        }

        if (haystack.Contains("8cx Gen 3", StringComparison.OrdinalIgnoreCase) ||
            haystack.Contains("SC8280XP", StringComparison.OrdinalIgnoreCase))
        {
            return All.First(p => p.Id == "lenovo-thinkpad-x13s");
        }

        return All.First(p => p.Id == "generic-snapdragon");
    }

    public static SnapdragonDeviceProfile FindById(string id) =>
        All.FirstOrDefault(p => p.Id == id) ?? All.First(p => p.Id == "generic-snapdragon");
}
