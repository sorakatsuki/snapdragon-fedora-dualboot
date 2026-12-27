using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using VivobookFedoraPrep.Models;
using VivobookFedoraPrep.Services;

namespace VivobookFedoraPrep;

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
            var isoPath = Path.Combine(root, "iso", AppConstants.FallbackIsoName);
            bool isoExists = File.Exists(isoPath);
            long isoSize = isoExists ? new FileInfo(isoPath).Length : 0;

            var tempExport = Path.Combine(Path.GetTempPath(), "vivobook-prep-selftest-" + Guid.NewGuid().ToString("N")[..8]);
            int exportedCount = 0;
            bool lfVerified = false;
            try
            {
                exportedCount = PrepOperations.ExportLinuxBundle(root, tempExport, new SetupOptions(), _ => { });
                var exportedScript = File.ReadAllText(Path.Combine(tempExport, "02-fedora-silverblue-setup.sh"));
                lfVerified = !exportedScript.Contains('\r') && exportedScript.Contains("EC_MODE=\"yes\"");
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
                isoSizeMatchesExpected = isoSize == AppConstants.FallbackIsoSize,
                exportedBundleFiles = exportedCount,
                exportedScriptLfAndEcYes = lfVerified
            };

            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            Console.WriteLine(json);
            var logPath = Path.Combine(root, "selftest-result.json");
            File.WriteAllText(logPath, json);
            return lfVerified && exportedCount >= 2 ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SELF-TEST FAILED: {ex}");
            return 2;
        }
    }
}
