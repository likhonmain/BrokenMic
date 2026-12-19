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
            Renderer = new StudioDarkMenuRenderer(),
            ShowImageMargin = true,
            BackColor = Color.FromArgb(28, 28, 32),
            ForeColor = Color.FromArgb(245, 245, 247),
            Font = new Font("Segoe UI Variable Text", 9.5f, FontStyle.Regular)
        };

        _masterItem = new ToolStripMenuItem("Power: ON  (Ctrl+Alt+P)", null, (_, _) =>
            _orchestrator.SetMasterEnabled(!_orchestrator.MasterEnabled));
        _muteItem = new ToolStripMenuItem("Mute Mic  (Ctrl+Alt+M)", null, (_, _) =>
            _orchestrator.SetPcMuted(!_orchestrator.PcMuted));
        _autoModeItem = new ToolStripMenuItem("Auto On-Demand", null, (_, _) =>
            _orchestrator.SetCaptureMode(CaptureMode.AutoOnDemand));
        _alwaysModeItem = new ToolStripMenuItem("Always Active", null, (_, _) =>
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

    /// <summary>
    /// Renders the Option 4 Porcelain Ceramic Apple-HIG squircle icon at crisp 32x32:
    /// bright ceramic squircle, sculpted Apple Cobalt mic capsule, deep slate cradle/stand,
    /// and a state-coded top-right indicator gem (Steady Apple Green when live, Studio Coral standby,
    /// Amber muted/yielded, Signal Red error, Cool Slate when off/disconnected).
    /// </summary>
    private Icon GetOrCreateIcon(MicIndicatorState state)
    {
        if (_iconCache.TryGetValue(state, out var cached)) return cached;

        bool isDisconnected = state is MicIndicatorState.Disconnected or MicIndicatorState.MasterOff;
        Color bgTop = isDisconnected ? Color.FromArgb(236, 239, 244) : Color.FromArgb(255, 255, 255);
        Color bgBot = isDisconnected ? Color.FromArgb(212, 218, 228) : Color.FromArgb(225, 232, 242);
        Color capTop = isDisconnected ? Color.FromArgb(148, 163, 184) : Color.FromArgb(46, 150, 255);
        Color capBot = isDisconnected ? Color.FromArgb(100, 116, 139) : Color.FromArgb(0, 90, 214);
        Color standColor = isDisconnected ? Color.FromArgb(100, 116, 139) : Color.FromArgb(30, 41, 59);

        Color gemColor = state switch
        {
            MicIndicatorState.Live => Color.FromArgb(48, 209, 88),          // Steady Apple Green (#30D158)
            MicIndicatorState.Standby => Color.FromArgb(249, 87, 42),       // Studio Coral (#F9572A)
            MicIndicatorState.PausedYielded => Color.FromArgb(255, 159, 10),// Amber (#FF9F0A)
            MicIndicatorState.Muted => Color.FromArgb(255, 159, 10),        // Amber (#FF9F0A)
            MicIndicatorState.Error => Color.FromArgb(255, 69, 58),         // Signal Red (#FF453A)
            _ => Color.FromArgb(142, 142, 147)                              // Neutral Slate
        };

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            // Porcelain Ceramic Apple Squircle Background
            using (var path = CreateRoundedRect(1f, 1f, 30f, 30f, 8.5f))
            using (var bgBrush = new LinearGradientBrush(new RectangleF(1, 1, 30, 30), bgTop, bgBot, 60f))
            {
                g.FillPath(bgBrush, path);
                using var rimPen = new Pen(Color.FromArgb(72, 30, 41, 59), 0.9f);
                g.DrawPath(rimPen, path);
            }

            // Sculpted Cobalt Glass Capsule
            using (var capPath = CreateRoundedRect(12.0f, 5.8f, 8.0f, 12.6f, 4.0f))
            using (var capBrush = new LinearGradientBrush(new RectangleF(12, 5.8f, 8, 12.6f), capTop, capBot, 65f))
            {
                g.FillPath(capBrush, capPath);
            }

            // Deep Slate Cradle & Stand
            using (var standPen = new Pen(standColor, 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawArc(standPen, 9.2f, 9.6f, 13.6f, 11.8f, 10, 160);
                g.DrawLine(standPen, 16f, 21.4f, 16f, 25.0f);
                g.DrawLine(standPen, 12.0f, 25.2f, 20.0f, 25.2f);
            }

            // Signature Top-Right Live Status Gem with White Ceramic Collar
            using (var collar = new SolidBrush(Color.White))
            {
                g.FillEllipse(collar, 18.0f, 4.2f, 8.6f, 8.6f);
            }
            using (var gemFill = new SolidBrush(gemColor))
            {
                g.FillEllipse(gemFill, 19.3f, 5.5f, 6.0f, 6.0f);
            }
        }

        IntPtr hIcon = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(hIcon).Clone();
        NativeMethods.DestroyIcon(hIcon);
        _iconCache[state] = icon;
        return icon;
    }

    private static GraphicsPath CreateRoundedRect(float x, float y, float w, float h, float r)
    {
        float d = r * 2f;
        var path = new GraphicsPath();
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        foreach (var ic in _iconCache.Values) ic.Dispose();
        _iconCache.Clear();
    }

    /// <summary>Clean Apple Dark Studio renderer for the System Tray context menu.</summary>
    private sealed class StudioDarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public StudioDarkMenuRenderer() : base(new StudioDarkColorTable()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = Color.FromArgb(245, 245, 247);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new Pen(Color.FromArgb(46, 255, 255, 255));
            e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(e.ImageRectangle.X + 4, e.ImageRectangle.Y + 4, 8, 8);
            using var b = new SolidBrush(Color.FromArgb(10, 132, 255));
            e.Graphics.FillEllipse(b, r);
        }
    }

    private sealed class StudioDarkColorTable : ProfessionalColorTable
    {
        private static readonly Color Bg = Color.FromArgb(28, 28, 32);
        private static readonly Color Hover = Color.FromArgb(44, 44, 52);
        private static readonly Color Border = Color.FromArgb(56, 56, 64);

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
