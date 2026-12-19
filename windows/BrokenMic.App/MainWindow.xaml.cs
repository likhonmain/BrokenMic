using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrokenMic.App.Services;
using BrokenMic.Core.Audio;
using BrokenMic.Core.Protocol;
using BrokenMic.Core.Transports;
using QRCoder;
using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfColorConverter = System.Windows.Media.ColorConverter;
using WpfRect = System.Windows.Shapes.Rectangle;

namespace BrokenMic.App;

public partial class MainWindow : Window
{
    public const string GitHubRepoUrl = "https://github.com/likhonmain/BrokenMic";

    private readonly TransportOrchestrator _orchestrator;
    private readonly ThemeManager _themeManager;
    private readonly Action<string, string, bool> _toast;
    private readonly Action<string, string, MicIndicatorState> _quickBanner;
    private readonly Action _exitApp;

    private readonly WpfRect[] _visBars = new WpfRect[30];
    private readonly double[] _visDisplay = new double[30];
    private readonly double[] _visTarget = new double[30];
    private readonly DispatcherTimer _animTimer;
    private readonly DispatcherTimer _configSaveTimer;
    private readonly DispatcherTimer _boundsSaveTimer;
    private readonly Dictionary<string, PhoneCardView> _phoneCards = new(StringComparer.Ordinal);

    // Persistent Apple-style Sliding Segmented Controls (single gliding thumb — never recreated on click!)
    private SlidingSegmentedControl<CaptureMode>? _segCaptureMode;
    private SlidingSegmentedControl<string>? _segFont;

