using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using BrokenMic.Core.Protocol;
using BrokenMic.Core.Transports;

namespace BrokenMic.App;

public sealed class TrayController : IDisposable
{
    private readonly TransportOrchestrator _orchestrator;
    private readonly Action _toggleDashboard;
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

    public TrayController(
        TransportOrchestrator orchestrator,
        Action toggleDashboard,
        Action showDashboard,
        Action exitApp)
    {
        _orchestrator = orchestrator;
        _toggleDashboard = toggleDashboard;
        _showDashboard = showDashboard;
        _exitApp = exitApp;

        var menu = new ContextMenuStrip
        {
            Renderer = new ObsidianDarkMenuRenderer(),
            ShowImageMargin = true,
            BackColor = Color.FromArgb(13, 22, 28),
            ForeColor = Color.FromArgb(242, 251, 247),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular)
        };

        _masterItem = new ToolStripMenuItem("Power: ON  (Ctrl+Alt+P)", null, (_, _) =>
            _orchestrator.SetMasterEnabled(!_orchestrator.MasterEnabled));
        _muteItem = new ToolStripMenuItem("Mute Mic  (Ctrl+Alt+M)", null, (_, _) =>
            _orchestrator.SetPcMuted(!_orchestrator.PcMuted));
        _autoModeItem = new ToolStripMenuItem("Auto On-Demand", null, (_, _) =>
            _orchestrator.SetCaptureMode(CaptureMode.AutoOnDemand));
        _alwaysModeItem = new ToolStripMenuItem("Always On", null, (_, _) =>
            _orchestrator.SetCaptureMode(CaptureMode.AlwaysActive));

        menu.Items.Add(_masterItem);
        menu.Items.Add(_muteItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_autoModeItem);
        menu.Items.Add(_alwaysModeItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open BrokenMic  (Ctrl+Alt+B)", null, (_, _) => _showDashboard());
        menu.Items.Add("Exit BrokenMic", null, (_, _) => _exitApp());

        _notifyIcon = new NotifyIcon
        {
            Text = "BrokenMic — Starting...",
            Icon = GetOrCreateIcon(MicIndicatorState.Disconnected),
            ContextMenuStrip = menu,
            Visible = true
        };

        // Single left-click toggles the glass tray popover smoothly!
        _notifyIcon.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                _toggleDashboard();
        };
    }

    public void Update(LiveTelemetrySnapshot snap)
    {
        if (snap.IndicatorState != _lastState)
        {
            _lastState = snap.IndicatorState;
            _notifyIcon.Icon = GetOrCreateIcon(snap.IndicatorState);
        }

        string tip = $"BrokenMic · {snap.StatusText}";
        if (tip.Length > 63) tip = tip[..60] + "...";
        _notifyIcon.Text = tip;

        _masterItem.Text = snap.MasterEnabled ? "Power: ON  (Ctrl+Alt+P)" : "Power: OFF  (Ctrl+Alt+P)";
        _masterItem.Checked = snap.MasterEnabled;
        _muteItem.Checked = snap.PcMuted;
        _autoModeItem.Checked = _orchestrator.Config.CaptureMode == CaptureMode.AutoOnDemand;
        _alwaysModeItem.Checked = _orchestrator.Config.CaptureMode == CaptureMode.AlwaysActive;
    }

    public void ShowAlertToast(string title, string message, bool isError = true)
    {
        if ((DateTime.UtcNow - _lastToastUtc).TotalSeconds < 4) return;
        _lastToastUtc = DateTime.UtcNow;
        try
        {
            _notifyIcon.ShowBalloonTip(
                3200,
                title,
                message,
                isError ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }
        catch { }
    }

    private Icon GetOrCreateIcon(MicIndicatorState state)
    {
        if (_iconCache.TryGetValue(state, out var cached)) return cached;

        Color accent = state switch
        {
            MicIndicatorState.Live => Color.FromArgb(163, 255, 60),         // Neon Bio-Lime (#A3FF3C)
            MicIndicatorState.Standby => Color.FromArgb(45, 212, 191),      // Bio-Teal (#2DD4BF)
            MicIndicatorState.PausedYielded => Color.FromArgb(245, 158, 11),// Amber
            MicIndicatorState.Muted => Color.FromArgb(245, 158, 11),        // Amber
            MicIndicatorState.Error => Color.FromArgb(239, 68, 68),         // Crimson
            _ => Color.FromArgb(106, 132, 127)                              // Cool Slate
        };

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(7, 13, 17));
            g.FillEllipse(bgBrush, 1, 1, 30, 30);

            using var ringPen = new Pen(accent, 2.8f);
            g.DrawEllipse(ringPen, 3, 3, 26, 26);

            using var micBrush = new SolidBrush(accent);
            g.FillRectangle(micBrush, 13, 8, 6, 9);
            g.FillEllipse(micBrush, 13, 6, 6, 5);
            g.FillEllipse(micBrush, 13, 14, 6, 5);

            using var standPen = new Pen(Color.FromArgb(245, 250, 248, 245), 2f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawArc(standPen, 10, 11, 12, 10, 10, 160);
            g.DrawLine(standPen, 16, 21, 16, 24.5f);
            g.DrawLine(standPen, 12.5f, 24.5f, 19.5f, 24.5f);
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

    /// <summary>Warm Obsidian Dark Theme Renderer for the System Tray right-click menu.</summary>
    private sealed class ObsidianDarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public ObsidianDarkMenuRenderer() : base(new ObsidianColorTable()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = Color.FromArgb(242, 251, 247);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new Pen(Color.FromArgb(40, 232, 255, 246));
            e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(e.ImageRectangle.X + 4, e.ImageRectangle.Y + 4, 8, 8);
            using var b = new SolidBrush(Color.FromArgb(163, 255, 60));
            e.Graphics.FillEllipse(b, r);
        }
    }

    private sealed class ObsidianColorTable : ProfessionalColorTable
    {
        private static readonly Color Bg = Color.FromArgb(13, 22, 28);
        private static readonly Color Hover = Color.FromArgb(23, 39, 48);
        private static readonly Color Border = Color.FromArgb(42, 68, 62);

        public override Color ToolStripDropDownBackground => Bg;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuStripGradientBegin => Bg;
        public override Color MenuStripGradientEnd => Bg;
    }
}
