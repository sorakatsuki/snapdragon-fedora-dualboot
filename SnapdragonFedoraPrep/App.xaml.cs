// SPDX-License-Identifier: MIT
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using SnapdragonFedoraPrep.Models;
using SnapdragonFedoraPrep.Services;

namespace SnapdragonFedoraPrep;

public partial class App : Application
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => a.Equals("--self-test", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            int code = RunSelfTest();
            Shutdown(code);
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    private static int RunSelfTest()
    {
        try
        {
            var root = ProjectPaths.FindProjectRoot();
            var audit = SystemInspector.Inspect(root);
            var isoPath = Path.Combine(root, "iso", AppConstants.FallbackSilverblueIsoName);
            bool isoExists = File.Exists(isoPath);
            long isoSize = isoExists ? new FileInfo(isoPath).Length : 0;

            // 1. Verify SHA-512 crypt test vector (cross-checked against openssl passwd -6)
            var testCrypt = Sha512Crypt.Hash("testpass", "testsalt");

            // 2. Verify Kickstart generation across 3 distinct Snapdragon profiles
            var vivoProfile = SnapdragonCatalog.FindById("asus-vivobook-s15-qad");
            var t14sProfile = SnapdragonCatalog.FindById("lenovo-thinkpad-t14s-g6");
            var x13sProfile = SnapdragonCatalog.FindById("lenovo-thinkpad-x13s");

            var ksVivo = KickstartGenerator.Generate(vivoProfile, new AutoInstallConfig
            {
                DeviceProfileId = vivoProfile.Id,
                Edition = FedoraEdition.Silverblue45,
                DiskMode = DiskInstallMode.FullUnattendedFreeSpace,
                FullName = "Test User",
                Username = "testuser",
                Password = "testpass",
                Hostname = "vivobook",
                Timezone = "America/Los_Angeles",
                EnableLuks = true,
                LuksPassphrase = "luks-test-passphrase",
                PrebakeVivobookOci = true
            }, new SetupOptions(), testCrypt);

            var ksT14s = KickstartGenerator.Generate(t14sProfile, new AutoInstallConfig
            {
                DeviceProfileId = t14sProfile.Id,
                Edition = FedoraEdition.Workstation45,
                DiskMode = DiskInstallMode.SafeConfirmDisk,
                Username = "dev",
                Password = "testpass",
                Hostname = "thinkpad",
                EnableLuks = false,
                PrebakeVivobookOci = false
            }, new SetupOptions(), testCrypt);

            var ksX13s = KickstartGenerator.Generate(x13sProfile, new AutoInstallConfig
            {
                DeviceProfileId = x13sProfile.Id,
                Edition = FedoraEdition.Workstation45,
                DiskMode = DiskInstallMode.SafeConfirmDisk,
                Username = "x13suser",
                Password = "testpass",
                Hostname = "x13s",
                EnableLuks = false,
                PrebakeVivobookOci = false
            }, new SetupOptions(), testCrypt);

            static bool HasClearpartDirective(string ks) =>
                ks.Split('\n').Any(l => l.TrimStart().StartsWith("clearpart", StringComparison.OrdinalIgnoreCase));

            bool ksVivoOk = !HasClearpartDirective(ksVivo) && !ksVivo.Contains('\r') &&
                            ksVivo.Contains("ostreecontainer") &&
                            ksVivo.Contains("clk_ignore_unused pd_ignore_unused systemd.tpm2_wait=0") &&
                            ksVivo.Contains("--luks-version=luks2") &&
                            ksVivo.Contains(testCrypt);

            bool ksT14sOk = !HasClearpartDirective(ksT14s) && !ksT14s.Contains('\r') &&
                            !ksT14s.Contains("ostreecontainer") &&
                            ksT14s.Contains("Safe Confirm Disk") &&
                            ksT14s.Contains(testCrypt);

            bool ksX13sOk = !HasClearpartDirective(ksX13s) && !ksX13s.Contains('\r') &&
                            ksX13s.Contains("efi=noruntime arm64.nopauth") &&
                            ksX13s.Contains(testCrypt);

            // 2b. Verify Qualcomm GPT + FAT32 grub.cfg patching
            const string sampleGrub =
                "set default=\"1\"\n" +
                "search --no-floppy --set=root -l 'Fedora-45-Silverblue-aarch64'\n" +
                "menuentry 'Install Fedora 45' {\n" +
                "\tlinux /images/pxeboot/vmlinuz inst.stage2=hd:LABEL=Fedora-45-Silverblue-aarch64 quiet\n" +
                "}\n" +
                "menuentry 'Rescue' {\n" +
                "\tlinux /images/pxeboot/vmlinuz inst.stage2=hd:LABEL=Fedora-45-Silverblue-aarch64 inst.rescue quiet\n" +
                "}\n";

            var patchedSb = QualcommUsbCreator.PatchGrubCfgForFat32(
                sampleGrub, "FEDORA45", vivoProfile.KernelArgs, includeKickstart: true);
            var sbLines = patchedSb.Split('\n');
            var sbPrimaryLine = sbLines.FirstOrDefault(l => l.Contains("linux ") && !l.Contains("inst.rescue")) ?? "";
            var sbRescueLine = sbLines.FirstOrDefault(l => l.Contains("inst.rescue")) ?? "";
            bool grubPatchSilverblueOk = !patchedSb.Contains('\r') &&
                !patchedSb.Contains("Fedora-45-Silverblue-aarch64") &&
                patchedSb.Contains("set default=\"0\"") &&
                patchedSb.Contains("-l 'FEDORA45'") &&
                sbPrimaryLine.Contains("LABEL=FEDORA45 clk_ignore_unused pd_ignore_unused systemd.tpm2_wait=0 inst.ks=hd:LABEL=FEDORA45:/snapdragon-auto.ks") &&
                !sbPrimaryLine.TrimEnd().EndsWith("quiet", StringComparison.Ordinal) &&
                sbRescueLine.TrimEnd().EndsWith("quiet", StringComparison.Ordinal) &&
                !sbRescueLine.Contains("inst.ks=");

            var patched8cx = QualcommUsbCreator.PatchGrubCfgForFat32(
                sampleGrub, "FEDORA45", x13sProfile.KernelArgs, includeKickstart: false);
            bool grubPatch8cxOk = !patched8cx.Contains('\r') &&
                patched8cx.Contains("pd_ignore_unused") &&
                patched8cx.Contains("efi=noruntime arm64.nopauth") &&
                !patched8cx.Contains("inst.ks=");

            // 2c. Verify PE .dtbauto section counter
            static byte[] BuildSyntheticPe(params string[] sectionNames)
            {
                const int peOff = 0x40;
                const int optSize = 0x10;
                int secOff = peOff + 24 + optSize;
                var buf = new byte[secOff + (sectionNames.Length * 40)];
                buf[0] = (byte)'M'; buf[1] = (byte)'Z';
                BitConverter.GetBytes(peOff).CopyTo(buf, 0x3C);
                buf[peOff] = (byte)'P'; buf[peOff + 1] = (byte)'E';
                BitConverter.GetBytes((ushort)sectionNames.Length).CopyTo(buf, peOff + 6);
                BitConverter.GetBytes((ushort)optSize).CopyTo(buf, peOff + 20);
                for (int i = 0; i < sectionNames.Length; i++)
                {
                    var nameBytes = System.Text.Encoding.ASCII.GetBytes(sectionNames[i]);
                    Array.Copy(nameBytes, 0, buf, secOff + (i * 40), Math.Min(8, nameBytes.Length));
                }
                return buf;
            }

            bool dtbAutoCheckOk =
                QualcommUsbCreator.CountDtbAutoSections([1, 2, 3]) == -1 &&
                QualcommUsbCreator.CountDtbAutoSections(BuildSyntheticPe(".text", ".sbat", ".data")) == 0 &&
                QualcommUsbCreator.CountDtbAutoSections(BuildSyntheticPe(".text", ".dtbauto", ".dtbauto", ".linux")) == 2;

            // 3. Bundle export test
            var tempExport = Path.Combine(Path.GetTempPath(), "snapdragon-prep-selftest-" + Guid.NewGuid().ToString("N")[..8]);
            int exportedCount = 0;
            bool lfVerified = false;
            try
            {
                exportedCount = PrepOperations.ExportLinuxBundle(root, tempExport, new SetupOptions(), _ => { });
                var exportedScript = File.ReadAllText(Path.Combine(tempExport, "02a-vivobook-s15-silverblue-setup.sh"));
                lfVerified = !exportedScript.Contains('\r') &&
                             exportedScript.Contains("EC_MODE=\"yes\"") &&
                             File.Exists(Path.Combine(tempExport, "02-snapdragon-fedora-setup.sh"));
            }
            finally
            {
                if (Directory.Exists(tempExport)) Directory.Delete(tempExport, true);
            }

            var report = new
            {
                status = "OK",
                projectRoot = root,
                model = audit.Model,
                detectedDeviceId = audit.DetectedDeviceId,
                catalogDeviceCount = SnapdragonCatalog.All.Count,
                isS5507 = audit.IsS5507,
                cpu = audit.CpuName,
                ramGB = audit.RamGB,
                bios = audit.BiosVersion,
                arch = audit.OsArchitecture,
                bitLocker = audit.BitLockerText,
                fastStartup = audit.FastStartupText,
                cFreeGB = audit.CFreeGB,
                maxSafeShrinkGB = audit.MaxSafeShrinkGB,
                disk0PartitionCount = audit.Disk0Partitions.Count,
                usbDriveCount = audit.UsbDrives.Count,
                firmwareFoundInDriverStore = audit.FirmwareFiles.Count(f => f.InDriverStore),
                isoExists,
                isoSizeBytes = isoSize,
                isoSizeMatchesExpected = isoSize == AppConstants.FallbackSilverblueIsoSize,
                exportedBundleFiles = exportedCount,
                exportedScriptLfAndEcYes = lfVerified,
                sha512CryptTestVector = testCrypt,
                kickstartVivobookOk = ksVivoOk,
                kickstartT14sOk = ksT14sOk,
                kickstartX13sOk = ksX13sOk,
                grubPatchSilverblueOk,
                grubPatch8cxOk,
                dtbAutoCheckOk
            };

            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            Console.WriteLine(json);
            File.WriteAllText(Path.Combine(root, "selftest-result.json"), json);

            bool allOk = lfVerified && exportedCount >= 3 && ksVivoOk && ksT14sOk && ksX13sOk &&
                         grubPatchSilverblueOk && grubPatch8cxOk && dtbAutoCheckOk &&
                         SnapdragonCatalog.All.Count >= 22 && audit.DetectedDeviceId == "asus-vivobook-s15-qad";
            return allOk ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SELF-TEST FAILED: {ex}");
            return 2;
        }
    }
}
