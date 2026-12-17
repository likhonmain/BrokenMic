using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrokenMic.Core.Audio;
using BrokenMic.Core.Protocol;
using BrokenMic.Core.Transports;
using QRCoder;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfRect = System.Windows.Shapes.Rectangle;

namespace BrokenMic.App;

public partial class MainWindow : Window
{
    private readonly TransportOrchestrator _orchestrator;
    private readonly Action<string, string, bool> _toast;
    private readonly Action<string, string, MicIndicatorState> _quickBanner;

    private readonly WpfRect[] _visBars = new WpfRect[28];
    private readonly double[] _visDisplay = new double[28];
    private readonly double[] _visTarget = new double[28];
    private readonly DispatcherTimer _animTimer;
    private readonly DispatcherTimer _configSaveTimer;
    private readonly Dictionary<string, PhoneCardView> _phoneCards = new(StringComparer.Ordinal);

    private bool _loadingUi = true;
    private bool _allowClose;
    private bool _configDirty;
    private int _netRefreshRunning;
    private string _lastQrPayload = "";
    private bool _pulseRunning;
    private Storyboard? _pulseStoryboard;
    private MicIndicatorState _lastIndicatorState = MicIndicatorState.Disconnected;

    private sealed class PhoneCardView
    {
        public required Border Card { get; init; }
        public required Border IconBox { get; init; }
        public required TextBlock IconGlyph { get; init; }
        public required TextBlock NameText { get; init; }
        public required Border StatusBadge { get; init; }
        public required TextBlock StatusBadgeText { get; init; }
        public required TextBlock MetaText { get; init; }
        public required System.Windows.Controls.Button UseNowBtn { get; init; }
        public required TextBlock PrimaryBadge { get; init; }
        public required System.Windows.Controls.Button SetPrimaryBtn { get; init; }
    }

    private static readonly WpfBrush BrandBrush = new SolidColorBrush(WpfColor.FromRgb(163, 255, 60));   // Neon Bio-Lime (#A3FF3C)
    private static readonly WpfBrush SageBrush = new SolidColorBrush(WpfColor.FromRgb(45, 212, 191));    // Bio-Teal (#2DD4BF)
    private static readonly WpfBrush OnBrandBrush = new SolidColorBrush(WpfColor.FromRgb(7, 18, 4));     // Deep Dark Ink on Lime
    private static readonly WpfBrush AmberBrush = new SolidColorBrush(WpfColor.FromRgb(245, 158, 11));
    private static readonly WpfBrush CrimsonBrush = new SolidColorBrush(WpfColor.FromRgb(239, 68, 68));
    private static readonly WpfBrush MutedBrush = new SolidColorBrush(WpfColor.FromRgb(106, 132, 127));
    private static readonly WpfBrush IdleBarBrush = new SolidColorBrush(WpfColor.FromArgb(40, 232, 255, 246));
    private static readonly WpfBrush OffPowerBg = new SolidColorBrush(WpfColor.FromArgb(22, 232, 255, 246));

