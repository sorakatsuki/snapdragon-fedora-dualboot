// SPDX-License-Identifier: MIT
using System.Text;
using SnapdragonFedoraPrep.Models;

namespace SnapdragonFedoraPrep.Services;

public static class KickstartGenerator
{
    public static string Generate(
        SnapdragonDeviceProfile device,
        AutoInstallConfig config,
        SetupOptions setupOptions,
        string? precomputedPasswordHash = null)
    {
        var sb = new StringBuilder();
        var user = SanitizeIdentifier(config.Username, "user");
        var host = SanitizeHostname(config.Hostname, $"fedora-{device.Id.Split('-').Last()}");
        var fullName = EscapeDoubleQuotes(string.IsNullOrWhiteSpace(config.FullName) ? user : config.FullName.Trim());
        var tz = string.IsNullOrWhiteSpace(config.Timezone) ? "America/Los_Angeles" : config.Timezone.Trim();
        var kbd = string.IsNullOrWhiteSpace(config.KeyboardLayout) ? "us" : config.KeyboardLayout.Trim();
        var pwHash = !string.IsNullOrEmpty(precomputedPasswordHash)
            ? precomputedPasswordHash
            : Sha512Crypt.Hash(string.IsNullOrEmpty(config.Password) ? "CHANGE_ME_ON_FIRST_BOOT" : config.Password);

        bool useVivobookOci = device.SupportsVivobookOci
                              && config.Edition == FedoraEdition.Silverblue45
                              && config.PrebakeVivobookOci;

        bool useUnattendedDisk = config.DiskMode == DiskInstallMode.FullUnattendedFreeSpace;
        bool useLuks = config.EnableLuks && !string.IsNullOrEmpty(config.LuksPassphrase);

        sb.AppendLine("# SPDX-License-Identifier: MIT");
        sb.AppendLine($"# Auto-generated Fedora 45 Kickstart for {device.Vendor} {device.DisplayName}");
        sb.AppendLine($"# SoC: {device.SoC} | Edition: {config.Edition} | Tier: {device.FirmwareTierBadge}");
        sb.AppendLine("# SAFETY: Never emits 'clearpart' — Windows C:, EFI, Recovery, and OEM partitions are preserved.");
        sb.AppendLine();
        sb.AppendLine("text");
        sb.AppendLine($"lang en_US.UTF-8");
        sb.AppendLine($"keyboard --vckeymap={kbd} --xlayouts='{kbd}'");
        sb.AppendLine($"timezone {tz} --utc");
        sb.AppendLine($"network --bootproto=dhcp --activate --hostname={host}");
        sb.AppendLine("rootpw --lock");
        sb.AppendLine($"user --name={user} --gecos=\"{fullName}\" --groups=wheel --iscrypted --password={pwHash}");
        sb.AppendLine($"bootloader --append=\"{device.KernelArgs}\"");
        sb.AppendLine("firstboot --disable");
        sb.AppendLine("reboot --eject");
        sb.AppendLine();

        // Include dynamic %pre outputs
        if (useUnattendedDisk)
        {
            sb.AppendLine("# Dual-boot free-space partition layout generated dynamically in %pre");
            sb.AppendLine("%include /tmp/snapdragon-part.ks");
        }
        else
        {
            sb.AppendLine("# Disk mode: Safe Confirm Disk — Anaconda will ask you to confirm free unallocated space.");
            sb.AppendLine("# Do NOT format C:, Windows EFI, Recovery, or OEM partitions.");
        }

        if (useVivobookOci)
        {
            sb.AppendLine("# Pre-baked Vivobook S 15 Silverblue 45 OCI payload located dynamically in %pre");
            sb.AppendLine("%include /tmp/vivobook-payload.ks");
        }
        sb.AppendLine();

        // %pre block (OCI payload locator + optional unattended dual-boot disk locator)
        if (useUnattendedDisk || useVivobookOci)
        {
            sb.AppendLine("%pre --interpreter=/bin/bash --log=/tmp/snapdragon-pre.log");
            sb.AppendLine("set -euo pipefail");

            if (useUnattendedDisk)
            {
                sb.AppendLine(@"
# Locate primary internal NVMe/disk (exclude loop/usb/mmc installer media)
TARGET_DISK=""
for d in $(lsblk -dn -o NAME,TRAN,TYPE | awk '$3==""disk"" && $2!=""usb"" {print $1}'); do
    if [[ ""$d"" == nvme* ]]; then TARGET_DISK=""$d""; break; fi
    [ -z ""$TARGET_DISK"" ] && TARGET_DISK=""$d""
done
echo ""Target disk: /dev/${TARGET_DISK:-NOT_FOUND}""
[ -n ""$TARGET_DISK"" ] || { echo ""ERROR: Could not detect internal NVMe disk"" >&2; exit 1; }

# Find existing Windows EFI System Partition (GPT type c12a7328-f81f-11d2-ba4b-00a0c93ec93b)
EFI_PART=""$(lsblk -rno NAME,PARTTYPE,FSTYPE ""/dev/$TARGET_DISK"" | awk 'tolower($2)==""c12a7328-f81f-11d2-ba4b-00a0c93ec93b"" {print $1; exit}')""
echo ""Existing EFI partition: /dev/${EFI_PART:-NOT_FOUND}""
[ -n ""$EFI_PART"" ] || { echo ""ERROR: Could not detect existing EFI System Partition"" >&2; exit 1; }

cat > /tmp/snapdragon-part.ks <<EOF
ignoredisk --only-use=$TARGET_DISK
part /boot/efi --fstype=efi --onpart=/dev/$EFI_PART --noformat
part /boot --fstype=ext4 --size=1024
");
                if (useLuks)
                {
                    var escapedLuks = EscapeSingleQuotes(config.LuksPassphrase);
                    sb.AppendLine($"part / --fstype=btrfs --grow --encrypted --luks-version=luks2 --passphrase='{escapedLuks}'");
                }
                else
                {
                    sb.AppendLine("part / --fstype=btrfs --grow");
                }
                sb.AppendLine("EOF");
            }

            if (useVivobookOci)
            {
                sb.AppendLine(@"
# Locate pre-baked vivobook-s15-silverblue-45.oci.tar on ISO mount or OEMDRV companion partition
OCI_REL=""vivobook/vivobook-s15-silverblue-45.oci.tar""
OCI_PATH=""""
for d in /run/install/repo /run/install/source /run/install/isodir; do
    if [ -f ""$d/$OCI_REL"" ]; then OCI_PATH=""$d/$OCI_REL""; break; fi
done
if [ -z ""$OCI_PATH"" ]; then
    mkdir -p /run/snapdragon-oemdrv
    for lbl in OEMDRV Fedora-45-Silverblue-aarch64; do
        if mount -o ro ""LABEL=$lbl"" /run/snapdragon-oemdrv 2>/dev/null; then
            if [ -f ""/run/snapdragon-oemdrv/$OCI_REL"" ]; then
                OCI_PATH=""/run/snapdragon-oemdrv/$OCI_REL""
                break
            fi
            umount /run/snapdragon-oemdrv || true
        fi
    done
fi
echo ""OCI payload: ${OCI_PATH:-NOT_FOUND}""
[ -n ""$OCI_PATH"" ] || { echo ""ERROR: Pre-baked OCI archive $OCI_REL not found on ISO or OEMDRV"" >&2; exit 1; }
echo ""ostreecontainer --url=$OCI_PATH --transport=oci-archive --no-signature-verification"" > /tmp/vivobook-payload.ks
");
            }
            sb.AppendLine("%end");
            sb.AppendLine();
        }

        // %post --nochroot to copy installer logs & bundled setup scripts
        sb.AppendLine("%post --nochroot --interpreter=/bin/bash --log=/mnt/sysroot/root/snapdragon-post-nochroot.log");
        sb.AppendLine("cp /tmp/snapdragon-pre.log /mnt/sysroot/root/ 2>/dev/null || true");
        sb.AppendLine($"DEST=\"/mnt/sysroot/home/{user}/snapdragon-setup\"");
        sb.AppendLine("mkdir -p \"$DEST\"");
        sb.AppendLine("for src in /run/install/repo/snapdragon-bundle /run/install/source/snapdragon-bundle /run/install/isodir/snapdragon-bundle; do");
        sb.AppendLine("    if [ -d \"$src\" ]; then cp -a \"$src/.\" \"$DEST/\" && break; fi");
        sb.AppendLine("done");
        sb.AppendLine("chmod +x \"$DEST\"/*.sh 2>/dev/null || true");
        sb.AppendLine("%end");
        sb.AppendLine();

        // %post chroot configuration
        sb.AppendLine("%post --interpreter=/bin/bash --log=/root/snapdragon-post.log");
        sb.AppendLine("echo scmi-cpufreq > /etc/modules-load.d/scmi-cpufreq.conf");
        sb.AppendLine($"chown -R {user}:{user} /home/{user}/snapdragon-setup 2>/dev/null || true");

        // Optional pre-configured Wi-Fi NetworkManager connection
        if (!string.IsNullOrWhiteSpace(config.WifiSsid))
        {
            var ssid = config.WifiSsid.Trim();
            var safeConnName = SanitizeIdentifier(ssid, "wifi");
            var uuid = Guid.NewGuid().ToString();
            sb.AppendLine($"cat > /etc/NetworkManager/system-connections/{safeConnName}.nmconnection <<'EOF'");
            sb.AppendLine("[connection]");
            sb.AppendLine($"id={ssid}");
            sb.AppendLine($"uuid={uuid}");
            sb.AppendLine("type=wifi");
            sb.AppendLine("autoconnect=true");
            sb.AppendLine();
            sb.AppendLine("[wifi]");
            sb.AppendLine("mode=infrastructure");
            sb.AppendLine($"ssid={ssid}");
            if (!string.IsNullOrEmpty(config.WifiPassword))
            {
                sb.AppendLine();
                sb.AppendLine("[wifi-security]");
                sb.AppendLine("key-mgmt=wpa-psk");
                sb.AppendLine($"psk={config.WifiPassword}");
            }
            sb.AppendLine();
            sb.AppendLine("[ipv4]");
            sb.AppendLine("method=auto");
            sb.AppendLine();
            sb.AppendLine("[ipv6]");
            sb.AppendLine("method=auto");
            sb.AppendLine("EOF");
            sb.AppendLine($"chmod 600 /etc/NetworkManager/system-connections/{safeConnName}.nmconnection");
        }

        // Write device metadata marker for post-install script
        sb.AppendLine("cat > /etc/snapdragon-fedora-profile.conf <<'EOF'");
        sb.AppendLine($"DEVICE_ID=\"{device.Id}\"");
        sb.AppendLine($"DEVICE_NAME=\"{EscapeDoubleQuotes(device.Vendor + " " + device.DisplayName)}\"");
        sb.AppendLine($"SOC_FAMILY=\"{device.SoCFamily}\"");
        sb.AppendLine($"FIRMWARE_TIER=\"{device.FirmwareTier}\"");
        sb.AppendLine($"EDITION=\"{config.Edition}\"");
        sb.AppendLine($"PREBAKED_OCI=\"{(useVivobookOci ? "yes" : "no")}\"");
        sb.AppendLine($"EC_MODE=\"{(setupOptions.EnableEcSuspend ? "yes" : "no")}\"");
        sb.AppendLine($"HOWDY_MODE=\"{(setupOptions.EnableHowdy ? "yes" : "no")}\"");
        sb.AppendLine($"WIFI_MODE=\"{(setupOptions.EnableWifiWatchdog ? "yes" : "no")}\"");
        sb.AppendLine("EOF");

        // On non-prebaked Tier 2 devices running Workstation, add a desktop reminder note
        if (!useVivobookOci && device.FirmwareTier == FirmwareTier.WindowsExtractRequired)
        {
            sb.AppendLine($"cat > /home/{user}/snapdragon-setup/FIRST-BOOT-README.txt <<'EOF'");
            sb.AppendLine($"Device: {device.Vendor} {device.DisplayName} ({device.SoC})");
            sb.AppendLine($"Run:    bash ~/snapdragon-setup/02-snapdragon-fedora-setup.sh");
            sb.AppendLine($"Verify: bash ~/snapdragon-setup/03-snapdragon-verify-hardware.sh");
            sb.AppendLine("EOF");
            sb.AppendLine($"chown {user}:{user} /home/{user}/snapdragon-setup/FIRST-BOOT-README.txt 2>/dev/null || true");
        }

        sb.AppendLine("%end");

        // Guarantee strict Unix LF line endings for Anaconda
        return sb.ToString().Replace("\r\n", "\n");
    }

    private static string SanitizeIdentifier(string input, string fallback)
    {
        var cleaned = new string((input ?? "").Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray()).ToLowerInvariant();
        return string.IsNullOrEmpty(cleaned) ? fallback : cleaned;
    }

    private static string SanitizeHostname(string input, string fallback)
    {
        var cleaned = new string((input ?? "").Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray()).ToLowerInvariant().Trim('-');
        return string.IsNullOrEmpty(cleaned) ? fallback : cleaned;
    }

    private static string EscapeDoubleQuotes(string input) =>
        input.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string EscapeSingleQuotes(string input) =>
        input.Replace("'", "'\"'\"'");
}
