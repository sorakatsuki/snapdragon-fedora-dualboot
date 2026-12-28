// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.IO;
using System.Text;
using SnapdragonFedoraPrep.Models;

namespace SnapdragonFedoraPrep.Services;

public static class WslIsoBuilder
{
    public static string ToWslPath(string windowsPath)
    {
        var full = Path.GetFullPath(windowsPath);
        if (full.Length >= 2 && full[1] == ':')
        {
            char drive = char.ToLowerInvariant(full[0]);
            var rest = full[2..].Replace('\\', '/');
            return $"/mnt/{drive}{rest}";
        }
        return full.Replace('\\', '/');
    }

    public static async Task<(bool Available, string Detail)> CheckWsl2Async()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "wsl.exe",
                Arguments = "--list --quiet",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.Unicode
            };
            using var proc = Process.Start(psi);
            if (proc == null) return (false, "wsl.exe could not be started.");
            var output = await proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();
            if (proc.ExitCode != 0) return (false, "WSL2 not configured. Run 'wsl --install' first.");

            var distros = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Replace("\0", "").Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .ToList();

            return distros.Count > 0
                ? (true, $"WSL2 ready ({string.Join(", ", distros)})")
                : (false, "No WSL2 distro installed. Run 'wsl --install -d Ubuntu'.");
        }
        catch (Exception ex)
        {
            return (false, $"WSL2 check failed: {ex.Message}");
        }
    }

    public static async Task<(bool Ok, string OutputIsoPath, string Message)> BuildAutoIsoAsync(
        string projectRoot,
        string baseIsoPath,
        string kickstartPath,
        string bundleDir,
        SnapdragonDeviceProfile device,
        SetupOptions setupOptions,
        bool prebakeVivobookOci,
        Action<string> log,
        CancellationToken ct)
    {
        var outIsoName = $"Fedora-45-{device.Id}-Auto.iso";
        var outIsoPath = Path.Combine(projectRoot, "iso", outIsoName);
        var scriptWin = Path.Combine(projectRoot, "scripts", "build-snapdragon-auto-iso-wsl.sh");
        var bspWin = Path.Combine(projectRoot, "bsp", AppConstants.BspFileName);

        var args = new StringBuilder();
        args.Append($"bash \"{ToWslPath(scriptWin)}\"");
        args.Append($" --base-iso \"{ToWslPath(baseIsoPath)}\"");
        args.Append($" --ks \"{ToWslPath(kickstartPath)}\"");
        args.Append($" --kargs \"{device.KernelArgs}\"");
        args.Append($" --bundle-dir \"{ToWslPath(bundleDir)}\"");
        args.Append($" --out-iso \"{ToWslPath(outIsoPath)}\"");

        if (prebakeVivobookOci && device.SupportsVivobookOci)
        {
            args.Append(" --prebake-vivobook");
            args.Append($" --ec {(setupOptions.EnableEcSuspend ? "yes" : "no")}");
            args.Append($" --howdy {(setupOptions.EnableHowdy ? "yes" : "no")}");
            args.Append($" --wifi {(setupOptions.EnableWifiWatchdog ? "yes" : "no")}");
            if (File.Exists(bspWin))
                args.Append($" --bsp-exe \"{ToWslPath(bspWin)}\"");
        }

        log($"Running in WSL2: wsl.exe {args}");

        var psi = new ProcessStartInfo
        {
            FileName = "wsl.exe",
            Arguments = args.ToString(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi);
        if (proc == null) return (false, outIsoPath, "Failed to launch wsl.exe.");

        using var reg = ct.Register(() =>
        {
            try { if (!proc.HasExited) proc.Kill(true); } catch { }
        });

        var stdoutTask = Task.Run(async () =>
        {
            while (await proc.StandardOutput.ReadLineAsync() is { } line)
                log(line);
        }, CancellationToken.None);

        var stderrTask = Task.Run(async () =>
        {
            while (await proc.StandardError.ReadLineAsync() is { } line)
                log($"[stderr] {line}");
        }, CancellationToken.None);

        await Task.WhenAll(stdoutTask, stderrTask, proc.WaitForExitAsync(CancellationToken.None));

        if (ct.IsCancellationRequested)
            return (false, outIsoPath, "WSL2 ISO build cancelled.");

        return proc.ExitCode == 0 && File.Exists(outIsoPath)
            ? (true, outIsoPath, $"Built auto-boot ISO: {outIsoPath}")
            : (false, outIsoPath, $"WSL2 ISO builder exited with code {proc.ExitCode}. Check Activity Log.");
    }
}