    private bool _loadingUi = true;
    private bool _allowClose;
    private bool _configDirty;
    private bool _hasInitializedBounds;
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
        public required WpfButton UseNowBtn { get; init; }
        public required TextBlock PrimaryBadge { get; init; }
        public required WpfButton SetPrimaryBtn { get; init; }
    }

    public MainWindow(
        TransportOrchestrator orchestrator,
        ThemeManager themeManager,
        Action<string, string, bool> toast,
        Action<string, string, MicIndicatorState> quickBanner,
        Action exitApp)
    {
        InitializeComponent();
        _orchestrator = orchestrator;
        _themeManager = themeManager;
        _toast = toast;
        _quickBanner = quickBanner;
        _exitApp = exitApp;

        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        if (ver != null)
        {
            SidebarVersionText.Text = $"v{ver.Major}.{ver.Minor}";
            AboutVersionText.Text = $"v{ver.Major}.{ver.Minor}.{ver.Build} · Zero-Touch Wireless Phone Microphone for Windows";
        }

        BuildVisualizerBars();
        BuildPulseStoryboard();
        InitSlidingSegmentedControls();
        BuildAppearanceControls();

        _animTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _animTimer.Tick += (_, _) => StepVisualizerFrame();

        _configSaveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _configSaveTimer.Tick += (_, _) => FlushPendingConfigSave();

        _boundsSaveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(400)
        };
        _boundsSaveTimer.Tick += (_, _) =>
        {
            _boundsSaveTimer.Stop();
            PersistCurrentWindowBounds();
        };

        Loaded += MainWindow_Loaded;
        SourceInitialized += (_, _) => ApplyNativeChromeTheme();
        _themeManager.ThemeApplied += () => Dispatcher.BeginInvoke(() =>
        {
            ApplyNativeChromeTheme();
            BuildAppearanceControls();
            UpdateRawVoiceBadge();
            SafeRefreshVirtualMicStatus();
            UpdateFromSnapshot(_orchestrator.GetSnapshot());
        });

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                _animTimer.Start();
            }
            else
            {
                _animTimer.Stop();
                FlushPendingConfigSave();
            }
        };
    }

    private void ApplyNativeChromeTheme()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
            NativeMethods.ApplyNativeWindowFrame(hwnd, _themeManager.IsCurrentlyLight, _themeManager.CurrentBorderColorRef);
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
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            };
            bar.SetResourceReference(Shape.FillProperty, "BrushHairline");
            _visBars[i] = bar;
            _visDisplay[i] = 0.08;
            _visTarget[i] = 0.08;
            VisualizerGrid.Children.Add(bar);
        }
    }

    private void InitSlidingSegmentedControls()
    {
        _segCaptureMode = new SlidingSegmentedControl<CaptureMode>(
            new[]
            {
                (CaptureMode.AutoOnDemand, "Auto On-Demand"),
                (CaptureMode.AlwaysActive, "Always Active")
            },
            mode =>
            {
                if (_loadingUi) return;
                _orchestrator.SetCaptureMode(mode);
            });
        CaptureModeHost.Children.Clear();
        CaptureModeHost.Children.Add(_segCaptureMode.Root);

        _segFont = new SlidingSegmentedControl<string>(
            ThemeManager.Fonts.Select(f => (f.Id, f.Name)).ToArray(),
            fontId =>
            {
                if (_loadingUi) return;
                _orchestrator.Config.FontId = fontId;
                _orchestrator.Config.Save();
                _themeManager.ApplyFromConfig(_orchestrator.Config);
            },
            StringComparer.OrdinalIgnoreCase);
        FontPresetsHost.Children.Clear();
        FontPresetsHost.Children.Add(_segFont.Root);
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

    public void EnsureInitialPosition()
    {
        if (_hasInitializedBounds) return;
        _hasInitializedBounds = true;

        var wa = SystemParameters.WorkArea;
        var cfg = _orchestrator.Config;

        double targetW = cfg.WindowWidth is double cw && cw >= MinWidth ? cw : 860;
        double targetH = cfg.WindowHeight is double ch && ch >= MinHeight ? ch : 620;
        Width = Math.Clamp(targetW, MinWidth, Math.Max(MinWidth, wa.Width - 32));
        Height = Math.Clamp(targetH, MinHeight, Math.Max(MinHeight, wa.Height - 36));

        if (!cfg.DockNearTray && cfg.WindowLeft.HasValue && cfg.WindowTop.HasValue &&
            IsPointOnVirtualScreen(cfg.WindowLeft.Value, cfg.WindowTop.Value, Width, Height))
        {
            Left = cfg.WindowLeft.Value;
            Top = cfg.WindowTop.Value;
        }
        else
        {
            PositionWindowForDisplay();
        }

        if (cfg.WindowMaximized)
            WindowState = WindowState.Maximized;
        UpdateMaximizeChromeState();
    }

    private static bool IsPointOnVirtualScreen(double left, double top, double width, double height)
    {
        double vsLeft = SystemParameters.VirtualScreenLeft;
        double vsTop = SystemParameters.VirtualScreenTop;
        double vsRight = vsLeft + SystemParameters.VirtualScreenWidth;
        double vsBottom = vsTop + SystemParameters.VirtualScreenHeight;
        return left + width > vsLeft + 60 && left < vsRight - 60
            && top + 40 > vsTop && top < vsBottom - 60;
    }

    public void PositionWindowForDisplay()
    {
        var wa = SystemParameters.WorkArea;
        Width = Math.Clamp(Width, MinWidth, Math.Max(MinWidth, wa.Width - 32));
        Height = Math.Clamp(Height, MinHeight, Math.Max(MinHeight, wa.Height - 36));
        if (_orchestrator.Config.DockNearTray)
        {
            Left = Math.Max(wa.Left + 10, wa.Right - Width - 10);
            Top = Math.Max(wa.Top + 10, wa.Bottom - Height - 10);
        }
        else
        {
            Left = wa.Left + Math.Max(0, (wa.Width - Width) / 2);
            Top = wa.Top + Math.Max(0, (wa.Height - Height) / 2);
        }
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        UpdateMaximizeChromeState();
        if (_hasInitializedBounds && WindowState != WindowState.Minimized)
        {
            _orchestrator.Config.WindowMaximized = WindowState == WindowState.Maximized;
            _boundsSaveTimer.Stop();
            _boundsSaveTimer.Start();
        }
    }

    private void UpdateMaximizeChromeState()
    {
        bool maximized = WindowState == WindowState.Maximized;
        RootFrame.Margin = maximized ? new Thickness(7) : new Thickness(0);
        MaximizeIconPath.Data = Geometry.Parse(maximized
            ? "M7,4 H19 V16 M5,8 H16 V19 H5 Z"
            : "M5,5 H19 V19 H5 Z");
        MaximizeRestoreBtn.ToolTip = maximized ? "Restore Down" : "Maximize";
    }

    private void Window_BoundsChanged(object? sender, EventArgs e)
    {
        if (!_hasInitializedBounds || !IsVisible || WindowState != WindowState.Normal) return;
        _boundsSaveTimer.Stop();
        _boundsSaveTimer.Start();
    }

    private void PersistCurrentWindowBounds()
    {
        if (!_hasInitializedBounds) return;
        var cfg = _orchestrator.Config;
        if (WindowState == WindowState.Normal && !double.IsNaN(Left) && !double.IsNaN(Top) && ActualWidth >= MinWidth && ActualHeight >= MinHeight)
        {
            cfg.WindowLeft = Left;
            cfg.WindowTop = Top;
            cfg.WindowWidth = ActualWidth;
            cfg.WindowHeight = ActualHeight;
        }
        if (WindowState != WindowState.Minimized)
            cfg.WindowMaximized = WindowState == WindowState.Maximized;
        cfg.Save();
    }

    public void SelectTabByName(string name)
    {
        switch ((name ?? "").Trim().ToLowerInvariant())
        {
            case "audio": case "dsp": TabAudio.IsChecked = true; break;
            case "connect": case "pair": TabConnect.IsChecked = true; break;
            case "settings": case "appearance": case "system": TabSettings.IsChecked = true; break;
            default: TabLive.IsChecked = true; break;
        }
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

            MasterPowerToggle.IsChecked = cfg.MasterEnabled;
            _segCaptureMode?.SetSelected(cfg.CaptureMode, animate: false);
            _segFont?.SetSelected(cfg.FontId, animate: false);
            GainSlider.Value = clampedGain;
            GainValueText.Text = $"{clampedGain:F1}x";
            HighPassCheck.IsChecked = cfg.EnableHighPassFilter;
            NoiseGateCheck.IsChecked = cfg.EnableNoiseGate;
            HudEnabledCheck.IsChecked = cfg.EnableFloatingHud;
            CloseToTrayCheck.IsChecked = cfg.CloseToTray;
            DockNearTrayCheck.IsChecked = cfg.DockNearTray;
            StartWithWinCheck.IsChecked = cfg.StartWithWindows;
            StartMenuPinCheck.IsChecked = NativeMethods.IsStartMenuShortcutPresent();

            BuildAppearanceControls();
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
        _boundsSaveTimer.Stop();
        PersistCurrentWindowBounds();
        FlushPendingConfigSave();
        _allowClose = true;
        _animTimer.Stop();
        Close();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _boundsSaveTimer.Stop();
        PersistCurrentWindowBounds();
        FlushPendingConfigSave();
        if (!_allowClose)
        {
            e.Cancel = true;
            if (_orchestrator.Config.CloseToTray)
                Hide();
            else
                _exitApp();
        }
    }

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeRestoreBtn_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

    private void NavTab_Checked(object sender, RoutedEventArgs e)
    {
        if (PanelLive == null) return;

        PanelLive.Visibility = TabLive.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelAudio.Visibility = TabAudio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelConnect.Visibility = TabConnect.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelSettings.Visibility = TabSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        BodyScrollViewer?.ScrollToTop();

        UIElement activePanel = PanelLive;
        if (TabAudio.IsChecked == true)
        {
            ToolbarTitleText.Text = "Audio & DSP";
            activePanel = PanelAudio;
            SafeRefreshVirtualMicStatus();
        }
        else if (TabConnect.IsChecked == true)
        {
            ToolbarTitleText.Text = "Connect";
            activePanel = PanelConnect;
            UpdateNetInfoLabel();
            TriggerRefreshNetworkAndQr();
        }
        else if (TabSettings.IsChecked == true)
        {
            ToolbarTitleText.Text = "Settings";
            activePanel = PanelSettings;
            bool prev = _loadingUi;
            _loadingUi = true;
            try
            {
                StartMenuPinCheck.IsChecked = NativeMethods.IsStartMenuShortcutPresent();
            }
            finally
            {
                _loadingUi = prev;
            }
        }
        else
        {
            ToolbarTitleText.Text = "Live Mic";
            activePanel = PanelLive;
        }

        AnimatePanelIn(activePanel);
    }

    private static void AnimatePanelIn(UIElement panel)
    {
        try
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
            if (panel.RenderTransform is TranslateTransform tx)
            {
                tx.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10.0, 0.0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
            }
        }
        catch { }
    }

    public void UpdateFromSnapshot(LiveTelemetrySnapshot snap)
    {
        _lastIndicatorState = snap.IndicatorState;

        bool prev = _loadingUi;
        _loadingUi = true;
        MasterPowerToggle.IsChecked = snap.MasterEnabled;
        _segCaptureMode?.SetSelected(_orchestrator.Config.CaptureMode, animate: IsVisible);
        _loadingUi = prev;

        bool connected = !string.IsNullOrWhiteSpace(snap.ActivePhoneId);
        string tShort = ProtocolConstants.TransportShortName(snap.ActiveTransport);

        // Toolbar Status Pill + Sidebar Mini Phone Card
        HeaderStatusText.Text = !snap.MasterEnabled
            ? "Power Off"
            : connected ? $"{snap.ActivePhoneName} · {tShort} {snap.RttMs:F0}ms" : "Waiting for phone";

        string dotKey = snap.IndicatorState switch
        {
            MicIndicatorState.Live => "BrushCrimson",
            MicIndicatorState.Standby => "BrushGreen",
            MicIndicatorState.PausedYielded or MicIndicatorState.Muted => "BrushAmber",
            MicIndicatorState.Error => "BrushCrimson",
            _ => "BrushTextMuted"
        };
        HeaderStatusDot.SetResourceReference(Shape.FillProperty, dotKey);

        SidebarPhoneDot.SetResourceReference(Shape.FillProperty, connected ? "BrushGreen" : "BrushTextMuted");
        SidebarPhoneName.Text = connected ? snap.ActivePhoneName : "No Phone Linked";
        SidebarPhoneSub.Text = !snap.MasterEnabled
            ? "Power paused"
            : connected ? $"{tShort} · {snap.RttMs:F0} ms" : "Waiting for phone…";
        SidebarMicLiveDot.Visibility = snap.IndicatorState == MicIndicatorState.Live ? Visibility.Visible : Visibility.Collapsed;

        // Mute Button (dynamic resource references so live Light/Dark switch repaints immediately)
        MuteToggleLabel.Text = snap.PcMuted ? "Unmute" : "Mute";
        MuteToggleBtn.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty,
            snap.PcMuted ? "BrushAmberSoft" : "BrushSurfaceRaised");
        MuteToggleBtn.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty,
            snap.PcMuted ? "BrushAmberText" : "BrushTextPrimary");
        MuteToggleBtn.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty,
            snap.PcMuted ? "BrushAmberBorder" : "BrushHairline");

        // Hero Status Beacon & Pulse
        string heroColorKey = snap.IndicatorState switch
        {
            MicIndicatorState.Live => "BrushCrimson",
            MicIndicatorState.Standby => "BrushGreen",
            MicIndicatorState.PausedYielded or MicIndicatorState.Muted => "BrushAmber",
            MicIndicatorState.Error => "BrushCrimson",
            _ => "BrushTextMuted"
        };
        string heroBadgeTextKey = snap.IndicatorState switch
        {
            MicIndicatorState.Live => "BrushCrimsonText",
            MicIndicatorState.Standby => "BrushGreenText",
            MicIndicatorState.PausedYielded or MicIndicatorState.Muted => "BrushAmberText",
            MicIndicatorState.Error => "BrushCrimsonText",
            _ => "BrushBrandLink"
        };
        HeroStatusDot.SetResourceReference(Shape.FillProperty, heroColorKey);
        HeroPulseRing.SetResourceReference(Shape.FillProperty, heroColorKey);
        HeroBadgeText.SetResourceReference(TextBlock.ForegroundProperty, heroBadgeTextKey);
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
            MicIndicatorState.MasterOff => "Flip the top switch or press Ctrl+Alt+P anywhere in Windows.",
            MicIndicatorState.Live => $"48 kHz {snap.ActiveCodec} raw voice → {(string.IsNullOrWhiteSpace(snap.ActiveWindowsApp) ? "Always Active" : snap.ActiveWindowsApp)}",
            MicIndicatorState.Standby => "Phone mic is completely closed & free for calls / Messenger.",
            MicIndicatorState.PausedYielded => "Phone yielded mic to another Android app — auto-resumes when done.",
            MicIndicatorState.Muted => "Press Ctrl+Alt+M or click Unmute to resume mic audio.",
            MicIndicatorState.Error => string.IsNullOrWhiteSpace(snap.ErrorText) ? "Check phone connection or toggle BrokenMic ON on Android." : snap.ErrorText,
            _ => "Listening over USB · Wi-Fi · Tailscale · Bluetooth"
        };

        DbReadoutText.Text = snap.IndicatorState == MicIndicatorState.Live ? $"{snap.DbFs:F1} dB" : "-96.0 dB";

        // Feed 30 visualizer bar targets from 10-band spectrum + smooth symmetric bell curve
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
                double centerWeight = 1.0 - Math.Abs((i - 14.5) / 14.5) * 0.42;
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
        var redBrush = (WpfBrush)FindResource("BrushCrimson");
        var coralBrush = (WpfBrush)FindResource("BrushCoral");
        var dimBrush = (WpfBrush)FindResource("BrushHairline");

        for (int i = 0; i < _visBars.Length; i++)
        {
            double target = _visTarget[i];
            double cur = _visDisplay[i];
            double alpha = target > cur ? 0.36 : 0.14;
            cur += (target - cur) * alpha;
            _visDisplay[i] = cur;

            _visBars[i].Height = Math.Max(4, cur * 34.0);
            _visBars[i].Fill = !isLive
                ? dimBrush
                : (cur > 0.56 ? redBrush : coralBrush);
        }
    }

    /// <summary>
    /// Updates connected phone cards IN PLACE so telemetry ticks (every 150ms) never destroy
    /// Use Now / Set Primary buttons mid-click between MouseDown and MouseUp.
    /// Uses SetResourceReference so theme changes repaint immediately!
    /// </summary>
    private void SyncPhonesList(List<ConnectedPhoneInfo> phones)
    {
        NoPhonesHint.Visibility = phones.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var presentIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var phone in phones)
            presentIds.Add(phone.DeviceId);

        var staleIds = _phoneCards.Keys.Where(id => !presentIds.Contains(id)).ToList();
        foreach (var id in staleIds)
        {
            PhonesListPanel.Children.Remove(_phoneCards[id].Card);
            _phoneCards.Remove(id);
        }

        foreach (var phone in phones)
        {
            if (!_phoneCards.TryGetValue(phone.DeviceId, out var view))
            {
                view = CreatePhoneCardView(phone.DeviceId);
                _phoneCards[phone.DeviceId] = view;
                PhonesListPanel.Children.Add(view.Card);
            }

            view.Card.SetResourceReference(Border.BackgroundProperty, phone.IsActive ? "BrushBrandSoft" : "BrushWellRecessed");
            view.Card.SetResourceReference(Border.BorderBrushProperty, phone.IsActive ? "BrushBrandBorder" : "BrushHairline");

            view.IconBox.SetResourceReference(Border.BackgroundProperty, phone.IsActive ? "BrushBrandFill" : "BrushSurfaceRaised");
            view.IconGlyph.Text = phone.IsActive ? "●" : "○";
            view.IconGlyph.SetResourceReference(TextBlock.ForegroundProperty, phone.IsActive ? "BrushBrandText" : "BrushTextMuted");

            view.NameText.Text = phone.DeviceName;
            view.StatusBadge.SetResourceReference(Border.BackgroundProperty, phone.IsActive ? "BrushGreenSoft" : "BrushCardHover");
            view.StatusBadgeText.Text = phone.IsActive ? "ACTIVE" : "STANDBY";
            view.StatusBadgeText.SetResourceReference(TextBlock.ForegroundProperty, phone.IsActive ? "BrushGreenText" : "BrushTextMuted");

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
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(12, 9, 12, 9),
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
            CornerRadius = new CornerRadius(8.5),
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
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        nameText.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextPrimary");
        titleRow.Children.Add(nameText);

        var statusBadgeText = new TextBlock
        {
            FontSize = 9,
            FontWeight = FontWeights.SemiBold
        };
        statusBadgeText.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        var statusBadge = new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(6, 1.5, 6, 1.5),
            Margin = new Thickness(7, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = statusBadgeText
        };
        titleRow.Children.Add(statusBadge);
        mid.Children.Add(titleRow);

        var metaText = new TextBlock
        {
            FontSize = 10.5,
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        metaText.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        metaText.SetResourceReference(TextBlock.ForegroundProperty, "BrushTextSecondary");
        mid.Children.Add(metaText);
        Grid.SetColumn(mid, 1);
        grid.Children.Add(mid);

        var right = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var useBtn = new WpfButton
        {
            Content = "Use Now",
            ToolTip = "Switch active microphone immediately to this phone",
            Style = (Style)FindResource("QuietBtn"),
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
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0)
        };
        primaryBadge.SetResourceReference(TextBlock.FontFamilyProperty, "FontMono");
        primaryBadge.SetResourceReference(TextBlock.ForegroundProperty, "BrushBrandLink");
        right.Children.Add(primaryBadge);

        var setPrimaryBtn = new WpfButton
        {
            Content = "☆ Primary",
            ToolTip = "Set as preferred primary phone and switch to it now",
            Style = (Style)FindResource("QuietBtn"),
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

    // =========================================================================
    //  APPEARANCE STUDIO (Miniature Visual Theme Cards + Circular Accent Dots)
    // =========================================================================
    private void BuildAppearanceControls()
    {
        if (ThemePresetsGrid == null || AccentSwatchesPanel == null) return;
        var cfg = _orchestrator.Config;

        ThemePresetsGrid.Children.Clear();
        foreach (var preset in ThemeManager.Presets)
        {
            bool selected = string.Equals(cfg.ThemeId, preset.Id, StringComparison.OrdinalIgnoreCase)
                         || (string.IsNullOrWhiteSpace(cfg.ThemeId) && preset.Id == "system");

            var btn = new WpfButton
            {
                Cursor = System.Windows.Input.Cursors.Hand,
                Margin = new Thickness(0, 0, 8, 0),
                Background = WpfBrushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                ToolTip = preset.Subtitle
            };

            var stack = new StackPanel();
            var previewBorder = new Border
            {
                Height = 52,
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(selected ? 2.2 : 1),
                ClipToBounds = true
            };
            previewBorder.SetResourceReference(Border.BorderBrushProperty, selected ? "BrushBrand" : "BrushHairline");

            if (preset.IsAdaptiveSplit)
            {
                var split = new Grid();
                split.ColumnDefinitions.Add(new ColumnDefinition());
                split.ColumnDefinitions.Add(new ColumnDefinition());
                var left = new Border { Background = new SolidColorBrush(WpfColor.FromRgb(242, 242, 247)) };
                var right = new Border { Background = new SolidColorBrush(WpfColor.FromRgb(20, 20, 24)) };
                Grid.SetColumn(left, 0);
                Grid.SetColumn(right, 1);
                split.Children.Add(left);
                split.Children.Add(right);
                var pill = new Border
                {
                    Width = 24,
                    Height = 9,
                    CornerRadius = new CornerRadius(4.5),
                    Background = new SolidColorBrush(WpfColor.FromRgb(0, 122, 255)),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumnSpan(pill, 2);
                split.Children.Add(pill);
                previewBorder.Child = split;
            }
            else
            {
                var mini = new Grid
                {
                    Background = new SolidColorBrush((WpfColor)WpfColorConverter.ConvertFromString(preset.BgHex))
                };
                mini.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                mini.ColumnDefinitions.Add(new ColumnDefinition());
                var miniSide = new Border
                {
                    Background = new SolidColorBrush((WpfColor)WpfColorConverter.ConvertFromString(preset.SidebarHex))
                };
                Grid.SetColumn(miniSide, 0);
                mini.Children.Add(miniSide);

                var miniBody = new StackPanel { Margin = new Thickness(6, 7, 6, 6) };
                miniBody.Children.Add(new Border
                {
                    Height = 14,
                    CornerRadius = new CornerRadius(4),
                    Background = new SolidColorBrush((WpfColor)WpfColorConverter.ConvertFromString(preset.SurfaceHex)),
                    Margin = new Thickness(0, 0, 0, 5)
                });
                miniBody.Children.Add(new Border
                {
                    Width = 26,
                    Height = 7,
                    CornerRadius = new CornerRadius(3.5),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                    Background = new SolidColorBrush((WpfColor)WpfColorConverter.ConvertFromString(preset.DefaultAccentHex))
                });
                Grid.SetColumn(miniBody, 1);
                mini.Children.Add(miniBody);
                previewBorder.Child = mini;
            }

            stack.Children.Add(previewBorder);
            var lbl = new TextBlock
            {
                Text = preset.ShortName,
                FontSize = 11.5,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 5, 0, 0)
            };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, selected ? "BrushBrandLink" : "BrushTextSecondary");
            stack.Children.Add(lbl);

            btn.Content = stack;
            btn.Template = MakeBareClickableTemplate();
            string tid = preset.Id;
            btn.Click += (_, _) =>
            {
                _orchestrator.Config.ThemeId = tid;
                _orchestrator.Config.Save();
                _themeManager.ApplyFromConfig(_orchestrator.Config);
            };
            ThemePresetsGrid.Children.Add(btn);
        }

        AccentSwatchesPanel.Children.Clear();
        foreach (var (name, hex) in ThemeManager.AccentSwatches)
        {
            bool selected = string.Equals(cfg.AccentHex ?? "", hex, StringComparison.OrdinalIgnoreCase);
            var dotColor = string.IsNullOrEmpty(hex)
                ? WpfColor.FromRgb(0, 122, 255)
                : (WpfColor)WpfColorConverter.ConvertFromString(hex);
            var dotBrush = new SolidColorBrush(dotColor);

            var ring = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(15),
                BorderBrush = selected ? dotBrush : WpfBrushes.Transparent,
                BorderThickness = new Thickness(selected ? 2 : 0),
                Padding = new Thickness(3),
                Margin = new Thickness(0, 0, 8, 6)
            };

            var inner = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = dotBrush
            };
            if (selected)
            {
                inner.Child = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M4,10 L8,14 L16,5"),
                    Stroke = WpfBrushes.White,
                    StrokeThickness = 2.1,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    Width = 11,
                    Height = 11,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            ring.Child = inner;

            var btn = new WpfButton
            {
                Content = ring,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = name,
                Template = MakeBareClickableTemplate()
            };
            string pickedHex = hex;
            btn.Click += (_, _) =>
            {
                _orchestrator.Config.AccentHex = pickedHex;
                _orchestrator.Config.Save();
                _themeManager.ApplyFromConfig(_orchestrator.Config);
            };
            AccentSwatchesPanel.Children.Add(btn);
        }
    }

    private static ControlTemplate MakeBareClickableTemplate()
    {
        var tpl = new ControlTemplate(typeof(WpfButton));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        tpl.VisualTree = cp;
        return tpl;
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
        DefaultInputPill.SetResourceReference(Border.BackgroundProperty, health.IsDefaultInput ? "BrushGreenSoft" : "BrushAmberSoft");
        DefaultInputPillText.SetResourceReference(TextBlock.ForegroundProperty, health.IsDefaultInput ? "BrushGreenText" : "BrushAmberText");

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
        RawSignalPill.SetResourceReference(Border.BackgroundProperty, raw ? "BrushGreenSoft" : "BrushBrandSoft");
        RawSignalPillText.SetResourceReference(TextBlock.ForegroundProperty, raw ? "BrushGreenText" : "BrushBrandLink");
    }

    public static void PreloadQrAssembly()
    {
        try { _ = TryRenderQrPngBytes("{\"preload\":true}"); }
        catch { }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte[]? TryRenderQrPngBytes(string payloadJson)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(payloadJson, QRCodeGenerator.ECCLevel.M);
        using var png = new PngByteQRCode(data);
        return png.GetGraphic(8, [0x0A, 0x0F, 0x1A, 0xFF], [0xFF, 0xFF, 0xFF, 0xFF], drawQuietZones: false);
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
                    try { qrBytes = TryRenderQrPngBytes(json); }
                    catch { qrBytes = null; }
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

    private void MasterPowerToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        bool next = MasterPowerToggle.IsChecked == true;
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
        bool prevDock = _orchestrator.Config.DockNearTray;
        _orchestrator.Config.EnableFloatingHud = HudEnabledCheck.IsChecked == true;
        _orchestrator.Config.CloseToTray = CloseToTrayCheck.IsChecked == true;
        _orchestrator.Config.DockNearTray = DockNearTrayCheck.IsChecked == true;
        _orchestrator.Config.StartWithWindows = StartWithWinCheck.IsChecked == true;
        _orchestrator.Config.AutoStartInitialized = true;
        _orchestrator.Config.Save();
        NativeMethods.SetStartWithWindows(_orchestrator.Config.StartWithWindows);
        if (_orchestrator.Config.DockNearTray != prevDock)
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

    private void OpenGitHubBtn_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(GitHubRepoUrl) { UseShellExecute = true }); }
        catch { }
    }

    // =========================================================================
    //  PERSISTENT APPLE SLIDING SEGMENTED CONTROL (Gliding Thumb Physics!)
    // =========================================================================
    private sealed class SlidingSegmentedControl<T> where T : notnull
    {
        public Border Root { get; }
        private readonly Grid _inner;
        private readonly Border _thumb;
        private readonly TranslateTransform _thumbTx;
        private readonly List<(T Value, WpfButton Btn)> _items = new();
        private readonly IEqualityComparer<T> _comparer;
        private int _selectedIndex;

        public SlidingSegmentedControl(
            IReadOnlyList<(T Value, string Label)> options,
            Action<T> onSelected,
            IEqualityComparer<T>? comparer = null)
        {
            _comparer = comparer ?? EqualityComparer<T>.Default;

            Root = new Border
            {
                Height = 34,
                CornerRadius = new CornerRadius(9.5),
                Padding = new Thickness(3)
            };
            Root.SetResourceReference(Border.BackgroundProperty, "BrushSegTrack");

            _inner = new Grid();
            _thumbTx = new TranslateTransform(0, 0);
            _thumb = new Border
            {
                CornerRadius = new CornerRadius(7),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Stretch,
                BorderThickness = new Thickness(0.8),
                RenderTransform = _thumbTx,
                Effect = new DropShadowEffect { BlurRadius = 5, ShadowDepth = 1, Opacity = 0.16, Color = Colors.Black }
            };
            _thumb.SetResourceReference(Border.BackgroundProperty, "BrushSegThumb");
            _thumb.SetResourceReference(Border.BorderBrushProperty, "BrushSegThumbBorder");
            _inner.Children.Add(_thumb);

            var row = new UniformGrid { Rows = 1, Columns = Math.Max(1, options.Count) };
            for (int i = 0; i < options.Count; i++)
            {
                int idx = i;
                T val = options[i].Value;
                var btn = new WpfButton
                {
                    Content = options[i].Label,
                    FontSize = 11.5,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    Background = WpfBrushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Template = MakeSegmentButtonTemplate()
                };
                btn.SetResourceReference(System.Windows.Controls.Control.FontFamilyProperty, "FontSans");
                btn.Click += (_, _) =>
                {
                    SelectIndex(idx, animate: true);
                    onSelected(val);
                };
                _items.Add((val, btn));
                row.Children.Add(btn);
            }

            _inner.Children.Add(row);
            _inner.SizeChanged += (_, _) => UpdateThumbGeometry(animate: false);
            Root.Child = _inner;
            ApplyLabelStyles();
        }

        public void SetSelected(T value, bool animate)
        {
            int idx = _items.FindIndex(x => _comparer.Equals(x.Value, value));
            if (idx < 0) idx = 0;
            if (idx == _selectedIndex) return;
            SelectIndex(idx, animate);
        }

        private void SelectIndex(int index, bool animate)
        {
            _selectedIndex = Math.Clamp(index, 0, Math.Max(0, _items.Count - 1));
            ApplyLabelStyles();
            UpdateThumbGeometry(animate);
        }

        private void ApplyLabelStyles()
        {
            for (int i = 0; i < _items.Count; i++)
            {
                bool sel = i == _selectedIndex;
                var btn = _items[i].Btn;
                btn.FontWeight = sel ? FontWeights.SemiBold : FontWeights.Medium;
                btn.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, sel ? "BrushTextPrimary" : "BrushTextSecondary");
            }
        }

        private void UpdateThumbGeometry(bool animate)
        {
            if (_items.Count == 0 || _inner.ActualWidth <= 1) return;
            double slotW = _inner.ActualWidth / _items.Count;
            _thumb.Width = slotW;
            double targetX = slotW * _selectedIndex;

            if (animate)
            {
                var anim = new DoubleAnimation
                {
                    To = targetX,
                    Duration = TimeSpan.FromMilliseconds(240),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                _thumbTx.BeginAnimation(TranslateTransform.XProperty, anim);
            }
            else
            {
                _thumbTx.BeginAnimation(TranslateTransform.XProperty, null);
                _thumbTx.X = targetX;
            }
        }

        private static ControlTemplate MakeSegmentButtonTemplate()
        {
            var tpl = new ControlTemplate(typeof(WpfButton));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, WpfBrushes.Transparent);
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            return tpl;
        }
    }
}
