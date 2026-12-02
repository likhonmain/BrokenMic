using System.Threading;
using System.Windows;
using BrokenMic.Core.Config;
using BrokenMic.Core.Protocol;
using BrokenMic.Core.Transports;
using Microsoft.Win32;

namespace BrokenMic.App;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private TransportOrchestrator? _orchestrator;
    private TrayController? _tray;
    private MainWindow? _mainWindow;
    private LiveHudWindow? _hudWindow;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Global UI exception guard so transient COM/Clipboard/WinRT errors never crash BrokenMic
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            try { _tray?.ShowAlertToast("BrokenMic Notice", args.Exception.Message, true); } catch { }
        };

        _singleInstanceMutex = new Mutex(true, "BrokenMic_SingleInstance_Mutex", out bool isNew);
        if (!isNew)
        {
            System.Windows.MessageBox.Show("BrokenMic is already running in the system tray.", "BrokenMic",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        var config = AppConfig.Load();
        _orchestrator = new TransportOrchestrator(config);

        _tray = new TrayController(
            _orchestrator,
            showDashboard: () => Dispatcher.Invoke(ShowDashboard),
            exitApp: () => Dispatcher.Invoke(ExitCleanly));

        _mainWindow = new MainWindow(_orchestrator, (t, m, err) => _tray.ShowAlertToast(t, m, err));
        _hudWindow = new LiveHudWindow(_orchestrator);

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
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
            _orchestrator?.HandlePcSuspend();
        else if (e.Mode == PowerModes.Resume)
            _orchestrator?.HandlePcResume();
    }

    private void ShowDashboard()
    {
        if (_mainWindow == null) return;
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
        if (_orchestrator != null)
            _mainWindow.UpdateFromSnapshot(_orchestrator.GetSnapshot());
    }

    private void ExitCleanly()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _hudWindow?.Close();
        _mainWindow?.ForceExit();
        _orchestrator?.Dispose();
        _tray?.Dispose();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