    public MainWindow(
        TransportOrchestrator orchestrator,
        Action<string, string, bool> toast,
        Action<string, string, MicIndicatorState> quickBanner)
    {
        InitializeComponent();
        _orchestrator = orchestrator;
        _toast = toast;
        _quickBanner = quickBanner;

        BuildVisualizerBars();
        BuildPulseStoryboard();

        _animTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16) // ~60 fps smooth visualizer interpolation
        };
        _animTimer.Tick += (_, _) => StepVisualizerFrame();

        _configSaveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _configSaveTimer.Tick += (_, _) => FlushPendingConfigSave();

        Loaded += MainWindow_Loaded;
        SourceInitialized += MainWindow_SourceInitialized;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _animTimer.Start();
            else
            {
                _animTimer.Stop();
                FlushPendingConfigSave();
            }
        };
    }

    private void BuildVisualizerBars()
    {
        VisualizerGrid.Children.Clear();
        for (int i = 0; i < _visBars.Length; i++)
        {
            var bar = new WpfRect
            {
                Width = 4.5,
                Height = 4,
                RadiusX = 2.25,
                RadiusY = 2.25,
                Fill = IdleBarBrush,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            };
            _visBars[i] = bar;
            _visDisplay[i] = 0.08;
            _visTarget[i] = 0.08;
            VisualizerGrid.Children.Add(bar);
        }
    }

    private void BuildPulseStoryboard()
    {
        var sb = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };

        var sx = new DoubleAnimation(1.0, 2.25, TimeSpan.FromMilliseconds(1600))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(sx, HeroPulseRing);
        Storyboard.SetTargetProperty(sx, new PropertyPath("(UIElement.RenderTransform).(ScaleTransform.ScaleX)"));

        var sy = new DoubleAnimation(1.0, 2.25, TimeSpan.FromMilliseconds(1600))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(sy, HeroPulseRing);
        Storyboard.SetTargetProperty(sy, new PropertyPath("(UIElement.RenderTransform).(ScaleTransform.ScaleY)"));

        var op = new DoubleAnimation(0.68, 0.0, TimeSpan.FromMilliseconds(1600))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(op, HeroPulseRing);
        Storyboard.SetTargetProperty(op, new PropertyPath(OpacityProperty));

        sb.Children.Add(sx);
        sb.Children.Add(sy);
        sb.Children.Add(op);
        _pulseStoryboard = sb;
    }

    private void SetPulseActive(bool active)
    {
        if (active == _pulseRunning || _pulseStoryboard == null) return;
        _pulseRunning = active;
        if (active)
        {
            HeroPulseRing.Visibility = Visibility.Visible;
            _pulseStoryboard.Begin(this, true);
        }
        else
        {
            _pulseStoryboard.Stop(this);
            HeroPulseRing.Opacity = 0;
            HeroPulseRing.Visibility = Visibility.Collapsed;
        }
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        // Window uses WPF AllowsTransparency with custom 20px warm obsidian glass frame & soft shadow
        // (guaranteed crisp rendering with zero Windows native caption button leaks).
    }

    private void TitleBar_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep)
        {
            DependencyObject? cur = dep;
            while (cur != null)
            {
                if (cur is System.Windows.Controls.Button) return;
                cur = VisualTreeHelper.GetParent(cur);
            }
        }
        try { DragMove(); } catch { }
    }

    public void PositionWindowForDisplay()
    {
        var wa = SystemParameters.WorkArea;
        if (_orchestrator.Config.DockNearTray)
        {
            Left = Math.Max(wa.Left + 12, wa.Right - Width - 14);
            Top = Math.Max(wa.Top + 12, wa.Bottom - Height - 12);
        }
        else
        {
            Left = wa.Left + (wa.Width - Width) / 2;
            Top = wa.Top + (wa.Height - Height) / 2;
        }
    }

    public void SelectTabByName(string name)
    {
        if (name.Equals("audio", StringComparison.OrdinalIgnoreCase))
            TabAudioRadio.IsChecked = true;
        else if (name.Equals("connect", StringComparison.OrdinalIgnoreCase))
            TabConnectRadio.IsChecked = true;
        else
            TabOverviewRadio.IsChecked = true;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _loadingUi = true;
        try
        {
            var cfg = _orchestrator.Config;
            float clampedGain = float.IsNaN(cfg.InputGain) || float.IsInfinity(cfg.InputGain)
                ? 1.0f
                : Math.Clamp(cfg.InputGain, (float)GainSlider.Minimum, (float)GainSlider.Maximum);
            clampedGain = MathF.Round(clampedGain, 1);

            ModeAutoRadio.IsChecked = cfg.CaptureMode == CaptureMode.AutoOnDemand;
            ModeAlwaysRadio.IsChecked = cfg.CaptureMode == CaptureMode.AlwaysActive;
            GainSlider.Value = clampedGain;
            GainValueText.Text = $"{clampedGain:F1}x";
            HighPassCheck.IsChecked = cfg.EnableHighPassFilter;
            NoiseGateCheck.IsChecked = cfg.EnableNoiseGate;
            HudEnabledCheck.IsChecked = cfg.EnableFloatingHud;
            DockNearTrayCheck.IsChecked = cfg.DockNearTray;
            StartWithWinCheck.IsChecked = cfg.StartWithWindows;
            StartMenuPinCheck.IsChecked = NativeMethods.IsStartMenuShortcutPresent();

            UpdateRawVoiceBadge();
            SafeRefreshVirtualMicStatus();
            UpdateNetInfoLabel();
            TriggerRefreshNetworkAndQr();
        }
        finally
        {
            _loadingUi = false;
        }

        UpdateFromSnapshot(_orchestrator.GetSnapshot());
        _animTimer.Start();
    }

    public void ForceExit()
    {
        FlushPendingConfigSave();
        _allowClose = true;
        _animTimer.Stop();
        Close();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        FlushPendingConfigSave();
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private void HideToTrayBtn_Click(object sender, RoutedEventArgs e) => Hide();

    private void NavTab_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;

        OverviewPanel.Visibility = Visibility.Collapsed;
        AudioPanel.Visibility = Visibility.Collapsed;
        ConnectPanel.Visibility = Visibility.Collapsed;

        StackPanel activePanel;
        TranslateTransform slide;
        bool isConnectTab = false;
        if (TabAudioRadio.IsChecked == true)
        {
            activePanel = AudioPanel;
            slide = AudioSlide;
        }
        else if (TabConnectRadio.IsChecked == true)
        {
            activePanel = ConnectPanel;
            slide = ConnectSlide;
            isConnectTab = true;
        }
        else
        {
            activePanel = OverviewPanel;
            slide = OverviewSlide;
        }

        // Always reveal and animate the selected tab FIRST so any background refresh
        // can never leave a tab blank or stuck collapsed.
        activePanel.Visibility = Visibility.Visible;
        activePanel.Opacity = 0;
        slide.Y = 6;

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var move = new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(190))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        activePanel.BeginAnimation(OpacityProperty, fade);
        slide.BeginAnimation(TranslateTransform.YProperty, move);

        if (isConnectTab)
        {
            _loadingUi = true;
            try
            {
                StartMenuPinCheck.IsChecked = NativeMethods.IsStartMenuShortcutPresent();
            }
            finally
            {
                _loadingUi = false;
            }
            UpdateNetInfoLabel();
            TriggerRefreshNetworkAndQr();
        }
    }

    public void UpdateFromSnapshot(LiveTelemetrySnapshot snap)
    {
        _lastIndicatorState = snap.IndicatorState;

        // Master Power Tactile Pebble Pill
        if (snap.MasterEnabled)
        {
            MasterPowerLabel.Text = "ON";
            MasterPowerBtn.Background = (WpfBrush)FindResource("BrushBrandGradient");
            MasterPowerBtn.Foreground = OnBrandBrush;
        }
        else
        {
            MasterPowerLabel.Text = "OFF";
            MasterPowerBtn.Background = OffPowerBg;
            MasterPowerBtn.Foreground = MutedBrush;
        }

        // Mute Pill
        MuteToggleLabel.Text = snap.PcMuted ? "Unmute" : "Mute";
        MuteToggleBtn.Background = snap.PcMuted
            ? (WpfBrush)FindResource("BrushAmberSoft")
            : new SolidColorBrush(WpfColor.FromArgb(18, 232, 255, 246));
        MuteToggleBtn.BorderBrush = snap.PcMuted
            ? AmberBrush
            : (WpfBrush)FindResource("BrushSpecularBorder");

        // Status Beacon, Pulse & Badge
        WpfBrush dotBrush = snap.IndicatorState switch
        {
            MicIndicatorState.Live => BrandBrush,
            MicIndicatorState.Standby => SageBrush,
            MicIndicatorState.PausedYielded or MicIndicatorState.Muted => AmberBrush,
            MicIndicatorState.Error => CrimsonBrush,
            _ => MutedBrush
        };
        HeroStatusDot.Fill = dotBrush;
        HeroPulseRing.Fill = dotBrush;
        HeroBadgeText.Foreground = dotBrush;
        SetPulseActive(snap.IndicatorState == MicIndicatorState.Live);

        HeroBadgeText.Text = snap.IndicatorState switch
        {
            MicIndicatorState.Live => "LIVE STREAMING",
            MicIndicatorState.Standby => "STANDBY · MIC FREE",
            MicIndicatorState.PausedYielded => "PAUSED · YIELDED",
            MicIndicatorState.Muted => "MICROPHONE MUTED",
            MicIndicatorState.Error => "ATTENTION NEEDED",
            MicIndicatorState.MasterOff => "POWER OFF",
            _ => "READY · LISTENING"
        };

        MainStatusText.Text = snap.IndicatorState switch
        {
            MicIndicatorState.Live => string.IsNullOrWhiteSpace(snap.ActivePhoneName) ? "Live Audio" : snap.ActivePhoneName,
            MicIndicatorState.Standby => string.IsNullOrWhiteSpace(snap.ActivePhoneName) ? "Phone Ready" : $"{snap.ActivePhoneName} Ready",
            MicIndicatorState.MasterOff => "BrokenMic Disconnected",
            _ => snap.StatusText
        };

        MainSubStatusText.Text = snap.IndicatorState switch
        {
            MicIndicatorState.MasterOff => "Click ON or press Ctrl+Alt+P anywhere in Windows.",
            MicIndicatorState.Live => $"48 kHz {snap.ActiveCodec} raw voice → {(string.IsNullOrWhiteSpace(snap.ActiveWindowsApp) ? "Always On" : snap.ActiveWindowsApp)}",
            MicIndicatorState.Standby => "Phone mic is completely closed & free for calls / Messenger.",
            MicIndicatorState.PausedYielded => "Phone yielded mic to another Android app — auto-resumes when done.",
            MicIndicatorState.Muted => "Press Ctrl+Alt+M or click Unmute to resume mic audio.",
            MicIndicatorState.Error => string.IsNullOrWhiteSpace(snap.ErrorText) ? "Check phone connection or toggle BrokenMic ON on Android." : snap.ErrorText,
            _ => "Listening over USB · Wi-Fi · Tailscale · Bluetooth"
        };

        DbReadoutText.Text = snap.IndicatorState == MicIndicatorState.Live ? $"{snap.DbFs:F1} dB" : "-96.0 dB";

        // Feed 28 visualizer bar targets from 10-band spectrum + smooth symmetric bell curve
        var src = snap.SpectrumBars;
        bool isLive = snap.IndicatorState == MicIndicatorState.Live;
        for (int i = 0; i < _visTarget.Length; i++)
        {
            if (!isLive || src.Length == 0)
            {
                _visTarget[i] = 0.08;
            }
            else
            {
                double pos = (double)i / (_visTarget.Length - 1) * (src.Length - 1);
                int idx0 = (int)pos;
                int idx1 = Math.Min(idx0 + 1, src.Length - 1);
                double frac = pos - idx0;
                double val = src[idx0] * (1.0 - frac) + src[idx1] * frac;
                double centerWeight = 1.0 - Math.Abs((i - 13.5) / 13.5) * 0.42;
                _visTarget[i] = Math.Clamp(0.10 + val * centerWeight * 1.15, 0.08, 1.0);
            }
        }

        // Telemetry Wells
        MetricTransport.Text = snap.MasterEnabled && snap.ActiveTransport != TransportKind.None
            ? ProtocolConstants.TransportShortName(snap.ActiveTransport)
            : "—";
        MetricRtt.Text = snap.RttMs > 0 ? $"{snap.RttMs:F1} ms" : "—";
        MetricJitter.Text = snap.PacketsReceived > 0 ? $"{snap.JitterMs:F1} ms" : "—";
        MetricLoss.Text = snap.PacketsReceived > 0 ? $"{snap.PacketLossPct:F1}%" : "—";
        CodecPerfText.Text = snap.PacketsReceived > 0
            ? $"DEC {snap.DecodeMs:F2}ms · ENC {snap.PhoneEncodeUs / 1000.0:F2}ms"
            : "";

        SyncPhonesList(snap.ConnectedPhones);
        UpdateNetInfoLabel();
    }

    private void StepVisualizerFrame()
    {
        bool isLive = _lastIndicatorState == MicIndicatorState.Live;
        for (int i = 0; i < _visBars.Length; i++)
        {
            double target = _visTarget[i];
            double cur = _visDisplay[i];
            double alpha = target > cur ? 0.36 : 0.14;
            cur += (target - cur) * alpha;
            _visDisplay[i] = cur;

            _visBars[i].Height = Math.Max(4, cur * 33.0);
            _visBars[i].Fill = !isLive
                ? IdleBarBrush
                : (cur > 0.72 ? BrandBrush : SageBrush);
        }
    }

    /// <summary>
    /// Updates connected phone cards IN PLACE so telemetry ticks (every 150ms) never destroy
    /// Use Now / Set Primary buttons mid-click between MouseDown and MouseUp.
    /// </summary>
    private void SyncPhonesList(List<ConnectedPhoneInfo> phones)
    {
        NoPhonesHint.Visibility = phones.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var presentIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var phone in phones)
            presentIds.Add(phone.DeviceId);

        // Remove only phones that actually disconnected
        var staleIds = _phoneCards.Keys.Where(id => !presentIds.Contains(id)).ToList();
        foreach (var id in staleIds)
        {
            PhonesListPanel.Children.Remove(_phoneCards[id].Card);
            _phoneCards.Remove(id);
        }

        var brandSoft = (WpfBrush)FindResource("BrushBrandSoft");
        var wellRecessed = (WpfBrush)FindResource("BrushWellRecessed");
        var brandBorder = (WpfBrush)FindResource("BrushBrandBorder");
        var hairline = (WpfBrush)FindResource("BrushHairline");
        var sageSoft = (WpfBrush)FindResource("BrushSageSoft");
        var inactiveIconBg = new SolidColorBrush(WpfColor.FromArgb(20, 232, 255, 246));
        var inactiveBadgeBg = new SolidColorBrush(WpfColor.FromArgb(18, 250, 248, 245));

        foreach (var phone in phones)
        {
            if (!_phoneCards.TryGetValue(phone.DeviceId, out var view))
            {
                view = CreatePhoneCardView(phone.DeviceId);
                _phoneCards[phone.DeviceId] = view;
                PhonesListPanel.Children.Add(view.Card);
            }

            view.Card.Background = phone.IsActive ? brandSoft : wellRecessed;
            view.Card.BorderBrush = phone.IsActive ? brandBorder : hairline;

            view.IconBox.Background = phone.IsActive ? BrandBrush : inactiveIconBg;
            view.IconGlyph.Text = phone.IsActive ? "●" : "○";
            view.IconGlyph.Foreground = phone.IsActive ? OnBrandBrush : MutedBrush;

            view.NameText.Text = phone.DeviceName;
            view.StatusBadge.Background = phone.IsActive ? sageSoft : inactiveBadgeBg;
            view.StatusBadgeText.Text = phone.IsActive ? "ACTIVE" : "STANDBY";
            view.StatusBadgeText.Foreground = phone.IsActive ? SageBrush : MutedBrush;

            string bat = phone.BatteryPct >= 0 ? $" · {phone.BatteryPct}%" : "";
            string yieldTxt = phone.IsYielded ? $" · Yielded ({phone.YieldedBy})" : "";
            view.MetaText.Text = $"{ProtocolConstants.TransportShortName(phone.Transport)} · {phone.RttMs:F0} ms{bat}{yieldTxt}";

            view.UseNowBtn.Visibility = phone.IsActive ? Visibility.Collapsed : Visibility.Visible;
            view.PrimaryBadge.Visibility = phone.IsPrimary ? Visibility.Visible : Visibility.Collapsed;
            view.SetPrimaryBtn.Visibility = phone.IsPrimary ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private PhoneCardView CreatePhoneCardView(string deviceId)
    {
        var card = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(11, 9, 11, 9),
            Margin = new Thickness(0, 0, 0, 6)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconGlyph = new TextBlock
        {
            FontSize = 11,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var iconBox = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(9),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            Child = iconGlyph
        };
        Grid.SetColumn(iconBox, 0);
        grid.Children.Add(iconBox);

        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var titleRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        var nameText = new TextBlock
        {
            Foreground = (WpfBrush)FindResource("BrushTextPrimary"),
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        titleRow.Children.Add(nameText);

        var statusBadgeText = new TextBlock
        {
            FontFamily = (System.Windows.Media.FontFamily)FindResource("FontMono"),
            FontSize = 9,
            FontWeight = FontWeights.SemiBold
        };
        var statusBadge = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 1.5, 6, 1.5),
            Margin = new Thickness(7, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = statusBadgeText
        };
        titleRow.Children.Add(statusBadge);
        mid.Children.Add(titleRow);

        var metaText = new TextBlock
        {
            FontFamily = (System.Windows.Media.FontFamily)FindResource("FontMono"),
            Foreground = (WpfBrush)FindResource("BrushTextSecondary"),
            FontSize = 10.5,
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        mid.Children.Add(metaText);
        Grid.SetColumn(mid, 1);
        grid.Children.Add(mid);

        var right = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var useBtn = new System.Windows.Controls.Button
        {
            Content = "Use Now",
            ToolTip = "Switch active microphone immediately to this phone",
            Style = (Style)FindResource("PebbleSecondaryBtn"),
            Padding = new Thickness(10, 4, 10, 4),
            Margin = new Thickness(4, 0, 0, 0)
        };
        useBtn.Click += (_, _) =>
        {
            _orchestrator.SwitchActivePhone(deviceId);
            UpdateFromSnapshot(_orchestrator.GetSnapshot());
        };
        right.Children.Add(useBtn);

        var primaryBadge = new TextBlock
        {
            Text = "★ Primary",
            FontFamily = (System.Windows.Media.FontFamily)FindResource("FontMono"),
            FontSize = 10.5,
            Foreground = BrandBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        right.Children.Add(primaryBadge);

        var setPrimaryBtn = new System.Windows.Controls.Button
        {
            Content = "☆ Primary",
            ToolTip = "Set as preferred primary phone and switch to it now",
            Style = (Style)FindResource("PebbleSecondaryBtn"),
            Padding = new Thickness(9, 4, 9, 4),
            Margin = new Thickness(6, 0, 0, 0)
        };
        setPrimaryBtn.Click += (_, _) =>
        {
            _orchestrator.SetPrimaryPhone(deviceId);
            UpdateFromSnapshot(_orchestrator.GetSnapshot());
        };
        right.Children.Add(setPrimaryBtn);

        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        card.Child = grid;

        return new PhoneCardView
        {
            Card = card,
            IconBox = iconBox,
            IconGlyph = iconGlyph,
            NameText = nameText,
            StatusBadge = statusBadge,
            StatusBadgeText = statusBadgeText,
            MetaText = metaText,
            UseNowBtn = useBtn,
            PrimaryBadge = primaryBadge,
            SetPrimaryBtn = setPrimaryBtn
        };
    }

    private void SafeRefreshVirtualMicStatus()
    {
        try { RefreshVirtualMicStatus(); }
        catch { }
    }

    private void RefreshVirtualMicStatus()
    {
        var health = VirtualCableHelper.GetVirtualMicHealth();
        VbCableBanner.Visibility = health.DriverInstalled ? Visibility.Collapsed : Visibility.Visible;
        SpeakerWarnBanner.Visibility = health.WindowsDefaultOutputHijacked ? Visibility.Visible : Visibility.Collapsed;

        VirtualMicTitleText.Text = health.DriverInstalled
            ? (health.RenamedToBrokenMic ? "Broken Mic" : health.CaptureFriendlyName)
            : "Virtual Mic Driver Missing";
        AudioTabMicNameText.Text = health.DriverInstalled
            ? health.CaptureFriendlyName
            : "Not installed yet — click Install above";

        DefaultInputPill.Visibility = health.DriverInstalled ? Visibility.Visible : Visibility.Collapsed;
        DefaultInputPillText.Text = health.IsDefaultInput ? "DEFAULT INPUT" : "SET AS DEFAULT";
        DefaultInputPill.Background = health.IsDefaultInput
            ? (WpfBrush)FindResource("BrushSageSoft")
            : (WpfBrush)FindResource("BrushAmberSoft");
        DefaultInputPillText.Foreground = health.IsDefaultInput ? SageBrush : AmberBrush;

        VirtualMicStatusText.Text = health.DriverInstalled
            ? (health.IsDefaultInput
                ? "Input-only · Laptop speakers & earbuds stay untouched"
                : "Select it under Windows Sound Settings → Input")
            : "Install VB-CABLE once to expose 'Broken Mic' to Windows apps";

        var showRename = (health.DriverInstalled && !health.RenamedToBrokenMic)
            ? Visibility.Visible
            : Visibility.Collapsed;
        RenameMicBtn.Visibility = showRename;
        RenameMicBtnAudioTab.Visibility = showRename;
    }

    private void UpdateRawVoiceBadge()
    {
        bool raw = HighPassCheck.IsChecked != true && NoiseGateCheck.IsChecked != true;
        RawSignalPillText.Text = raw ? "● RAW CLEAN VOICE" : "● OPTIONAL FILTER ON";
        RawSignalPill.Background = raw
            ? (WpfBrush)FindResource("BrushSageSoft")
            : (WpfBrush)FindResource("BrushBrandSoft");
        RawSignalPillText.Foreground = raw ? SageBrush : BrandBrush;
    }

    /// <summary>
    /// Preloads QRCoder.dll while the launching executable is guaranteed present on disk,
    /// preventing single-file FileNotFoundException if the exe is later moved while running.
    /// </summary>
    public static void PreloadQrAssembly()
    {
        try { _ = TryRenderQrPngBytes("{\"preload\":true}"); }
        catch { }
    }

    /// <summary>
    /// Isolated with NoInlining so a missing/unreachable QRCoder.dll can never trigger a JIT
    /// FileNotFoundException inside MainWindow_Loaded or NavTab_Changed.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[]? TryRenderQrPngBytes(string payloadJson)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(payloadJson, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(data);
        // Deep obsidian modules on soft mint-white background (#070D11 on #EFFBF5)
        return png.GetGraphic(8, [0x07, 0x0D, 0x11, 0xFF], [0xEF, 0xFB, 0xF5, 0xFF], drawQuietZones: false);
    }

    private void TriggerRefreshNetworkAndQr()
    {
        if (Interlocked.CompareExchange(ref _netRefreshRunning, 1, 0) != 0)
            return;

        bool needsInitialQr = QrImage.Source == null;
        string lastPayload = _lastQrPayload;

        _ = Task.Run(() =>
        {
            string json = "";
            byte[]? qrBytes = null;
            bool qrChanged = false;
            try
            {
                json = _orchestrator.BuildPairingPayloadJson();
                if (!string.Equals(json, lastPayload, StringComparison.Ordinal) || needsInitialQr)
                {
                    qrChanged = true;
                    try
                    {
                        qrBytes = TryRenderQrPngBytes(json);
                    }
                    catch
                    {
                        qrBytes = null;
                    }
                }
            }
            catch { }
            finally
            {
                Interlocked.Exchange(ref _netRefreshRunning, 0);
            }

            Dispatcher.BeginInvoke(() =>
            {
                UpdateNetInfoLabel();
                if (!qrChanged) return;

                if (qrBytes != null && qrBytes.Length > 0)
                {
                    try
                    {
                        var img = new BitmapImage();
                        using (var ms = new MemoryStream(qrBytes))
                        {
                            img.BeginInit();
                            img.CacheOption = BitmapCacheOption.OnLoad;
                            img.StreamSource = ms;
                            img.EndInit();
                            img.Freeze();
                        }
                        QrImage.Source = img;
                        QrImage.Visibility = Visibility.Visible;
                        QrFallbackText.Visibility = Visibility.Collapsed;
                        _lastQrPayload = json;
                        return;
                    }
                    catch { }
                }

                if (QrImage.Source == null)
                {
                    QrImage.Visibility = Visibility.Collapsed;
                    QrFallbackText.Visibility = Visibility.Visible;
                }
            });
        });
    }

    private void UpdateNetInfoLabel()
    {
        string lan = string.IsNullOrWhiteSpace(_orchestrator.CurrentLanIp) ? "(not found)" : _orchestrator.CurrentLanIp;
        string ts = string.IsNullOrWhiteSpace(_orchestrator.CurrentTailscaleIp) ? "(sign in to Tailscale)" : _orchestrator.CurrentTailscaleIp;
        string btMac = string.IsNullOrWhiteSpace(_orchestrator.CurrentBtMac) ? "(unknown)" : _orchestrator.CurrentBtMac;
        NetInfoText.Text =
            $"LAN Wi-Fi  {lan}:{_orchestrator.Config.UdpPort}\n" +
            $"Tailscale  {ts}\n" +
            $"USB ADB    tcp:{_orchestrator.Config.TcpPort} (auto)\n" +
            $"BT MAC     {btMac}";
    }

    private void MasterPowerBtn_Click(object sender, RoutedEventArgs e)
    {
        bool next = !_orchestrator.MasterEnabled;
        _orchestrator.SetMasterEnabled(next);
        _quickBanner(next ? "BrokenMic ON" : "BrokenMic OFF",
            next ? "Ready in Standby · Ctrl+Alt+P" : "Phone mic disconnected · Ctrl+Alt+P",
            next ? MicIndicatorState.Standby : MicIndicatorState.MasterOff);
    }

    private void MuteToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        bool next = !_orchestrator.PcMuted;
        _orchestrator.SetPcMuted(next);
    }

    private void CaptureMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        _orchestrator.SetCaptureMode(ModeAlwaysRadio.IsChecked == true
            ? CaptureMode.AlwaysActive
            : CaptureMode.AutoOnDemand);
    }

    private void ResetGainBtn_Click(object sender, RoutedEventArgs e)
    {
        GainSlider.Value = 1.0;
        ApplyDspSettingsFromUi(saveImmediately: true);
    }

    private void GainSlider_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_loadingUi) return;
        ApplyDspSettingsFromUi(saveImmediately: true);
    }

    private void DspSetting_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        bool isSliderDrag = ReferenceEquals(sender, GainSlider);
        ApplyDspSettingsFromUi(saveImmediately: !isSliderDrag);
    }

    private void ApplyDspSettingsFromUi(bool saveImmediately)
    {
        float gain = MathF.Round(
            Math.Clamp((float)GainSlider.Value, (float)GainSlider.Minimum, (float)GainSlider.Maximum),
            1);
        _orchestrator.Config.InputGain = gain;
        GainValueText.Text = $"{gain:F1}x";
        _orchestrator.Config.EnableNoiseSuppression = false;
        _orchestrator.Config.EnableHighPassFilter = HighPassCheck.IsChecked == true;
        _orchestrator.Config.EnableNoiseGate = NoiseGateCheck.IsChecked == true;
        _orchestrator.ApplyDspConfig();
        UpdateRawVoiceBadge();

        if (saveImmediately)
        {
            _configSaveTimer.Stop();
            _configDirty = false;
            _orchestrator.Config.Save();
        }
        else
        {
            _configDirty = true;
            _configSaveTimer.Stop();
            _configSaveTimer.Start();
        }
    }

    private void FlushPendingConfigSave()
    {
        _configSaveTimer.Stop();
        if (!_configDirty) return;
        _configDirty = false;
        _orchestrator.Config.Save();
    }

    private void UiPref_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        _orchestrator.Config.EnableFloatingHud = HudEnabledCheck.IsChecked == true;
        _orchestrator.Config.DockNearTray = DockNearTrayCheck.IsChecked == true;
        _orchestrator.Config.StartWithWindows = StartWithWinCheck.IsChecked == true;
        _orchestrator.Config.AutoStartInitialized = true;
        _orchestrator.Config.Save();
        NativeMethods.SetStartWithWindows(_orchestrator.Config.StartWithWindows);
        PositionWindowForDisplay();
    }

    private void StartMenuPin_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        bool enable = StartMenuPinCheck.IsChecked == true;
        bool ok = NativeMethods.SetStartMenuShortcut(enable);
        if (ok)
        {
            _toast("BrokenMic", enable ? "Pinned to Windows Start Menu — press Win and type BrokenMic!" : "Removed Start Menu shortcut.", false);
        }
        else
        {
            _loadingUi = true;
            StartMenuPinCheck.IsChecked = !enable;
            _loadingUi = false;
            _toast("BrokenMic", "Could not update Start Menu shortcut.", true);
        }
    }

    private async void RenameMicBtn_Click(object sender, RoutedEventArgs e)
    {
        RenameMicBtn.IsEnabled = false;
        RenameMicBtnAudioTab.IsEnabled = false;
        var (ok, msg) = await Task.Run(() => VirtualCableHelper.RenameVirtualMicToBrokenMic());
        if (ok)
        {
            await Task.Delay(400);
            _orchestrator.ReinitializeVirtualMic();
        }
        RefreshVirtualMicStatus();
        _toast("BrokenMic", msg, !ok);
        RenameMicBtn.IsEnabled = true;
        RenameMicBtnAudioTab.IsEnabled = true;
    }

    private async void InstallVbCableBtn_Click(object sender, RoutedEventArgs e)
    {
        InstallVbCableBtn.IsEnabled = false;
        VbCableBannerDetail.Text = "Downloading official VB-CABLE driver package...";
        var (ok, msg) = await VirtualCableHelper.DownloadAndLaunchVbCableInstallerAsync();
        VbCableBannerDetail.Text = msg;
        _toast("Virtual Mic Driver", msg, !ok);
        InstallVbCableBtn.IsEnabled = true;
    }

    private void RefreshNetBtn_Click(object sender, RoutedEventArgs e)
    {
        SafeRefreshVirtualMicStatus();
        _lastQrPayload = "";
        TriggerRefreshNetworkAndQr();
    }

    private void CopyPairingBtn_Click(object sender, RoutedEventArgs e)
    {
        string json = _orchestrator.BuildPairingPayloadJson();
        bool copied = TryCopyToClipboardSafe(json);
        if (copied)
        {
            CopyPairingBtn.Content = "Copied ✓";
            _toast("BrokenMic", "Pairing info copied to clipboard.", false);
            _ = Task.Delay(1800).ContinueWith(_ => Dispatcher.BeginInvoke(() => CopyPairingBtn.Content = "Copy Pairing Info"));
        }
        else
        {
            _toast("BrokenMic", "Clipboard busy by another app — please click again.", true);
        }
    }

    /// <summary>Safe WPF clipboard copy with retry loop so CLIPBRD_E_CANT_OPEN (0x800401D0) never crashes the app.</summary>
    private static bool TryCopyToClipboardSafe(string text)
    {
        for (int attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                System.Windows.Clipboard.SetDataObject(text, false);
                return true;
            }
            catch
            {
                try
                {
                    System.Windows.Forms.Clipboard.SetText(text);
                    return true;
                }
                catch
                {
                    Thread.Sleep(25);
                }
            }
        }
        return false;
    }

    private void OpenBtSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); }
        catch { }
    }

    private void OpenSoundSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true }); }
        catch { }
    }
}
