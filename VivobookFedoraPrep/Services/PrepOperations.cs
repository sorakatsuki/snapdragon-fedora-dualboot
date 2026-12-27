using System.Diagnostics;
using System.IO;
using System.Text;
using VivobookFedoraPrep.Models;

namespace VivobookFedoraPrep.Services;

public static class PrepOperations
{
    public static int StageDriverStoreFirmware(string projectRoot, Action<string> log)
    {
        var backupDir = Path.Combine(projectRoot, "firmware-backup");
        Directory.CreateDirectory(backupDir);
        var scanned = SystemInspector.ScanFirmware(projectRoot);
        int copied = 0;

        foreach (var item in scanned)
        {
            if (item.InDriverStore && item.DriverStorePath != null)
            {
                var dest = Path.Combine(backupDir, item.FileName);
                File.Copy(item.DriverStorePath, dest, true);
                log($"Copied {item.FileName} <- {item.DriverStorePath}");
                copied++;
            }
            else
            {
                log($"Missing in DriverStore: {item.FileName} (use official ASUS BSP 1.367 for full offline set)");
            }
        }
        return copied;
    }

    public static string? FindFedoraMediaWriter()
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Fedora Media Writer", "mediawriter.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Fedora Media Writer", "mediawriter.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Fedora Media Writer", "mediawriter.exe")
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    public static async Task<bool> InstallOrLaunchMediaWriterAsync(Action<string> log)
    {
        var exe = FindFedoraMediaWriter();
        if (exe != null)
        {
            log($"Launching Fedora Media Writer: {exe}");
            Process.Start(new ProcessStartInfo { FileName = exe, UseShellExecute = true });
            return true;
        }

        log("Installing Fedora Media Writer via winget...");
        var psi = new ProcessStartInfo
        {
            FileName = "winget",
            Arguments = "install --id Fedora.FedoraMediaWriter --exact --accept-package-agreements --accept-source-agreements",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi);
        if (proc == null) return false;
        var outText = await proc.StandardOutput.ReadToEndAsync();
        var errText = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();

        if (!string.IsNullOrWhiteSpace(outText)) log(outText.Trim());
        if (!string.IsNullOrWhiteSpace(errText)) log(errText.Trim());

        exe = FindFedoraMediaWriter();
        if (exe != null)
        {
            log($"Launching Fedora Media Writer: {exe}");
            Process.Start(new ProcessStartInfo { FileName = exe, UseShellExecute = true });
            return true;
        }
        return proc.ExitCode == 0;
    }

    public static async Task<(bool Ok, string Message)> ShrinkCVolumeElevatedAsync(int shrinkGB, Action<string> log)
    {
        if (shrinkGB < AppConstants.MinFedoraGB)
            return (false, $"Minimum Fedora space is {AppConstants.MinFedoraGB} GB.");

        var script = $@"
$ErrorActionPreference = 'Stop'
$part = Get-Partition -DriveLetter C
$supported = Get-PartitionSupportedSize -DriveLetter C
$target = $part.Size - ([int64]{shrinkGB} * 1GB)
if ($target -lt $supported.SizeMin) {{
    $maxGB = [math]::Floor(($part.Size - $supported.SizeMin) / 1GB)
    throw ""Windows reports C: can only shrink by up to ~$maxGB GB right now (unmovable files).""
}}
Resize-Partition -DriveLetter C -Size $target
Write-Output ""Shrunk C: by {shrinkGB} GB successfully.""
";
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            UseShellExecute = true,
            Verb = SystemInspector.IsElevated() ? "" : "runas"
        };

        log($"Requesting elevated Resize-Partition on C: (-{shrinkGB} GB)...");
        try
        {
            using var proc = Process.Start(psi);
            if (proc == null) return (false, "Failed to start PowerShell.");
            await proc.WaitForExitAsync();
            return proc.ExitCode == 0
                ? (true, $"Shrunk C: by {shrinkGB} GB. Refresh System Audit to verify.")
                : (false, $"Shrink exited with code {proc.ExitCode}. Check UAC or unmovable files in Disk Management.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public static int ExportLinuxBundle(string projectRoot, string destDir, SetupOptions options, Action<string> log)
    {
        Directory.CreateDirectory(destDir);
        var scriptsDir = Path.Combine(projectRoot, "scripts");
        var utf8NoBom = new UTF8Encoding(false);
        int fileCount = 0;

        // Customized 02-fedora-silverblue-setup.sh (LF only)
        var setupSrc = Path.Combine(scriptsDir, "02-fedora-silverblue-setup.sh");
        var setupText = File.ReadAllText(setupSrc).Replace("\r\n", "\n");
        setupText = setupText.Replace("MODE=\"full\"", $"MODE=\"{(options.FullKernelBuild ? "full" : "stage1")}\"");
        setupText = setupText.Replace("EC_MODE=\"yes\"", $"EC_MODE=\"{(options.EnableEcSuspend ? "yes" : "no")}\"");
        setupText = setupText.Replace("HOWDY_MODE=\"yes\"", $"HOWDY_MODE=\"{(options.EnableHowdy ? "yes" : "no")}\"");
        setupText = setupText.Replace("WIFI_MODE=\"yes\"", $"WIFI_MODE=\"{(options.EnableWifiWatchdog ? "yes" : "no")}\"");
        File.WriteAllText(Path.Combine(destDir, "02-fedora-silverblue-setup.sh"), setupText, utf8NoBom);
        log($"Wrote customized 02-fedora-silverblue-setup.sh (LF, mode={(options.FullKernelBuild ? "full" : "stage1")}, ec={(options.EnableEcSuspend ? "yes" : "no")})");
        fileCount++;

        // 03-verify-hardware.sh (LF only)
        var verifySrc = Path.Combine(scriptsDir, "03-verify-hardware.sh");
        var verifyText = File.ReadAllText(verifySrc).Replace("\r\n", "\n");
        File.WriteAllText(Path.Combine(destDir, "03-verify-hardware.sh"), verifyText, utf8NoBom);
        fileCount++;

        // Cheat sheet
        var csSrc = Path.Combine(projectRoot, "MANUAL-STEPS-CHEATSHEET.md");
        if (File.Exists(csSrc))
        {
            File.Copy(csSrc, Path.Combine(destDir, "MANUAL-STEPS-CHEATSHEET.md"), true);
            fileCount++;
        }

        // firmware-backup/
        var fwSrc = Path.Combine(projectRoot, "firmware-backup");
        if (Directory.Exists(fwSrc))
        {
            var fwFiles = Directory.GetFiles(fwSrc);
            if (fwFiles.Length > 0)
            {
                var fwDest = Path.Combine(destDir, "firmware-backup");
                Directory.CreateDirectory(fwDest);
                foreach (var f in fwFiles)
                {
                    File.Copy(f, Path.Combine(fwDest, Path.GetFileName(f)), true);
                    fileCount++;
                }
                log($"Copied {fwFiles.Length} firmware backup files.");
            }
        }

        // Verified ASUS BSP .exe if present
        var bspSrc = Path.Combine(projectRoot, "bsp", AppConstants.BspFileName);
        if (File.Exists(bspSrc))
        {
            File.Copy(bspSrc, Path.Combine(destDir, AppConstants.BspFileName), true);
            log($"Copied {AppConstants.BspFileName}");
            fileCount++;
        }

        log($"Exported {fileCount} files to {destDir}");
        return fileCount;
    }

    public static void RelaunchAsAdmin()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;
        Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = true,
            Verb = "runas"
        });
    }
}
