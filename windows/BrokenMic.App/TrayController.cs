using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using BrokenMic.Core.Protocol;
using BrokenMic.Core.Transports;

namespace BrokenMic.App;

public sealed class TrayController : IDisposable
{
    private readonly TransportOrchestrator _orchestrator;
    private readonly Action _showDashboard;
    private readonly Action _exitApp;
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _masterItem;
    private readonly ToolStripMenuItem _muteItem;
    private readonly ToolStripMenuItem _autoModeItem;
    private readonly ToolStripMenuItem _alwaysModeItem;
    private readonly Dictionary<MicIndicatorState, Icon> _iconCache = new();
    private MicIndicatorState _lastState = (MicIndicatorState)(-1);
    private DateTime _lastToastUtc = DateTime.MinValue;

    public TrayController(TransportOrchestrator orchestrator, Action showDashboard, Action exitApp)
    {
        _orchestrator = orchestrator;
        _showDashboard = showDashboard;
        _exitApp = exitApp;

        var menu = new ContextMenuStrip();
        _masterItem = new ToolStripMenuItem("Master Power: ON", null, (_, _) =>
            _orchestrator.SetMasterEnabled(!_orchestrator.MasterEnabled));
        _muteItem = new ToolStripMenuItem("Mute Mic (Ctrl+Alt+M)", null, (_, _) =>
            _orchestrator.SetPcMuted(!_orchestrator.PcMuted));
        _autoModeItem = new ToolStripMenuItem("Mode: Auto On-Demand", null, (_, _) =>
            _orchestrator.SetCaptureMode(CaptureMode.AutoOnDemand));
        _alwaysModeItem = new ToolStripMenuItem("Mode: Always Active", null, (_, _) =>
            _orchestrator.SetCaptureMode(CaptureMode.AlwaysActive));

        menu.Items.Add(_masterItem);
        menu.Items.Add(_muteItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_autoModeItem);
        menu.Items.Add(_alwaysModeItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open BrokenMic Dashboard", null, (_, _) => _showDashboard());
        menu.Items.Add("Exit BrokenMic", null, (_, _) => _exitApp());

        _notifyIcon = new NotifyIcon
        {
            Text = "BrokenMic — Starting...",
            Icon = GetOrCreateIcon(MicIndicatorState.Disconnected),
            ContextMenuStrip = menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => _showDashboard();
    }

    public void Update(LiveTelemetrySnapshot snap)
    {
        if (snap.IndicatorState != _lastState)
        {
            _lastState = snap.IndicatorState;
            _notifyIcon.Icon = GetOrCreateIcon(snap.IndicatorState);
        }

        string tip = $"BrokenMic: {snap.StatusText}";
        if (tip.Length > 63) tip = tip[..60] + "...";
        _notifyIcon.Text = tip;

        _masterItem.Text = snap.MasterEnabled ? "Master Power: ON  (Click to Turn OFF)" : "Master Power: OFF  (Click to Turn ON)";
        _muteItem.Checked = snap.PcMuted;
        _autoModeItem.Checked = _orchestrator.Config.CaptureMode == CaptureMode.AutoOnDemand;
        _alwaysModeItem.Checked = _orchestrator.Config.CaptureMode == CaptureMode.AlwaysActive;
    }

    public void ShowAlertToast(string title, string message, bool isError = true)
    {
        if ((DateTime.UtcNow - _lastToastUtc).TotalSeconds < 5) return;
        _lastToastUtc = DateTime.UtcNow;
        try
        {
            _notifyIcon.ShowBalloonTip(
                3500,
                title,
                message,
                isError ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }
        catch { }
    }

    private Icon GetOrCreateIcon(MicIndicatorState state)
    {
        if (_iconCache.TryGetValue(state, out var cached)) return cached;

        Color fill = state switch
        {
            MicIndicatorState.Live => Color.FromArgb(34, 197, 94),          // Emerald green
            MicIndicatorState.Standby => Color.FromArgb(56, 189, 248),      // Sky cyan
            MicIndicatorState.PausedYielded => Color.FromArgb(245, 158, 11),// Amber
            MicIndicatorState.Muted => Color.FromArgb(245, 158, 11),        // Amber
            MicIndicatorState.Error => Color.FromArgb(239, 68, 68),         // Red
            _ => Color.FromArgb(100, 116, 139)                              // Slate gray
        };

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(24, 27, 36));
            g.FillEllipse(bgBrush, 1, 1, 30, 30);

            using var ringPen = new Pen(fill, 3f);
            g.DrawEllipse(ringPen, 3, 3, 26, 26);

            // Stylized microphone capsule inside icon
            using var micBrush = new SolidBrush(fill);
            g.FillRectangle(micBrush, 13, 8, 6, 10);
            g.FillEllipse(micBrush, 13, 6, 6, 5);
            g.FillEllipse(micBrush, 13, 15, 6, 5);

            using var standPen = new Pen(fill, 2f);
            g.DrawArc(standPen, 10, 11, 12, 11, 0, 180);
            g.DrawLine(standPen, 16, 22, 16, 25);
            g.DrawLine(standPen, 12, 25, 20, 25);
        }

        IntPtr hIcon = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(hIcon).Clone();
        NativeMethods.DestroyIcon(hIcon);
        _iconCache[state] = icon;
        return icon;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        foreach (var ic in _iconCache.Values) ic.Dispose();
        _iconCache.Clear();
    }
}
