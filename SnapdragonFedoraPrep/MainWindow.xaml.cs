using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using SnapdragonFedoraPrep.Models;
using SnapdragonFedoraPrep.Services;

namespace SnapdragonFedoraPrep;

public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly string _projectRoot;
    private SystemAuditResult _audit = new();
    private IsoMetadata _isoMeta = new();
    private SnapdragonDeviceProfile _selectedDevice = SnapdragonCatalog.All[0];
    private CancellationTokenSource? _isoCts;
    private CancellationTokenSource? _autoIsoCts;
    private bool _isLoaded;

    public MainWindow()
    {
        InitializeComponent();
        _projectRoot = ProjectPaths.FindProjectRoot();
        CmbDevice.ItemsSource = SnapdragonCatalog.All;
        Loaded += MainWindow_Loaded;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        int dark = 1;
        _ = DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _isLoaded = true;
        BoxSetup.Text = AppConstants.SetupCmd;
        BoxVerify.Text = AppConstants.VerifyCmd;
        BoxHowdy.Text = AppConstants.HowdyCmd;

        Log($"Project root: {_projectRoot}");
        await RefreshAuditAsync();
        await RefreshIsoMetadataAsync();
        RefreshBspStatus();

        var (wslOk, wslDetail) = await WslIsoBuilder.CheckWsl2Async();
        TxtWslStatus.Text = wslDetail;
        TxtWslStatus.Foreground = GetStatusBrush(wslOk);
        Log(wslDetail);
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
            PanelAutoConfig.Visibility = tag == "2" ? Visibility.Visible : Visibility.Collapsed;
            PanelIso.Visibility = tag == "3" ? Visibility.Visible : Visibility.Collapsed;
            PanelBundle.Visibility = tag == "4" ? Visibility.Visible : Visibility.Collapsed;
            PanelChecklist.Visibility = tag == "5" ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private async Task RefreshAuditAsync()
    {
        Log("Running read-only system & hardware audit...");
        _audit = await Task.Run(() => SystemInspector.Inspect(_projectRoot));

        TxtModel.Text = $"{_audit.Manufacturer} {_audit.Model}";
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
            TxtExistingLinuxNotice.Text = $"Detected {notable.Count} existing non-Windows partition(s) (~{sumGB:F1} GB total) after C:. You can inspect/reuse them during installation or shrink C: separately.";
        }
        else
        {
            ExistingLinuxBanner.Visibility = Visibility.Collapsed;
        }

        UsbList.ItemsSource = _audit.UsbDrives;
        TxtNoUsb.Visibility = _audit.UsbDrives.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CmbUsbTarget.ItemsSource = _audit.UsbDrives;
        if (_audit.UsbDrives.Count > 0 && CmbUsbTarget.SelectedItem == null)
            CmbUsbTarget.SelectedIndex = 0;

        // Auto-select detected Snapdragon profile
        var detected = SnapdragonCatalog.FindById(_audit.DetectedDeviceId);
        CmbDevice.SelectedItem = detected;
        TxtDetectedTag.Text = detected.Id != "generic-snapdragon"
            ? $"Auto-detected: {detected.Vendor} {detected.DisplayName}"
            : "Manual selection recommended";
        ApplySelectedDevice(detected);

        int maxSlider = Math.Max(AppConstants.MinFedoraGB, _audit.MaxSafeShrinkGB);
        SliderFedoraGB.Minimum = AppConstants.MinFedoraGB;
        SliderFedoraGB.Maximum = maxSlider;
        SliderFedoraGB.Value = Math.Clamp(150, AppConstants.MinFedoraGB, maxSlider);
        TxtMaxSafeLabel.Text = $"Max safe shrink: {_audit.MaxSafeShrinkGB} GB (keeps {AppConstants.WindowsReserveGB} GB Windows reserve)";
        UpdateShrinkPreview();

        FirmwareList.ItemsSource = _audit.FirmwareFiles;
        Log($"Audit complete: {_audit.Model} -> profile '{detected.Id}', C: free {_audit.CFreeGB:F1} GB.");
    }

    private void CmbDevice_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isLoaded) return;
        if (CmbDevice.SelectedItem is SnapdragonDeviceProfile profile)
        {
            ApplySelectedDevice(profile);
            TxtDetectedTag.Text = profile.Id == _audit.DetectedDeviceId ? "Auto-detected match" : "Manual override";
        }
    }

    private void ApplySelectedDevice(SnapdragonDeviceProfile profile)
    {
        _selectedDevice = profile;
        SidebarDeviceText.Text = $"{profile.Vendor} {profile.DisplayName}";
        TxtDeviceTier.Text = profile.FirmwareTierBadge;
        TxtDeviceKeys.Text = $"BIOS: {profile.BiosKey}  •  Boot Menu: {profile.BootMenuKey}";
        TxtDeviceKargs.Text = $"kargs: {profile.KernelArgs}";
        TxtDeviceNotes.Text = profile.Notes;

        CardVivobookOptions.Visibility = profile.SupportsVivobookOci ? Visibility.Visible : Visibility.Collapsed;
        CardGenericSnapdragonInfo.Visibility = profile.SupportsVivobookOci ? Visibility.Collapsed : Visibility.Visible;
        TxtGenericProfileNote.Text = $"{profile.Vendor} {profile.DisplayName} ({profile.SoC})\nDTB: {profile.DtbName}\n{profile.Notes}";

        bool isSilverblue = RbSilverblue.IsChecked == true;
        ChkPrebakeOci.IsEnabled = profile.SupportsVivobookOci && isSilverblue;
        if (!ChkPrebakeOci.IsEnabled) ChkPrebakeOci.IsChecked = false;
        else ChkPrebakeOci.IsChecked = true;

        BoxGrub.Text = profile.KernelArgs;
        TxtUefiKeysSummary.Text = $"For {profile.Vendor} {profile.DisplayName}: BIOS key is [{profile.BiosKey}], Boot Menu key is [{profile.BootMenuKey}]. Click below to jump straight into UEFI Settings.";
        ChkStep1.Content = $"1. Enter UEFI ({profile.BiosKey}) -> Security -> Disable Secure Boot -> Save & Exit";
        ChkStep2.Content = $"2. Open Boot Menu ({profile.BootMenuKey}) -> select your Fedora 45 aarch64 USB drive";
    }

    private async void Edition_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isLoaded) return;
        ApplySelectedDevice(_selectedDevice);
        await RefreshIsoMetadataAsync();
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
        string tag = gb >= AppConstants.RecommendedFedoraGB ? "Recommended (Full Kernel Build)" : "Minimum (Pre-baked / Tier 1 / Stage 1)";
        TxtSizeBadge.Text = $"{gb} GB — {tag}";
        double targetC = Math.Max(0, _audit.CTotalGB - gb);
        TxtShrinkPreview.Text = $"Resize-Partition -DriveLetter C -Size ({targetC:F1} GB)   # frees {gb} GB unallocated";
        BtnShrinkC.IsEnabled = _audit.MaxSafeShrinkGB >= AppConstants.MinFedoraGB;
    }

    private FedoraEdition CurrentEdition() =>
        RbWorkstation.IsChecked == true ? FedoraEdition.Workstation45 : FedoraEdition.Silverblue45;

    private async Task RefreshIsoMetadataAsync()
    {
        var ed = CurrentEdition();
        TxtIsoHeader.Text = ed == FedoraEdition.Workstation45
            ? "OFFICIAL FEDORA WORKSTATION 45 AARCH64 ISO"
            : "OFFICIAL FEDORA SILVERBLUE 45 AARCH64 ISO";

        _isoMeta = await DownloadService.FetchFedora45MetadataAsync(ed);
        var sizeStr = _isoMeta.SizeBytes > 0
            ? $" ({_isoMeta.SizeBytes / (1024.0 * 1024.0 * 1024.0):F2} GB)"
            : "";
        TxtIsoFile.Text = $"{_isoMeta.FileName}{sizeStr}" +
                          (_isoMeta.FromLiveFeed ? "  •  Live Fedora feed" : "  •  Pinned metadata");
        TxtIsoMeta.Text = string.IsNullOrEmpty(_isoMeta.Sha256)
            ? "SHA-256: Refresh online to retrieve checksum."
            : $"SHA-256: {_isoMeta.Sha256}";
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
        if (_isoMeta.SizeBytes > 0 && len == _isoMeta.SizeBytes)
        {
            TxtIsoStatus.Text = $"Status: Downloaded ({len / (1024.0 * 1024.0 * 1024.0):F2} GB). Click 'Verify SHA-256' to confirm integrity.";
            TxtIsoStatus.Foreground = (Brush)FindResource("AccentBrush");
            ProgIso.Value = 100;
        }
        else if (_isoMeta.SizeBytes == 0 && len > 1_000_000_000)
        {
            TxtIsoStatus.Text = $"Status: Present ({len / (1024.0 * 1024.0 * 1024.0):F2} GB).";
            TxtIsoStatus.Foreground = (Brush)FindResource("AccentBrush");
            ProgIso.Value = 100;
        }
        else
        {
            double pct = _isoMeta.SizeBytes > 0 ? len * 100.0 / _isoMeta.SizeBytes : 0;
            TxtIsoStatus.Text = $"Status: Partial download ({len / (1024.0 * 1024.0):F0} MB — {pct:F1}%). Click Download to resume.";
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
            TxtBspStatus.Text = "ASUS BSP 1.367 (~170 MB): Not downloaded (optional offline firmware + ASUS boot logo for S5507QAD).";
            TxtBspStatus.Foreground = (Brush)FindResource("TextSecondary");
            ProgBsp.Value = 0;
        }
    }

    private SetupOptions CurrentOptions() => new()
    {
        DeviceProfileId = _selectedDevice.Id,
        Edition = CurrentEdition(),
        FedoraSizeGB = (int)Math.Round(SliderFedoraGB.Value),
        FullKernelBuild = RbFullBuild.IsChecked == true,
        EnableEcSuspend = ChkEc.IsChecked == true,
        EnableHowdy = ChkHowdy.IsChecked == true,
        EnableWifiWatchdog = ChkWifi.IsChecked == true
    };

    private AutoInstallConfig CurrentAutoConfig() => new()
    {
        DeviceProfileId = _selectedDevice.Id,
        Edition = CurrentEdition(),
        DiskMode = RbDiskAuto.IsChecked == true ? DiskInstallMode.FullUnattendedFreeSpace : DiskInstallMode.SafeConfirmDisk,
        FullName = TxtFullName.Text,
        Username = TxtUsername.Text,
        Password = PwdUser.Password,
        Hostname = TxtHostname.Text,
        Timezone = TxtTimezone.Text,
        KeyboardLayout = TxtKeyboard.Text,
        EnableLuks = ChkLuks.IsChecked == true,
        LuksPassphrase = PwdLuks.Password,
        WifiSsid = TxtWifiSsid.Text,
        WifiPassword = PwdWifi.Password,
        PrebakeVivobookOci = ChkPrebakeOci.IsChecked == true && _selectedDevice.SupportsVivobookOci
    };

    private async void BtnRefreshAudit_Click(object sender, RoutedEventArgs e) => await RefreshAuditAsync();

    private void BtnElevate_Click(object sender, RoutedEventArgs e)
    {
        try { PrepOperations.RelaunchAsAdmin(); Close(); }
        catch (Exception ex) { Log($"Elevation cancelled/failed: {ex.Message}"); }
    }

    private void BtnOpenProject_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo { FileName = _projectRoot, UseShellExecute = true });

    private void BtnCredits_Click(object sender, RoutedEventArgs e)
    {
        var creditsPath = Path.Combine(_projectRoot, "CREDITS.md");
        var dialog = new Window
        {
            Title = "Credits & Sources",
            Width = 640,
            Height = 520,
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
            var openBtn = new Button { Content = "Open CREDITS.md", Style = (Style)FindResource("SecondaryButton"), Margin = new Thickness(0, 0, 8, 0) };
            openBtn.Click += (_, _) => Process.Start(new ProcessStartInfo { FileName = creditsPath, UseShellExecute = true });
            btnBar.Children.Add(openBtn);
        }
        var closeBtn = new Button { Content = "Close", Style = (Style)FindResource("AccentButton") };
        closeBtn.Click += (_, _) => dialog.Close();
        btnBar.Children.Add(closeBtn);
        root.Children.Add(btnBar);

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(header, Dock.Top);
        header.Children.Add(new TextBlock { Text = "Credits & Upstream Sources", FontSize = 18, FontWeight = FontWeights.SemiBold });
        header.Children.Add(new TextBlock { Text = "Unofficial community tool — no proprietary firmware or ISOs redistributed.", FontSize = 12, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(0, 2, 0, 0) });
        root.Children.Add(header);

        var bodyText =
            "Primary Inspiration & Backends\n" +
            "• BurninChrome/vivobook-s15-fedora (Silverblue 45 bootc, DT overlays, kernel-vivobook, EC/s2idle, Howdy)\n" +
            "  https://github.com/BurninChrome/vivobook-s15-fedora\n" +
            "• Omarchy Linux (DHH / Basecamp — inspiration for single-form & cidata/Kickstart unattended install UX)\n" +
            "  https://omarchy.org\n\n" +
            "Fedora Project & Automated ISO Tooling\n" +
            "• Snapdragon WoA Laptop Install Guide (Hans de Goede & contributors), Stubble .dtbauto, releases.json\n" +
            "  https://fedoraproject.org/wiki/Snapdragon_WoA_Laptop_Install\n" +
            "• Fedora lorax / mkksiso & Anaconda Kickstart\n" +
            "• Fedora Media Writer (https://github.com/FedoraQt/MediaWriter)\n" +
            "• qcom-firmware-extract (Debian/Ubuntu/Fedora Qualcomm laptop maintainers)\n\n" +
            "Snapdragon X Elite / X Plus / 8cx Gen 3 Linux Contributors\n" +
            "• bingo1991, HurlyDesousa / Grokbot, Ramshouriesh R, Anvesh Jain P (Qualcomm)\n" +
            "• Alexandru Marc Serdeliuc, Icecream95, Jens Glathe, Nicolas Derumigny\n" +
            "• Aleksandrs Vinarskis, Elliot Huang, boltgolt & starfish (Howdy), #aarch64-laptops\n\n" +
            "Windows 11 GUI\n" +
            "• Microsoft .NET 9 WPF (win-arm64), Fluent Design System, Win32 DWM, pure C# SHA-512 crypt ($6$)";

        root.Children.Add(new TextBox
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
        });
        dialog.Content = root;
        dialog.ShowDialog();
    }

    private void BtnDiskMgmt_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo { FileName = "diskmgmt.msc", UseShellExecute = true });

    private async void BtnShrinkC_Click(object sender, RoutedEventArgs e)
    {
        int gb = (int)Math.Round(SliderFedoraGB.Value);
        var confirm = MessageBox.Show(
            $"Shrink Windows C: volume by {gb} GB to create unallocated space for Fedora 45?\n\n" +
            $"Current C: Free: {_audit.CFreeGB:F1} GB\nRemaining C: Free after shrink: ~{_audit.CFreeGB - gb:F1} GB\n\n" +
            "Windows EFI, Recovery, and MYASUS partitions will NOT be modified.",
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
        finally { BtnShrinkC.IsEnabled = true; }
    }

    private void BtnDetectWifi_Click(object sender, RoutedEventArgs e)
    {
        var ssid = PrepOperations.GetCurrentWindowsWifiSsid();
        if (!string.IsNullOrEmpty(ssid))
        {
            TxtWifiSsid.Text = ssid;
            Log($"Detected active Wi-Fi SSID: {ssid}");
        }
        else
        {
            MessageBox.Show("Could not detect an active Wi-Fi SSID. You can type it manually.", "Wi-Fi Detection", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void BtnGenerateKs_Click(object sender, RoutedEventArgs e)
    {
        var ks = KickstartGenerator.Generate(_selectedDevice, CurrentAutoConfig(), CurrentOptions());
        TxtKsPreview.Text = ks;
        TxtKsPreview.Visibility = Visibility.Visible;
        Log($"Generated Kickstart preview for {_selectedDevice.Id} ({ks.Length} bytes, LF only, no clearpart).");
    }

    private void BtnSaveKs_Click(object sender, RoutedEventArgs e)
    {
        var sfd = new SaveFileDialog
        {
            Title = "Save Fedora Kickstart File",
            FileName = "snapdragon-auto.ks",
            Filter = "Kickstart (*.ks)|*.ks|All files (*.*)|*.*"
        };
        if (sfd.ShowDialog() != true) return;
        var ks = KickstartGenerator.Generate(_selectedDevice, CurrentAutoConfig(), CurrentOptions());
        File.WriteAllText(sfd.FileName, ks, new UTF8Encoding(false));
        Log($"Saved Kickstart to {sfd.FileName}");
    }

    private async void BtnDownloadIso_Click(object sender, RoutedEventArgs e)
    {
        _isoCts = new CancellationTokenSource();
        BtnDownloadIso.IsEnabled = false;
        BtnVerifyIso.IsEnabled = false;
        BtnCancelIso.IsEnabled = true;
        var dest = GetIsoPath();
        Log($"Downloading {_isoMeta.FileName} -> {dest}");
        try
        {
            var progress = new Progress<DownloadProgress>(p =>
            {
                double pct = p.TotalBytes > 0 ? p.BytesReceived * 100.0 / p.TotalBytes : 0;
                ProgIso.Value = pct;
                TxtIsoStatus.Text = $"Downloading... {pct:F1}%";
                TxtIsoStatus.Foreground = (Brush)FindResource("AccentBrush");
                TxtIsoProgressDetail.Text = $"{p.BytesReceived / (1024.0 * 1024.0):F0} MB / {p.TotalBytes / (1024.0 * 1024.0):F0} MB ({p.SpeedMBps:F1} MB/s)";
            });
            await DownloadService.DownloadWithResumeAsync(_isoMeta.Url, dest, _isoMeta.SizeBytes, progress, _isoCts.Token);
            if (!string.IsNullOrEmpty(_isoMeta.Sha256))
                await VerifyIsoCoreAsync(_isoCts.Token);
            else
                UpdateLocalIsoStatus();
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
        try { await VerifyIsoCoreAsync(CancellationToken.None); }
        finally { BtnVerifyIso.IsEnabled = true; BtnDownloadIso.IsEnabled = true; }
    }

    private async Task VerifyIsoCoreAsync(CancellationToken ct)
    {
        var path = GetIsoPath();
        if (!File.Exists(path) || string.IsNullOrEmpty(_isoMeta.Sha256))
        {
            TxtIsoStatus.Text = "ISO missing or expected checksum unavailable.";
            TxtIsoStatus.Foreground = (Brush)FindResource("WarnBrush");
            return;
        }
        TxtIsoStatus.Text = "Computing SHA-256 checksum...";
        var progress = new Progress<double>(pct => { ProgIso.Value = pct; TxtIsoProgressDetail.Text = $"Hashing... {pct:F0}%"; });
        var actual = await DownloadService.ComputeSha256Async(path, progress, ct);
        if (actual.Equals(_isoMeta.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            TxtIsoStatus.Text = "VERIFIED: Official Fedora 45 SHA-256 matches!";
            TxtIsoStatus.Foreground = (Brush)FindResource("SuccessBrush");
            TxtIsoProgressDetail.Text = actual;
            Log($"ISO SHA-256 VERIFIED: {actual}");
        }
        else
        {
            TxtIsoStatus.Text = "CHECKSUM MISMATCH!";
            TxtIsoStatus.Foreground = (Brush)FindResource("DangerBrush");
            TxtIsoProgressDetail.Text = $"Got: {actual}";
            Log($"ISO mismatch: expected {_isoMeta.Sha256}, got {actual}");
        }
    }

    private async void BtnBuildAutoIso_Click(object sender, RoutedEventArgs e)
    {
        var baseIso = GetIsoPath();
        if (!File.Exists(baseIso))
        {
            MessageBox.Show("Download the base Fedora 45 ISO above first before building the Auto-Boot ISO.", "Base ISO Missing", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var cfg = CurrentAutoConfig();
        if (string.IsNullOrEmpty(cfg.Password))
        {
            MessageBox.Show("Set a Login / sudo Password in Step 3 (Auto-Install Config) before building the unattended ISO.", "Password Required", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (cfg.PrebakeVivobookOci)
        {
            var confirm = MessageBox.Show(
                "Pre-baking the Vivobook S 15 S5507QAD Silverblue 45 OCI image inside WSL2 compiles kernel-vivobook (takes several hours and ~60 GB free space).\n\nUncheck 'Pre-Bake Vivobook S 15 OCI' to build a fast ~2-minute Auto-Boot ISO instead.\n\nStart full WSL2 pre-bake now?",
                "Confirm Multi-Hour WSL2 Build", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;
        }

        var stagingDir = Path.Combine(_projectRoot, "iso-staging");
        Directory.CreateDirectory(stagingDir);
        var ksPath = Path.Combine(stagingDir, "snapdragon-auto.ks");
        var bundleDir = Path.Combine(stagingDir, "bundle");
        var ksText = KickstartGenerator.Generate(_selectedDevice, cfg, CurrentOptions());
        File.WriteAllText(ksPath, ksText, new UTF8Encoding(false));
        PrepOperations.ExportLinuxBundle(_projectRoot, bundleDir, CurrentOptions(), Log);

        ExpanderLog.IsExpanded = true;
        BtnBuildAutoIso.IsEnabled = false;
        BtnCancelAutoIso.IsEnabled = true;
        TxtAutoIsoStatus.Text = "Building custom Auto-Boot ISO inside WSL2 (check Activity Log)...";
        _autoIsoCts = new CancellationTokenSource();

        try
        {
            var (ok, outIso, msg) = await WslIsoBuilder.BuildAutoIsoAsync(
                _projectRoot, baseIso, ksPath, bundleDir, _selectedDevice, CurrentOptions(),
                cfg.PrebakeVivobookOci, Log, _autoIsoCts.Token);

            TxtAutoIsoStatus.Text = msg;
            TxtAutoIsoStatus.Foreground = GetStatusBrush(ok);
            MessageBox.Show(msg, ok ? "Auto-Boot ISO Ready" : "ISO Build Failed", MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        finally
        {
            BtnBuildAutoIso.IsEnabled = true;
            BtnCancelAutoIso.IsEnabled = false;
            _autoIsoCts.Dispose();
            _autoIsoCts = null;
        }
    }

    private void BtnCancelAutoIso_Click(object sender, RoutedEventArgs e) => _autoIsoCts?.Cancel();

    private void BtnOpenIsoFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = Path.Combine(_projectRoot, "iso");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }

    private async void BtnMediaWriter_Click(object sender, RoutedEventArgs e)
    {
        BtnMediaWriter.IsEnabled = false;
        try { await PrepOperations.InstallOrLaunchMediaWriterAsync(Log); }
        finally { BtnMediaWriter.IsEnabled = true; }
    }

    private async void BtnRefreshUsbs_Click(object sender, RoutedEventArgs e) => await RefreshAuditAsync();

    private async void BtnCreateQualcommUsb_Click(object sender, RoutedEventArgs e)
    {
        if (CmbUsbTarget.SelectedItem is not UsbDriveInfo usb)
        {
            MessageBox.Show("Plug in a USB flash drive (8 GB+) and click 'Refresh USBs' first.", "No USB Selected", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var isoPath = GetIsoPath();
        if (!File.Exists(isoPath))
        {
            MessageBox.Show($"Base Fedora 45 ISO not found:\n{isoPath}\n\nDownload it above first.", "ISO Missing", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        bool includeKs = ChkUsbIncludeKs.IsChecked == true;
        var cfg = CurrentAutoConfig();
        if (includeKs && string.IsNullOrEmpty(cfg.Password))
        {
            MessageBox.Show("Set a Login / sudo Password in Step 3 (Auto-Install Config) before including Kickstart on the USB stick.", "Password Required", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(
            $"ALL DATA on the following USB drive will be ERASED:\n\n" +
            $"  Disk #{usb.Index}: {usb.Model} ({usb.SizeGB:F1} GB)\n\n" +
            $"It will be formatted as GPT + FAT32 (label FEDORA45), populated with:\n" +
            $"• {Path.GetFileName(isoPath)}\n" +
            $"• Patched EFI\\BOOT\\grub.cfg ({_selectedDevice.KernelArgs})\n" +
            $"• snapdragon-setup\\ Linux scripts" +
            (includeKs ? "\n• snapdragon-auto.ks (Omarchy Kickstart auto-install)" : "") +
            "\n\nProceed?",
            "Confirm Erase & Create Qualcomm Bootable USB",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes) return;

        ExpanderLog.IsExpanded = true;
        BtnCreateQualcommUsb.IsEnabled = false;
        TxtQualcommUsbStatus.Text = $"Creating GPT + FAT32 bootable USB on Disk #{usb.Index} (approve UAC prompt)...";
        try
        {
            var (ok, msg) = await QualcommUsbCreator.CreateBootableUsbAsync(
                usb.Index, isoPath, _projectRoot, _selectedDevice, cfg, CurrentOptions(), includeKs, Log);
            TxtQualcommUsbStatus.Text = msg;
            TxtQualcommUsbStatus.Foreground = GetStatusBrush(ok);
            MessageBox.Show(msg, ok ? "Bootable USB Ready" : "USB Creation Failed", MessageBoxButton.OK,
                ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        finally
        {
            BtnCreateQualcommUsb.IsEnabled = true;
        }
    }

    private void BtnStageDriverStore_Click(object sender, RoutedEventArgs e)
    {
        int copied = PrepOperations.StageDriverStoreFirmware(_projectRoot, Log);
        FirmwareList.ItemsSource = SystemInspector.ScanFirmware(_projectRoot);
        MessageBox.Show($"Staged {copied} / {AppConstants.RequiredFirmwareFiles.Length} firmware files from Windows DriverStore into firmware-backup\\.",
            "DriverStore Firmware Staged", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void BtnDownloadBsp_Click(object sender, RoutedEventArgs e)
    {
        BtnDownloadBsp.IsEnabled = false;
        var dest = Path.Combine(_projectRoot, "bsp", AppConstants.BspFileName);
        try
        {
            var progress = new Progress<DownloadProgress>(p =>
            {
                double pct = p.TotalBytes > 0 ? p.BytesReceived * 100.0 / p.TotalBytes : 0;
                ProgBsp.Value = pct;
                TxtBspStatus.Text = $"Downloading ASUS BSP 1.367... {pct:F1}% ({p.SpeedMBps:F1} MB/s)";
            });
            await DownloadService.DownloadWithResumeAsync(AppConstants.BspUrl, dest, 0, progress, CancellationToken.None);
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
            }
        }
        catch (Exception ex)
        {
            Log($"ASUS BSP download error: {ex.Message}");
            TxtBspStatus.Text = $"Download error: {ex.Message}";
            TxtBspStatus.Foreground = (Brush)FindResource("DangerBrush");
        }
        finally { BtnDownloadBsp.IsEnabled = true; }
    }

    private void BtnExportBundle_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose Destination Folder (or FAT32 USB Drive) for Linux Setup Bundle" };
        if (dialog.ShowDialog() != true) return;

        var target = Path.Combine(dialog.FolderName, "snapdragon-fedora-bundle");
        int count = PrepOperations.ExportLinuxBundle(_projectRoot, target, CurrentOptions(), Log);
        var ksText = KickstartGenerator.Generate(_selectedDevice, CurrentAutoConfig(), CurrentOptions());
        File.WriteAllText(Path.Combine(target, "snapdragon-auto.ks"), ksText, new UTF8Encoding(false));
        count++;

        MessageBox.Show($"Exported {count} file(s) (including universal setup + Kickstart) to:\n{target}",
            "Bundle Exported", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void BtnRebootUefi_Click(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            $"Reboot straight into UEFI Firmware Settings now?\n\nOnce in UEFI ({_selectedDevice.BiosKey}), go to Security -> disable Secure Boot -> Save & Exit.\n\nSave all open work before confirming!",
            "Confirm Reboot to UEFI", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        var (ok, msg) = await PrepOperations.RebootToUefiAsync(Log);
        if (!ok) MessageBox.Show(msg, "UEFI Reboot", MessageBoxButton.OK, MessageBoxImage.Warning);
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
