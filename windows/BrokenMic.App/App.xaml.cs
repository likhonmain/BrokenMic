using System.Threading;
using System.Windows;
using System.Windows.Interop;
using BrokenMic.App.Services;
using BrokenMic.Core.Config;
using BrokenMic.Core.Protocol;
using BrokenMic.Core.Transports;
using Microsoft.Win32;

namespace BrokenMic.App;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = "BrokenMic_SingleInstance_Mutex";
    private const string ShowWindowEventName = "BrokenMic_ShowWindow_Event";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _showWindowEvent;
    private CancellationTokenSource? _wakeCts;

    private TransportOrchestrator? _orchestrator;
    private ThemeManager? _themeManager;
    private TrayController? _tray;
    private MainWindow? _mainWindow;
    private LiveHudWindow? _hudWindow;
    private HwndSource? _hotkeyHost;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        NativeMethods.SetProcessAppUserModelId();

        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            try
            {
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "brokenmic_ui_err.txt"),
                    args.Exception.ToString());
                _tray?.ShowAlertToast("BrokenMic Notice", args.Exception.Message, true);
            }
            catch { }
        };

        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool isNew);
        if (!isNew)
        {
            // Cleanly wake & bring the running BrokenMic window to front instead of popping an ugly dialog!
            try
            {
                using var wake = EventWaitHandle.OpenExisting(ShowWindowEventName);
                wake.Set();
            }
            catch { }
            Shutdown();
            return;
        }

        _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
        _wakeCts = new CancellationTokenSource();
        StartWakeListener(_wakeCts.Token);

        var config = AppConfig.Load();
        _themeManager = new ThemeManager();
        _themeManager.ApplyFromConfig(config);
        if (!AppConfig.IsPortableMode)
        {
            // Keep Windows startup registration automatically synced with config (ON by default since v1.4)
            NativeMethods.SetStartWithWindows(config.StartWithWindows);
            // Automatically ensure a Start Menu shortcut exists on first run (and keep its path fresh if moved)
            if (!config.StartMenuShortcutInitialized)
            {
                if (NativeMethods.EnsureStartMenuShortcutUpToDate(autoCreateIfFirstRun: true))
                {
                    config.StartMenuShortcutInitialized = true;
                    config.Save();
                }
            }
            else
            {
                NativeMethods.EnsureStartMenuShortcutUpToDate(autoCreateIfFirstRun: false);
            }
        }

        // Preload QRCoder while the launching executable is guaranteed present on disk
        _ = Task.Run(BrokenMic.App.MainWindow.PreloadQrAssembly);

        _orchestrator = new TransportOrchestrator(config);

        _tray = new TrayController(
            _orchestrator,
            toggleDashboard: () => Dispatcher.Invoke(ToggleDashboard),
            showDashboard: () => Dispatcher.Invoke(ShowDashboard),
            exitApp: () => Dispatcher.Invoke(ExitCleanly));

        _hudWindow = new LiveHudWindow(_orchestrator);
        _mainWindow = new MainWindow(
            _orchestrator,
            _themeManager,
            toast: (t, m, err) => _tray.ShowAlertToast(t, m, err),
            quickBanner: (title, sub, state) => _hudWindow.ShowQuickBanner(title, sub, state),
            exitApp: () => Dispatcher.BeginInvoke(ExitCleanly));

        // Dedicated message-only HWND for always-active global hotkeys (Ctrl+Alt+P / M / B)
        // Works 100% reliably even when BrokenMic starts minimized in tray, without interfering with DWM Acrylic!
        RegisterGlobalHotkeys();

        _orchestrator.TelemetryUpdated += snap =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                _tray?.Update(snap);
                _hudWindow?.Update(snap);
                if (_mainWindow is { IsVisible: true })
                    _mainWindow.UpdateFromSnapshot(snap);
            });
        };

        _orchestrator.AlertRaised += (title, msg) =>
        {
            Dispatcher.BeginInvoke(() => _tray?.ShowAlertToast(title, msg, isError: true));
        };

        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        await _orchestrator.StartAsync();

        bool startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase))
                              || config.StartMinimizedToTray;
        if (!startMinimized)
            ShowDashboard();

        // Optional tab/HUD preview flags used solely for automated visual verification
        string? tabArg = e.Args.FirstOrDefault(a => a.StartsWith("--tab=", StringComparison.OrdinalIgnoreCase));
        if (tabArg != null)
            _mainWindow.SelectTabByName(tabArg.Split('=')[1]);

        if (e.Args.Any(a => a.Equals("--preview-hud", StringComparison.OrdinalIgnoreCase)))
        {
            _hudWindow.ShowQuickBanner("LIVE • OnePlus 15", "Wi-Fi • 18 ms • Discord", MicIndicatorState.Live, durationMs: 20000);
        }
    }

    private void StartWakeListener(CancellationToken ct)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            WaitHandle[] handles = [_showWindowEvent!, ct.WaitHandle];
            while (!ct.IsCancellationRequested)
            {
                int idx = WaitHandle.WaitAny(handles);
                if (idx == 0)
                {
                    try { Dispatcher.BeginInvoke(ShowDashboard); } catch { }
                }
                else
                {
                    break;
                }
            }
        });
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
            _orchestrator?.HandlePcSuspend();
        else if (e.Mode == PowerModes.Resume)
            _orchestrator?.HandlePcResume();
    }

    private void ToggleDashboard()
    {
        if (_mainWindow == null) return;
        if (_mainWindow.IsVisible && _mainWindow.WindowState != WindowState.Minimized)
            _mainWindow.Hide();
        else
            ShowDashboard();
    }

    private void ShowDashboard()
    {
        if (_mainWindow == null) return;
        _mainWindow.EnsureInitialPosition();
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = _orchestrator?.Config.WindowMaximized == true
                ? WindowState.Maximized
                : WindowState.Normal;
        _mainWindow.Activate();
        _mainWindow.Focus();
        if (_orchestrator != null)
            _mainWindow.UpdateFromSnapshot(_orchestrator.GetSnapshot());
    }

    private void RegisterGlobalHotkeys()
    {
        try
        {
            var p = new HwndSourceParameters("BrokenMic_HotkeyHost")
            {
                Width = 0,
                Height = 0,
                WindowStyle = 0
            };
            _hotkeyHost = new HwndSource(p);
            _hotkeyHost.AddHook(HotkeyWndProc);
            uint mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT;
            NativeMethods.RegisterHotKey(_hotkeyHost.Handle, NativeMethods.HOTKEY_MUTE_ID, mods, NativeMethods.VK_M);
            NativeMethods.RegisterHotKey(_hotkeyHost.Handle, NativeMethods.HOTKEY_POWER_ID, mods, NativeMethods.VK_P);
            NativeMethods.RegisterHotKey(_hotkeyHost.Handle, NativeMethods.HOTKEY_TOGGLE_WIN_ID, mods, NativeMethods.VK_B);
        }
        catch { }
    }

    private IntPtr HotkeyWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && _orchestrator != null)
        {
            int id = wParam.ToInt32();
            if (id == NativeMethods.HOTKEY_MUTE_ID)
            {
                bool nextMute = !_orchestrator.PcMuted;
                _orchestrator.SetPcMuted(nextMute);
                _hudWindow?.ShowQuickBanner(
                    nextMute ? "BrokenMic MUTED" : "BrokenMic Unmuted",
                    nextMute ? "Press Ctrl+Alt+M to unmute" : "Microphone audio active",
                    nextMute ? MicIndicatorState.Muted : MicIndicatorState.Live);
                handled = true;
            }
            else if (id == NativeMethods.HOTKEY_POWER_ID)
            {
                bool nextPower = !_orchestrator.MasterEnabled;
                _orchestrator.SetMasterEnabled(nextPower);
                _hudWindow?.ShowQuickBanner(
                    nextPower ? "BrokenMic ON" : "BrokenMic OFF",
                    nextPower ? "Ready in Standby · Ctrl+Alt+P" : "Phone mic disconnected · Ctrl+Alt+P",
                    nextPower ? MicIndicatorState.Standby : MicIndicatorState.MasterOff);
                handled = true;
            }
            else if (id == NativeMethods.HOTKEY_TOGGLE_WIN_ID)
            {
                ToggleDashboard();
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private void ExitCleanly()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        try
        {
            if (_hotkeyHost != null)
            {
                NativeMethods.UnregisterHotKey(_hotkeyHost.Handle, NativeMethods.HOTKEY_MUTE_ID);
                NativeMethods.UnregisterHotKey(_hotkeyHost.Handle, NativeMethods.HOTKEY_POWER_ID);
                NativeMethods.UnregisterHotKey(_hotkeyHost.Handle, NativeMethods.HOTKEY_TOGGLE_WIN_ID);
                _hotkeyHost.Dispose();
                _hotkeyHost = null;
            }
        }
        catch { }
        try { _wakeCts?.Cancel(); } catch { }
        try { _showWindowEvent?.Dispose(); } catch { }
        _hudWindow?.Close();
        _mainWindow?.ForceExit();
        _orchestrator?.Dispose();
        _themeManager?.Dispose();
        _tray?.Dispose();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
