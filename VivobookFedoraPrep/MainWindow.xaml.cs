using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using VivobookFedoraPrep.Models;
using VivobookFedoraPrep.Services;

namespace VivobookFedoraPrep;

public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly string _projectRoot;
    private SystemAuditResult _audit = new();
    private IsoMetadata _isoMeta = new();
    private CancellationTokenSource? _isoCts;

    public MainWindow()
    {
        InitializeComponent();
        _projectRoot = ProjectPaths.FindProjectRoot();
        Loaded += MainWindow_Loaded;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Enable Windows 11 native dark title bar
        var hwnd = new WindowInteropHelper(this).Handle;
        int dark = 1;
        _ = DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        BoxGrub.Text = AppConstants.GrubKargs;
        BoxSetup.Text = AppConstants.SetupCmd;
        BoxVerify.Text = AppConstants.VerifyCmd;
        BoxHowdy.Text = AppConstants.HowdyCmd;

        Log($"Project root: {_projectRoot}");
        await RefreshAuditAsync();
        await RefreshIsoMetadataAsync();
        RefreshBspStatus();
    }

    private void Log(string msg)
    {
        Dispatcher.Invoke(() =>
        {
            TxtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}\n");
            TxtLog.ScrollToEnd();
        });
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PanelAudit == null) return;
        if (sender is RadioButton rb && rb.Tag is string tag)
        {
            PanelAudit.Visibility = tag == "0" ? Visibility.Visible : Visibility.Collapsed;
            PanelStorage.Visibility = tag == "1" ? Visibility.Visible : Visibility.Collapsed;
            PanelIso.Visibility = tag == "2" ? Visibility.Visible : Visibility.Collapsed;
            PanelBundle.Visibility = tag == "3" ? Visibility.Visible : Visibility.Collapsed;
            PanelChecklist.Visibility = tag == "4" ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private async Task RefreshAuditAsync()
    {
        Log("Running read-only system & hardware audit...");
        _audit = await Task.Run(() => SystemInspector.Inspect(_projectRoot));

        TxtModel.Text = $"{_audit.Manufacturer} {_audit.Model}" + (_audit.IsS5507 ? "  [Verified S5507]" : "  [Different Model]");
        TxtCpu.Text = $"CPU: {_audit.CpuName} ({_audit.CpuCores} cores, {_audit.OsArchitecture})";
        TxtRamBios.Text = $"RAM: {_audit.RamGB:F1} GB  •  BIOS: {_audit.BiosVersion}";

        TxtBitLocker.Text = $"BitLocker (C:): {_audit.BitLockerText}";
        TxtBitLocker.Foreground = GetStatusBrush(_audit.BitLockerOk);

        TxtFastStartup.Text = $"Fast Startup: {_audit.FastStartupText}";
        TxtFastStartup.Foreground = GetStatusBrush(_audit.FastStartupOk);

        TxtSecureBoot.Text = $"Secure Boot: {_audit.SecureBootText}";
        TxtSecureBoot.Foreground = _audit.SecureBootEnabled == false
            ? (Brush)FindResource("SuccessBrush")
            : (Brush)FindResource("WarnBrush");

        SidebarAdminText.Text = _audit.IsAdmin ? "Mode: Administrator" : "Mode: Standard User";
        BtnElevate.Visibility = _audit.IsAdmin ? Visibility.Collapsed : Visibility.Visible;

        TxtCSummary.Text = $"C: Volume: {_audit.CTotalGB:F1} GB total  •  {_audit.CFreeGB:F1} GB free  •  Max safe shrink: {_audit.MaxSafeShrinkGB} GB";
        PartitionsList.ItemsSource = _audit.Disk0Partitions;

        var notable = _audit.Disk0Partitions.Where(p => p.IsNotableExisting).ToList();
        if (notable.Count > 0)
        {
            ExistingLinuxBanner.Visibility = Visibility.Visible;
            var sumGB = notable.Sum(p => p.SizeGB);
            TxtExistingLinuxNotice.Text = $"Detected {notable.Count} existing non-Windows partition(s) (~{sumGB:F1} GB total) after C:. You can inspect/reuse them during Anaconda installation or shrink C: separately.";
        }
        else
        {
            ExistingLinuxBanner.Visibility = Visibility.Collapsed;
        }

        UsbList.ItemsSource = _audit.UsbDrives;
        TxtNoUsb.Visibility = _audit.UsbDrives.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // Update variable storage slider bounds
        int maxSlider = Math.Max(AppConstants.MinFedoraGB, _audit.MaxSafeShrinkGB);
        SliderFedoraGB.Minimum = AppConstants.MinFedoraGB;
        SliderFedoraGB.Maximum = maxSlider;
        int defaultVal = Math.Clamp(150, AppConstants.MinFedoraGB, maxSlider);
        SliderFedoraGB.Value = defaultVal;
        TxtMaxSafeLabel.Text = $"Max safe shrink: {_audit.MaxSafeShrinkGB} GB (keeps {AppConstants.WindowsReserveGB} GB Windows reserve)";
        UpdateShrinkPreview();

        FirmwareList.ItemsSource = _audit.FirmwareFiles;
        Log($"Audit complete: {_audit.Model}, C: free {_audit.CFreeGB:F1} GB, {_audit.UsbDrives.Count} USB drive(s).");
    }

    private Brush GetStatusBrush(bool ok) =>
        (Brush)FindResource(ok ? "SuccessBrush" : "WarnBrush");

    private void SliderFedoraGB_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtSizeBadge == null) return;
        UpdateShrinkPreview();
    }

    private void UpdateShrinkPreview()
    {
        if (TxtSizeBadge == null || TxtShrinkPreview == null || BtnShrinkC == null || SliderFedoraGB == null) return;
        int gb = (int)Math.Round(SliderFedoraGB.Value);
        string tag = gb >= AppConstants.RecommendedFedoraGB ? "Recommended (Full Kernel Build)" : "Minimum (Stage 1 / External RPMs)";
        TxtSizeBadge.Text = $"{gb} GB — {tag}";
        double targetC = Math.Max(0, _audit.CTotalGB - gb);
        TxtShrinkPreview.Text = $"Resize-Partition -DriveLetter C -Size ({targetC:F1} GB)   # frees {gb} GB unallocated";
        BtnShrinkC.IsEnabled = _audit.MaxSafeShrinkGB >= AppConstants.MinFedoraGB;
    }

    private async Task RefreshIsoMetadataAsync()
    {
        _isoMeta = await DownloadService.FetchFedora45MetadataAsync();
        TxtIsoFile.Text = $"{_isoMeta.FileName}  ({_isoMeta.SizeBytes / (1024.0 * 1024.0 * 1024.0):F2} GB)" +
                          (_isoMeta.FromLiveFeed ? "  •  Live Fedora feed" : "  •  Verified pinned metadata");
        TxtIsoMeta.Text = $"SHA-256: {_isoMeta.Sha256}";
        UpdateLocalIsoStatus();
    }

    private string GetIsoPath() => Path.Combine(_projectRoot, "iso", _isoMeta.FileName);

    private void UpdateLocalIsoStatus()
    {
        var path = GetIsoPath();
        if (!File.Exists(path))
        {
            TxtIsoStatus.Text = "Status: Not downloaded yet.";
            TxtIsoStatus.Foreground = (Brush)FindResource("TextSecondary");
            ProgIso.Value = 0;
            return;
        }

        long len = new FileInfo(path).Length;
        if (len == _isoMeta.SizeBytes)
        {
            TxtIsoStatus.Text = $"Status: Downloaded ({len / (1024.0 * 1024.0 * 1024.0):F2} GB). Click 'Verify SHA-256' to confirm integrity.";
            TxtIsoStatus.Foreground = (Brush)FindResource("AccentBrush");
            ProgIso.Value = 100;
        }
        else
        {
            double pct = _isoMeta.SizeBytes > 0 ? len * 100.0 / _isoMeta.SizeBytes : 0;
            TxtIsoStatus.Text = $"Status: Partial download ({len / (1024.0 * 1024.0):F0} MB / {_isoMeta.SizeBytes / (1024.0 * 1024.0):F0} MB — {pct:F1}%). Click Download to resume.";
            TxtIsoStatus.Foreground = (Brush)FindResource("WarnBrush");
            ProgIso.Value = pct;
        }
    }

    private void RefreshBspStatus()
    {
        var bspPath = Path.Combine(_projectRoot, "bsp", AppConstants.BspFileName);
        if (File.Exists(bspPath))
        {
            var mb = new FileInfo(bspPath).Length / (1024.0 * 1024.0);
            TxtBspStatus.Text = $"ASUS BSP 1.367: Present ({mb:F1} MB) in bsp\\{AppConstants.BspFileName}";
            TxtBspStatus.Foreground = (Brush)FindResource("SuccessBrush");
            ProgBsp.Value = 100;
        }
        else
        {
            TxtBspStatus.Text = "ASUS BSP 1.367 (~170 MB): Not downloaded (optional for 100% offline firmware + ASUS boot logo).";
            TxtBspStatus.Foreground = (Brush)FindResource("TextSecondary");
            ProgBsp.Value = 0;
        }
    }

    private SetupOptions CurrentOptions() => new()
    {
        FedoraSizeGB = (int)Math.Round(SliderFedoraGB.Value),
        FullKernelBuild = RbFullBuild.IsChecked == true,
        EnableEcSuspend = ChkEc.IsChecked == true,
        EnableHowdy = ChkHowdy.IsChecked == true,
        EnableWifiWatchdog = ChkWifi.IsChecked == true
    };

    private async void BtnRefreshAudit_Click(object sender, RoutedEventArgs e) => await RefreshAuditAsync();

    private void BtnElevate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            PrepOperations.RelaunchAsAdmin();
            Close();
        }
        catch (Exception ex)
        {
            Log($"Elevation cancelled/failed: {ex.Message}");
        }
    }

    private void BtnOpenProject_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo { FileName = _projectRoot, UseShellExecute = true });

    private void BtnCredits_Click(object sender, RoutedEventArgs e)
    {
        var creditsPath = Path.Combine(_projectRoot, "CREDITS.md");
        var dialog = new Window
        {
            Title = "Credits & Sources",
            Width = 600,
            Height = 470,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (Brush)FindResource("BgCanvas"),
            Foreground = (Brush)FindResource("TextPrimary"),
            FontFamily = FontFamily,
            ResizeMode = ResizeMode.NoResize
        };
        dialog.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(dialog).Handle;
            int dark = 1;
            _ = DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        };

        var root = new DockPanel { Margin = new Thickness(20) };
        var btnBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        DockPanel.SetDock(btnBar, Dock.Bottom);

        if (File.Exists(creditsPath))
        {
            var openBtn = new Button
            {
                Content = "Open CREDITS.md",
                Style = (Style)FindResource("SecondaryButton"),
                Margin = new Thickness(0, 0, 8, 0)
            };
            openBtn.Click += (_, _) => Process.Start(new ProcessStartInfo { FileName = creditsPath, UseShellExecute = true });
            btnBar.Children.Add(openBtn);
        }

        var closeBtn = new Button
        {
            Content = "Close",
            Style = (Style)FindResource("AccentButton")
        };
        closeBtn.Click += (_, _) => dialog.Close();
        btnBar.Children.Add(closeBtn);
        root.Children.Add(btnBar);

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(header, Dock.Top);
        header.Children.Add(new TextBlock
        {
            Text = "Credits & Upstream Sources",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold
        });
        header.Children.Add(new TextBlock
        {
            Text = "Unofficial community tool — no proprietary firmware or ISOs redistributed.",
            FontSize = 12,
            Foreground = (Brush)FindResource("TextMuted"),
            Margin = new Thickness(0, 2, 0, 0)
        });
        root.Children.Add(header);

        var bodyText =
            "Primary Inspiration & Linux Backend\n" +
            "• BurninChrome/vivobook-s15-fedora\n" +
            "  https://github.com/BurninChrome/vivobook-s15-fedora\n" +
            "  (Silverblue 45 bootc image, DT overlays, kernel-vivobook patches, EC/s2idle, Howdy, Wi-Fi watchdog, selftest.sh)\n\n" +
            "Fedora Project & ARM/WoA Tooling\n" +
            "• Snapdragon WoA Laptop Install Guide (Hans de Goede & contributors)\n" +
            "  https://fedoraproject.org/wiki/Snapdragon_WoA_Laptop_Install\n" +
            "• Fedora Media Writer (FedoraQt)\n" +
            "  https://github.com/FedoraQt/MediaWriter\n\n" +
            "Upstream Snapdragon X Elite & Vivobook S 15 Contributors\n" +
            "• bingo1991 (audio bring-up, DTB-in-UKI, UCM base)\n" +
            "• HurlyDesousa / Grokbot (CCI camera GDSC fix)\n" +
            "• Ramshouriesh R (HM1092 IR camera driver)\n" +
            "• Anvesh Jain P (Qualcomm qcom-hamoa-ec extensions)\n" +
            "• Alexandru Marc Serdeliuc (hid-asus-ec basis)\n" +
            "• Icecream95 (HID-BPF keyboard), Jens Glathe (PS883x / DT)\n" +
            "• Nicolas Derumigny (EC research), Aleksandrs Vinarskis (ACPI/AeoB)\n" +
            "• Elliot Huang (DMIC routing), boltgolt & starfish (Howdy)\n\n" +
            "Windows 11 GUI\n" +
            "• Microsoft .NET 9 WPF (win-arm64), Fluent Design System, Win32 DWM";

        var box = new TextBox
        {
            Text = bodyText,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = (Brush)FindResource("BgCard"),
            Foreground = (Brush)FindResource("TextSecondary"),
            BorderBrush = (Brush)FindResource("BorderSubtle"),
            Padding = new Thickness(12),
            FontSize = 12.5
        };
        root.Children.Add(box);

        dialog.Content = root;
        dialog.ShowDialog();
    }

    private void BtnDiskMgmt_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo { FileName = "diskmgmt.msc", UseShellExecute = true });

    private async void BtnShrinkC_Click(object sender, RoutedEventArgs e)
    {
        int gb = (int)Math.Round(SliderFedoraGB.Value);
        var confirm = MessageBox.Show(
            $"Shrink Windows C: volume by {gb} GB to create unallocated space for Fedora Silverblue 45?\n\n" +
            $"Current C: Free: {_audit.CFreeGB:F1} GB\n" +
            $"Remaining C: Free after shrink: ~{_audit.CFreeGB - gb:F1} GB\n\n" +
            "Windows EFI, Recovery, and MYASUS partitions will NOT be modified.\n" +
            "This will prompt for Administrator (UAC) elevation.",
            "Confirm Guarded Partition Shrink",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes) return;

        BtnShrinkC.IsEnabled = false;
        try
        {
            var (ok, msg) = await PrepOperations.ShrinkCVolumeElevatedAsync(gb, Log);
            Log(msg);
            MessageBox.Show(msg, ok ? "Shrink Complete" : "Shrink Notice", MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
            await RefreshAuditAsync();
        }
        finally
        {
            BtnShrinkC.IsEnabled = true;
        }
    }

    private async void BtnDownloadIso_Click(object sender, RoutedEventArgs e)
    {
        _isoCts = new CancellationTokenSource();
        BtnDownloadIso.IsEnabled = false;
        BtnVerifyIso.IsEnabled = false;
        BtnCancelIso.IsEnabled = true;

        var dest = GetIsoPath();
        Log($"Downloading Fedora Silverblue 45 ISO -> {dest}");
        try
        {
            var progress = new Progress<DownloadProgress>(p =>
            {
                double pct = p.TotalBytes > 0 ? p.BytesReceived * 100.0 / p.TotalBytes : 0;
                ProgIso.Value = pct;
                TxtIsoStatus.Text = $"Downloading... {pct:F1}%";
                TxtIsoStatus.Foreground = (Brush)FindResource("AccentBrush");
                TxtIsoProgressDetail.Text = $"{p.BytesReceived / (1024.0 * 1024.0):F0} MB / {p.TotalBytes / (1024.0 * 1024.0):F0} MB  ({p.SpeedMBps:F1} MB/s)";
            });

            await DownloadService.DownloadWithResumeAsync(_isoMeta.Url, dest, _isoMeta.SizeBytes, progress, _isoCts.Token);
            Log("ISO download finished; verifying SHA-256...");
            await VerifyIsoCoreAsync(_isoCts.Token);
        }
        catch (OperationCanceledException)
        {
            Log("ISO download paused/cancelled. Partial file preserved for resume.");
            UpdateLocalIsoStatus();
        }
        catch (Exception ex)
        {
            Log($"ISO download error: {ex.Message}");
            TxtIsoStatus.Text = $"Download error: {ex.Message}";
            TxtIsoStatus.Foreground = (Brush)FindResource("DangerBrush");
        }
        finally
        {
            BtnDownloadIso.IsEnabled = true;
            BtnVerifyIso.IsEnabled = true;
            BtnCancelIso.IsEnabled = false;
            _isoCts.Dispose();
            _isoCts = null;
        }
    }

    private void BtnCancelIso_Click(object sender, RoutedEventArgs e) => _isoCts?.Cancel();

    private async void BtnVerifyIso_Click(object sender, RoutedEventArgs e)
    {
        BtnVerifyIso.IsEnabled = false;
        BtnDownloadIso.IsEnabled = false;
        try
        {
            await VerifyIsoCoreAsync(CancellationToken.None);
        }
        finally
        {
            BtnVerifyIso.IsEnabled = true;
            BtnDownloadIso.IsEnabled = true;
        }
    }

    private async Task VerifyIsoCoreAsync(CancellationToken ct)
    {
        var path = GetIsoPath();
        if (!File.Exists(path))
        {
            TxtIsoStatus.Text = "ISO file not found. Click Download first.";
            TxtIsoStatus.Foreground = (Brush)FindResource("WarnBrush");
            return;
        }

        TxtIsoStatus.Text = "Computing SHA-256 checksum...";
        TxtIsoStatus.Foreground = (Brush)FindResource("AccentBrush");
        var progress = new Progress<double>(pct =>
        {
            ProgIso.Value = pct;
            TxtIsoProgressDetail.Text = $"Hashing ISO... {pct:F0}%";
        });

        var actual = await DownloadService.ComputeSha256Async(path, progress, ct);
        if (actual.Equals(_isoMeta.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            TxtIsoStatus.Text = "VERIFIED: Official Fedora Silverblue 45 SHA-256 matches!";
            TxtIsoStatus.Foreground = (Brush)FindResource("SuccessBrush");
            TxtIsoProgressDetail.Text = $"Verified SHA-256: {actual}";
            Log($"ISO SHA-256 VERIFIED: {actual}");
        }
        else
        {
            TxtIsoStatus.Text = "CHECKSUM MISMATCH — file may be incomplete or corrupted!";
            TxtIsoStatus.Foreground = (Brush)FindResource("DangerBrush");
            TxtIsoProgressDetail.Text = $"Got: {actual}";
            Log($"ISO SHA-256 MISMATCH: expected {_isoMeta.Sha256}, got {actual}");
        }
    }

    private void BtnOpenIsoFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = Path.Combine(_projectRoot, "iso");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }

    private async void BtnMediaWriter_Click(object sender, RoutedEventArgs e)
    {
        BtnMediaWriter.IsEnabled = false;
        try
        {
            bool ok = await PrepOperations.InstallOrLaunchMediaWriterAsync(Log);
            if (!ok)
                MessageBox.Show("Could not automatically launch Fedora Media Writer. Check the Activity Log.", "Fedora Media Writer", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            BtnMediaWriter.IsEnabled = true;
        }
    }

    private void BtnStageDriverStore_Click(object sender, RoutedEventArgs e)
    {
        int copied = PrepOperations.StageDriverStoreFirmware(_projectRoot, Log);
        FirmwareList.ItemsSource = SystemInspector.ScanFirmware(_projectRoot);
        MessageBox.Show($"Staged {copied} / {AppConstants.RequiredFirmwareFiles.Length} firmware files from Windows DriverStore into firmware-backup\\.\n\nNote: For all 6 files + ASUS boot logo offline, you can also download the official ASUS BSP 1.367 package.",
            "DriverStore Firmware Staged", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void BtnDownloadBsp_Click(object sender, RoutedEventArgs e)
    {
        BtnDownloadBsp.IsEnabled = false;
        var dest = Path.Combine(_projectRoot, "bsp", AppConstants.BspFileName);
        Log($"Downloading official ASUS BSP 1.367 -> {dest}");
        try
        {
            var progress = new Progress<DownloadProgress>(p =>
            {
                double pct = p.TotalBytes > 0 ? p.BytesReceived * 100.0 / p.TotalBytes : 0;
                ProgBsp.Value = pct;
                TxtBspStatus.Text = $"Downloading ASUS BSP 1.367... {pct:F1}% ({p.SpeedMBps:F1} MB/s)";
            });

            await DownloadService.DownloadWithResumeAsync(AppConstants.BspUrl, dest, 0, progress, CancellationToken.None);
            TxtBspStatus.Text = "Verifying ASUS BSP SHA-256...";
            var hash = await DownloadService.ComputeSha256Async(dest, null, CancellationToken.None);
            if (hash.Equals(AppConstants.BspSha256, StringComparison.OrdinalIgnoreCase))
            {
                Log($"ASUS BSP 1.367 VERIFIED: {hash}");
                RefreshBspStatus();
            }
            else
            {
                TxtBspStatus.Text = "ASUS BSP SHA-256 mismatch!";
                TxtBspStatus.Foreground = (Brush)FindResource("DangerBrush");
                Log($"ASUS BSP mismatch: expected {AppConstants.BspSha256}, got {hash}");
            }
        }
        catch (Exception ex)
        {
            Log($"ASUS BSP download error: {ex.Message}");
            TxtBspStatus.Text = $"Download error: {ex.Message}";
            TxtBspStatus.Foreground = (Brush)FindResource("DangerBrush");
        }
        finally
        {
            BtnDownloadBsp.IsEnabled = true;
        }
    }

    private void BtnExportBundle_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose Destination Folder (or FAT32 USB Drive) for Linux Setup Bundle"
        };
        if (dialog.ShowDialog() != true) return;

        var target = Path.Combine(dialog.FolderName, "vivobook-fedora-bundle");
        var opts = CurrentOptions();
        int count = PrepOperations.ExportLinuxBundle(_projectRoot, target, opts, Log);
        MessageBox.Show($"Exported {count} file(s) to:\n{target}\n\nSettings baked into 02-fedora-silverblue-setup.sh:\n• Mode: {(opts.FullKernelBuild ? "full (kernel-vivobook)" : "stage1-fast")}\n• EC + s2idle: {(opts.EnableEcSuspend ? "yes" : "no")}\n• Howdy IR: {(opts.EnableHowdy ? "yes" : "no")}\n• Wi-Fi Watchdog: {(opts.EnableWifiWatchdog ? "yes" : "no")}",
            "Bundle Exported", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void CopyTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string tag) return;
        string text = tag switch
        {
            "grub" => BoxGrub.Text,
            "setup" => BoxSetup.Text,
            "verify" => BoxVerify.Text,
            "howdy" => BoxHowdy.Text,
            _ => ""
        };
        if (!string.IsNullOrEmpty(text))
        {
            Clipboard.SetText(text);
            Log($"Copied to clipboard: {text}");
        }
    }
}
