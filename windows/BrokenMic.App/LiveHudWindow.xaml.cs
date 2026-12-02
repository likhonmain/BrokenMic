using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using BrokenMic.Core.Protocol;
using BrokenMic.Core.Transports;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfRect = System.Windows.Shapes.Rectangle;

namespace BrokenMic.App;

public partial class LiveHudWindow : Window
{
    private readonly TransportOrchestrator _orchestrator;
    private readonly WpfRect[] _bars = new WpfRect[10];
    private static readonly WpfBrush GreenBrush = new SolidColorBrush(WpfColor.FromRgb(34, 197, 94));
    private static readonly WpfBrush AmberBrush = new SolidColorBrush(WpfColor.FromRgb(245, 158, 11));
    private static readonly WpfBrush RedBrush = new SolidColorBrush(WpfColor.FromRgb(239, 68, 68));
    private static readonly WpfBrush DimBarBrush = new SolidColorBrush(WpfColor.FromRgb(45, 55, 72));

    public LiveHudWindow(TransportOrchestrator orchestrator)
    {
        InitializeComponent();
        _orchestrator = orchestrator;

        for (int i = 0; i < _bars.Length; i++)
        {
            var r = new WpfRect
            {
                Width = 3,
                Height = 4,
                RadiusX = 1.5,
                RadiusY = 1.5,
                Fill = DimBarBrush,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(1, 0, 1, 0)
            };
            _bars[i] = r;
            BarsPanel.Children.Add(r);
        }

        Loaded += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int ex = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
            NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE,
                ex | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);

            if (!double.IsNaN(_orchestrator.Config.HudLeft) && !double.IsNaN(_orchestrator.Config.HudTop))
            {
                double minX = SystemParameters.VirtualScreenLeft;
                double maxX = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width;
                double minY = SystemParameters.VirtualScreenTop;
                double maxY = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height;
                Left = Math.Clamp(_orchestrator.Config.HudLeft, minX, Math.Max(minX, maxX));
                Top = Math.Clamp(_orchestrator.Config.HudTop, minY, Math.Max(minY, maxY));
            }
            else
            {
                var wa = SystemParameters.WorkArea;
                Left = wa.Right - Width - 20;
                Top = wa.Top + 18;
            }
        };
    }

    public void Update(LiveTelemetrySnapshot snap)
    {
        bool shouldShow = _orchestrator.Config.EnableFloatingHud && snap.MasterEnabled &&
            (snap.IndicatorState == MicIndicatorState.Live
             || snap.IndicatorState == MicIndicatorState.Error
             || (snap.IndicatorState == MicIndicatorState.PausedYielded && snap.PcMicRequested)
             || (snap.IndicatorState == MicIndicatorState.Muted && snap.PcMicRequested));

        if (!shouldShow)
        {
            if (IsVisible) Hide();
            return;
        }

        if (!IsVisible) Show();

        switch (snap.IndicatorState)
        {
            case MicIndicatorState.Live:
                StatusDot.Fill = GreenBrush;
                PillBorder.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(140, 34, 197, 94));
                TitleText.Text = string.IsNullOrWhiteSpace(snap.ActivePhoneName)
                    ? "BrokenMic LIVE"
                    : $"LIVE • {snap.ActivePhoneName}";
                string t = ProtocolConstants.TransportShortName(snap.ActiveTransport);
                string app = string.IsNullOrWhiteSpace(snap.ActiveWindowsApp) ? "Always On" : snap.ActiveWindowsApp;
                SubText.Text = $"{t} • {snap.RttMs:F0}ms • {app}";
                MuteBtn.Content = "M";
                MuteBtn.Background = new SolidColorBrush(WpfColor.FromRgb(38, 49, 66));
                break;

            case MicIndicatorState.PausedYielded:
                StatusDot.Fill = AmberBrush;
                PillBorder.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(160, 245, 158, 11));
                TitleText.Text = "Mic Paused (Phone Busy)";
                SubText.Text = snap.StatusText;
                break;

            case MicIndicatorState.Muted:
                StatusDot.Fill = AmberBrush;
                PillBorder.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(160, 245, 158, 11));
                TitleText.Text = "BrokenMic MUTED";
                SubText.Text = "Click M or press Ctrl+Alt+M to unmute";
                MuteBtn.Content = "X";
                MuteBtn.Background = RedBrush;
                break;

            case MicIndicatorState.Error:
                StatusDot.Fill = RedBrush;
                PillBorder.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(200, 239, 68, 68));
                TitleText.Text = "BrokenMic Alert";
                SubText.Text = string.IsNullOrWhiteSpace(snap.ErrorText) ? snap.StatusText : snap.ErrorText;
                break;
        }

        // Update 10 animated voice level bars
        var src = snap.SpectrumBars;
        for (int i = 0; i < _bars.Length; i++)
        {
            float lvl = i < src.Length ? src[i] : 0f;
            if (snap.IndicatorState != MicIndicatorState.Live) lvl = 0f;
            _bars[i].Height = 3 + lvl * 19;
            _bars[i].Fill = lvl > 0.78f ? AmberBrush : (lvl > 0.06f ? GreenBrush : DimBarBrush);
        }
    }

    private void Root_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement fe && fe.Name == "MuteBtn") return;
        try
        {
            DragMove();
            _orchestrator.Config.HudLeft = Left;
            _orchestrator.Config.HudTop = Top;
            _orchestrator.Config.Save();
        }
        catch { }
    }

    private void MuteBtn_Click(object sender, RoutedEventArgs e)
    {
        _orchestrator.SetPcMuted(!_orchestrator.PcMuted);
    }
}
