using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace BrokenMic.App;

internal static class NativeMethods
{
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const int WM_HOTKEY = 0x0312;

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_NOREPEAT = 0x4000;

    public const uint VK_M = 0x4D;
    public const uint VK_P = 0x50;
    public const uint VK_B = 0x42;

    public const int HOTKEY_MUTE_ID = 9001;
    public const int HOTKEY_POWER_ID = 9002;
    public const int HOTKEY_TOGGLE_WIN_ID = 9003;

    // Windows 11 DWM attributes for native dark mode, rounded corners, and Acrylic/Mica glass
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    private const int DWMWCP_ROUND = 2;
    private const int DWMSBT_MAINWINDOW = 2;       // Mica
    private const int DWMSBT_TRANSIENTWINDOW = 3;  // Acrylic frosted glass
    private const int DWMSBT_TABBEDWINDOW = 4;     // Mica Alt

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    public static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    public static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

    /// <summary>
    /// Enables native Windows 11 dark Acrylic/Mica frosted glass backdrop, rounded corners,
    /// and a subtle warm umber DWM hairline border. Safe no-op on Windows 10.
    /// </summary>
    public static bool ApplyWindows11GlassBackdrop(IntPtr hwnd, bool preferAcrylic = true)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            int darkMode = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

            int cornerPref = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

            // Warm subtle hairline border (COLORREF = 0x00BBGGRR -> RGB(58, 54, 49) = #3A3631)
            int borderColor = 0x0031363A;
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));

            var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);

            int backdrop = preferAcrylic ? DWMSBT_TRANSIENTWINDOW : DWMSBT_TABBEDWINDOW;
            int hr = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
            if (hr != 0)
            {
                backdrop = DWMSBT_MAINWINDOW;
                hr = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
            }
            return hr == 0;
        }
        catch
        {
            return false;
        }
    }

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "BrokenMic";

    public static void SetStartWithWindows(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key == null) return;
            if (enable)
            {
                string? exe = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exe))
                {
                    string file = Path.GetFileName(exe);
                    if (!file.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) &&
                        !file.StartsWith("testhost", StringComparison.OrdinalIgnoreCase))
                    {
                        key.SetValue(AppValueName, $"\"{exe}\" --minimized");
                    }
                }
            }
            else
            {
                key.DeleteValue(AppValueName, throwOnMissingValue: false);
            }
        }
        catch { }
    }

    public static string GetStartMenuShortcutPath()
    {
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        return Path.Combine(programs, "BrokenMic.lnk");
    }

    public static bool IsStartMenuShortcutPresent()
    {
        try { return File.Exists(GetStartMenuShortcutPath()); }
        catch { return false; }
    }

    /// <summary>
    /// Creates or removes a native Windows Start Menu shortcut (.lnk) so Windows Search
    /// finds BrokenMic like any installed desktop app.
    /// </summary>
    public static bool SetStartMenuShortcut(bool enable)
    {
        try
        {
            string lnkPath = GetStartMenuShortcutPath();
            if (!enable)
            {
                if (File.Exists(lnkPath)) File.Delete(lnkPath);
                return true;
            }

            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath)) return false;

            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return false;
            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell == null) return false;

            dynamic shortcut = shell.CreateShortcut(lnkPath);
            shortcut.TargetPath = exePath;
            shortcut.WorkingDirectory = Path.GetDirectoryName(exePath) ?? "";
            shortcut.IconLocation = $"{exePath},0";
            shortcut.Description = "BrokenMic — Zero-Touch Wireless Phone Microphone for Windows";
            shortcut.Save();

            Marshal.FinalReleaseComObject(shortcut);
            Marshal.FinalReleaseComObject(shell);
            return File.Exists(lnkPath);
        }
        catch
        {
            return false;
        }
    }
}
