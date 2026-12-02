using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrokenMic.Core.Audio;
using BrokenMic.Core.Protocol;
using BrokenMic.Core.Transports;
using NAudio.CoreAudioApi;
using QRCoder;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;

namespace BrokenMic.App;

public partial class MainWindow : Window
{
    private readonly TransportOrchestrator _orchestrator;
    private readonly Action<string, string, bool> _toast;
    private bool _loadingUi = true;
    private bool _allowClose;

    private static readonly WpfBrush GreenBrush = new SolidColorBrush(WpfColor.FromRgb(34, 197, 94));
    private static readonly WpfBrush CyanBrush = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248));
    private static readonly WpfBrush AmberBrush = new SolidColorBrush(WpfColor.FromRgb(245, 158, 11));
    private static readonly WpfBrush RedBrush = new SolidColorBrush(WpfColor.FromRgb(239, 68, 68));
    private static readonly WpfBrush GrayBrush = new SolidColorBrush(WpfColor.FromRgb(100, 116, 139));

    public MainWindow(TransportOrchestrator orchestrator, Action<string, string, bool> toast)
    {
        InitializeComponent();
        _orchestrator = orchestrator;
        _toast = toast;

        Loaded += MainWindow_Loaded;
        SourceInitialized += MainWindow_SourceInitialized;
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var src = HwndSource.FromHwnd(hwnd);
        src?.AddHook(WndProc);
        NativeMethods.RegisterHotKey(hwnd, NativeMethods.HOTKEY_MUTE_ID,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT, NativeMethods.VK_M);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == NativeMethods.HOTKEY_MUTE_ID)
        {
            _orchestrator.SetPcMuted(!_orchestrator.PcMuted);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _loadingUi = true;
        var cfg = _orchestrator.Config;
        ModeAutoRadio.IsChecked = cfg.CaptureMode == CaptureMode.AutoOnDemand;
        ModeAlwaysRadio.IsChecked = cfg.CaptureMode == CaptureMode.AlwaysActive;
        GainSlider.Value = cfg.InputGain;
        GainValueText.Text = $"{cfg.InputGain:F1}x";
        NoiseSuppressCheck.IsChecked = cfg.EnableNoiseSuppression;
        HighPassCheck.IsChecked = cfg.EnableHighPassFilter;
        NoiseGateCheck.IsChecked = cfg.EnableNoiseGate;
        HudEnabledCheck.IsChecked = cfg.EnableFloatingHud;
        StartWithWinCheck.IsChecked = cfg.StartWithWindows;

        PopulateAudioDevices();
        RefreshNetworkAndQr();
        _loadingUi = false;

        UpdateFromSnapshot(_orchestrator.GetSnapshot());
    }

    public void ForceExit()
    {
        _allowClose = true;
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.UnregisterHotKey(hwnd, NativeMethods.HOTKEY_MUTE_ID);
        }
        catch { }
        Close();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
        }
    }

    public void UpdateFromSnapshot(LiveTelemetrySnapshot snap)
    {
        // Master power button state
        if (snap.MasterEnabled)
        {
            MasterPowerBtn.Content = "●  POWER ON";
            MasterPowerBtn.Background = new SolidColorBrush(WpfColor.FromRgb(21, 128, 61));
            MasterPowerBtn.BorderBrush = GreenBrush;
        }
        else
        {
            MasterPowerBtn.Content = "○  POWER OFF";
            MasterPowerBtn.Background = new SolidColorBrush(WpfColor.FromRgb(51, 65, 85));
            MasterPowerBtn.BorderBrush = GrayBrush;
        }

        MuteToggleBtn.Content = snap.PcMuted ? "Unmute (Ctrl+Alt+M)" : "Mute (Ctrl+Alt+M)";
        MuteToggleBtn.Background = snap.PcMuted
            ? new SolidColorBrush(WpfColor.FromRgb(180, 83, 9))
            : new SolidColorBrush(WpfColor.FromRgb(30, 37, 51));

        MainStatusDot.Fill = snap.IndicatorState switch
        {
            MicIndicatorState.Live => GreenBrush,
            MicIndicatorState.Standby => CyanBrush,
            MicIndicatorState.PausedYielded or MicIndicatorState.Muted => AmberBrush,
            MicIndicatorState.Error => RedBrush,
            _ => GrayBrush
        };

        MainStatusText.Text = snap.StatusText;
        MainSubStatusText.Text = snap.IndicatorState switch
        {
            MicIndicatorState.MasterOff => "All mic streaming & BLE beacons paused. Click POWER ON to resume.",
            MicIndicatorState.Live => $"Receiving live 48 kHz {snap.ActiveCodec} audio • Active Windows consumer: {(string.IsNullOrWhiteSpace(snap.ActiveWindowsApp) ? "Always Active" : snap.ActiveWindowsApp)}",
            MicIndicatorState.Standby => "Standby mode: Phone mic is completely closed & free for Messenger/calls.",
            MicIndicatorState.PausedYielded => "Phone automatically yielded mic to another Android app — will resume automatically.",
            MicIndicatorState.Error => string.IsNullOrWhiteSpace(snap.ErrorText) ? "Check phone connection or toggle BrokenMic ON on your phone." : snap.ErrorText,
            _ => "PC BLE Beacon & LAN/Tailscale/BT receivers active — turn ON BrokenMic on your phone."
        };

        DbReadoutText.Text = $"{snap.DbFs:F1} dBFS";
        double norm = Math.Clamp((snap.DbFs + 60.0) / 56.0, 0.0, 1.0);
        if (snap.IndicatorState != MicIndicatorState.Live) norm = 0;
        double maxWidth = Math.Max(100, ActualWidth - 90);
        MeterFillBar.Width = norm * maxWidth;
        MeterFillBar.Background = norm > 0.85 ? RedBrush : (norm > 0.65 ? AmberBrush : GreenBrush);

        MetricTransport.Text = ProtocolConstants.TransportShortName(snap.ActiveTransport);
        MetricRtt.Text = snap.RttMs > 0 ? $"{snap.RttMs:F1} ms" : "—";
        MetricJitter.Text = snap.PacketsReceived > 0 ? $"{snap.JitterMs:F1} ms" : "—";
        MetricLoss.Text = $"{snap.PacketLossPct:F1}%";
        MetricCodecMs.Text = snap.PacketsReceived > 0
            ? $"{snap.DecodeMs:F2} / {snap.PhoneEncodeUs / 1000.0:F2} ms"
            : "—";

        RebuildPhonesList(snap.ConnectedPhones);
        UpdateNetInfoLabel(snap);
    }

    private void RebuildPhonesList(List<ConnectedPhoneInfo> phones)
    {
        PhonesListPanel.Children.Clear();
        NoPhonesHint.Visibility = phones.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var phone in phones)
        {
            var card = new Border
            {
                Background = new SolidColorBrush(phone.IsActive ? WpfColor.FromRgb(22, 42, 36) : WpfColor.FromRgb(20, 25, 35)),
                BorderBrush = new SolidColorBrush(phone.IsActive ? WpfColor.FromRgb(34, 197, 94) : WpfColor.FromRgb(45, 55, 72)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 6)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel();
            string roleBadge = phone.IsActive ? "ACTIVE" : "STANDBY";
            string primaryTag = phone.IsPrimary ? " ★ Primary" : "";
            string bat = phone.BatteryPct >= 0 ? $" • {phone.BatteryPct}%" : "";
            left.Children.Add(new TextBlock
            {
                Text = $"{phone.DeviceName}  [{roleBadge}]{primaryTag}",
                Foreground = new SolidColorBrush(WpfColor.FromRgb(241, 245, 249)),
                FontWeight = FontWeights.SemiBold,
                FontSize = 13
            });
            left.Children.Add(new TextBlock
            {
                Text = $"{ProtocolConstants.TransportShortName(phone.Transport)} • {phone.RttMs:F1} ms{bat}" +
                       (phone.IsYielded ? $" • Yielded to {phone.YieldedBy}" : ""),
                Foreground = new SolidColorBrush(WpfColor.FromRgb(148, 163, 184)),
                FontSize = 11
            });
            Grid.SetColumn(left, 0);
            grid.Children.Add(left);

            var btns = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!phone.IsActive)
            {
                var useBtn = new System.Windows.Controls.Button
                {
                    Content = "Use Now",
                    Style = (Style)FindResource("PillBtn"),
                    Padding = new Thickness(10, 4, 10, 4),
                    Margin = new Thickness(6, 0, 0, 0)
                };
                string id = phone.DeviceId;
                useBtn.Click += (_, _) => _orchestrator.SwitchActivePhone(id);
                btns.Children.Add(useBtn);
            }
            if (!phone.IsPrimary)
            {
                var starBtn = new System.Windows.Controls.Button
                {
                    Content = "★ Primary",
                    Style = (Style)FindResource("PillBtn"),
                    Padding = new Thickness(10, 4, 10, 4),
                    Margin = new Thickness(6, 0, 0, 0)
                };
                string id = phone.DeviceId;
                starBtn.Click += (_, _) => _orchestrator.SetPrimaryPhone(id);
                btns.Children.Add(starBtn);
            }

            Grid.SetColumn(btns, 1);
            grid.Children.Add(btns);
            card.Child = grid;
            PhonesListPanel.Children.Add(card);
        }
    }

    private void PopulateAudioDevices()
    {
        var renders = VirtualCableHelper.ListEndpoints(DataFlow.Render);
        var captures = VirtualCableHelper.ListEndpoints(DataFlow.Capture);

        RenderDeviceCombo.ItemsSource = renders;
        CaptureDeviceCombo.ItemsSource = captures;

        var selectedRender = renders.FirstOrDefault(r => r.Id == _orchestrator.AudioOutput.DeviceId)
                          ?? renders.FirstOrDefault(r => r.FriendlyName.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase))
                          ?? renders.FirstOrDefault();
        var selectedCapture = captures.FirstOrDefault(c => c.Id == _orchestrator.MicMonitor.MonitoredDeviceId)
                           ?? captures.FirstOrDefault(c => c.FriendlyName.Contains("CABLE Output", StringComparison.OrdinalIgnoreCase))
                           ?? captures.FirstOrDefault();

        RenderDeviceCombo.SelectedItem = selectedRender;
        CaptureDeviceCombo.SelectedItem = selectedCapture;

        VbCableBanner.Visibility = VirtualCableHelper.IsVbCableInstalled()
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void RefreshNetworkAndQr()
    {
        _orchestrator.RefreshNetworkInfo();
        string json = _orchestrator.BuildPairingPayloadJson();
        try
        {
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(json, QRCodeGenerator.ECCLevel.M);
            using var png = new PngByteQRCode(data);
            byte[] bytes = png.GetGraphic(8);
            var img = new BitmapImage();
            using (var ms = new MemoryStream(bytes))
            {
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = ms;
                img.EndInit();
            }
            QrImage.Source = img;
        }
        catch { }

        UpdateNetInfoLabel(_orchestrator.GetSnapshot());
    }

    private void UpdateNetInfoLabel(LiveTelemetrySnapshot snap)
    {
        string lan = string.IsNullOrWhiteSpace(_orchestrator.CurrentLanIp) ? "(not found)" : _orchestrator.CurrentLanIp;
        string ts = string.IsNullOrWhiteSpace(_orchestrator.CurrentTailscaleIp) ? "(not connected)" : _orchestrator.CurrentTailscaleIp;
        string btMac = string.IsNullOrWhiteSpace(_orchestrator.CurrentBtMac) ? "(unknown)" : _orchestrator.CurrentBtMac;
        NetInfoText.Text =
            $"PC Name:   {Environment.MachineName}\n" +
            $"LAN Wi-Fi: {lan}:{_orchestrator.Config.UdpPort}\n" +
            $"Tailscale: {ts}\n" +
            $"USB ADB:   tcp:{_orchestrator.Config.TcpPort} (auto)\n" +
            $"BT RFCOMM: {(_orchestrator.BtServerRunning ? "Listening" : _orchestrator.BtStatus)}\n" +
            $"BT MAC:    {btMac}\n" +
            $"BLE Wake:  {(_orchestrator.BleAdvertising ? "Advertising" : _orchestrator.BleStatus)}";
    }

    private void MasterPowerBtn_Click(object sender, RoutedEventArgs e)
        => _orchestrator.SetMasterEnabled(!_orchestrator.MasterEnabled);

    private void MuteToggleBtn_Click(object sender, RoutedEventArgs e)
        => _orchestrator.SetPcMuted(!_orchestrator.PcMuted);

    private void CaptureMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        _orchestrator.SetCaptureMode(ModeAlwaysRadio.IsChecked == true
            ? CaptureMode.AlwaysActive
            : CaptureMode.AutoOnDemand);
    }

    private void AudioDevice_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        if (RenderDeviceCombo.SelectedItem is AudioEndpointItem r && CaptureDeviceCombo.SelectedItem is AudioEndpointItem c)
            _orchestrator.SwitchAudioDevices(r.Id, c.Id);
    }

    private void DspSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        _orchestrator.Config.InputGain = (float)GainSlider.Value;
        GainValueText.Text = $"{_orchestrator.Config.InputGain:F1}x";
        _orchestrator.Config.EnableNoiseSuppression = NoiseSuppressCheck.IsChecked == true;
        _orchestrator.Config.EnableHighPassFilter = HighPassCheck.IsChecked == true;
        _orchestrator.Config.EnableNoiseGate = NoiseGateCheck.IsChecked == true;
        _orchestrator.Config.Save();
        _orchestrator.ApplyDspConfig();
    }

    private void UiPref_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        _orchestrator.Config.EnableFloatingHud = HudEnabledCheck.IsChecked == true;
        _orchestrator.Config.StartWithWindows = StartWithWinCheck.IsChecked == true;
        _orchestrator.Config.Save();
        NativeMethods.SetStartWithWindows(_orchestrator.Config.StartWithWindows);
    }

    private void RefreshDevicesBtn_Click(object sender, RoutedEventArgs e)
    {
        _loadingUi = true;
        PopulateAudioDevices();
        _loadingUi = false;
        LoopbackStatusText.Text = "Audio endpoints refreshed.";
    }

    private async void VerifyLoopbackBtn_Click(object sender, RoutedEventArgs e)
    {
        if (RenderDeviceCombo.SelectedItem is not AudioEndpointItem r || CaptureDeviceCombo.SelectedItem is not AudioEndpointItem c)
            return;

        VerifyLoopbackBtn.IsEnabled = false;
        LoopbackStatusText.Text = "Running 440 Hz loopback verification...";
        var res = await Task.Run(() => VirtualCableHelper.TestLoopbackPair(r.Id, c.Id));
        LoopbackStatusText.Text = res.Message;
        LoopbackStatusText.Foreground = res.Passed ? GreenBrush : RedBrush;
        VerifyLoopbackBtn.IsEnabled = true;
    }

    private async void InstallVbCableBtn_Click(object sender, RoutedEventArgs e)
    {
        InstallVbCableBtn.IsEnabled = false;
        VbCableBannerDetail.Text = "Downloading official VB-CABLE driver package...";
        var (ok, msg) = await VirtualCableHelper.DownloadAndLaunchVbCableInstallerAsync();
        VbCableBannerDetail.Text = msg;
        _toast("VB-CABLE Installer", msg, !ok);
        InstallVbCableBtn.IsEnabled = true;
    }

    private void RefreshNetBtn_Click(object sender, RoutedEventArgs e) => RefreshNetworkAndQr();

    private void CopyPairingBtn_Click(object sender, RoutedEventArgs e)
    {
        System.Windows.Clipboard.SetText(_orchestrator.BuildPairingPayloadJson());
        _toast("BrokenMic", "Pairing JSON copied to clipboard.", false);
    }

    private void OpenBtSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); }
        catch { }
    }
}
