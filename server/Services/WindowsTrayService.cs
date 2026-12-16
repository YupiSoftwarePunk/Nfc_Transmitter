using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OpenShareBridge.Services;

/// <summary>
/// Лёгкая иконка в системном трее Windows (Win32 NotifyIcon без зависимостей от WinForms/WPF).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsTrayService : IHostedService, IDisposable
{
    private const uint WmUser = 0x0400;
    private const uint WmTrayCallback = WmUser + 1;
    private const uint WmCommand = 0x0111;
    private const uint WmDestroy = 0x0002;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmLButtonDblClk = 0x0203;

    private const uint NimAdd = 0x00000000;
    private const uint NimDelete = 0x00000002;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;

    private const uint MfString = 0x00000000;
    private const uint MfSeparator = 0x00000800;
    private const uint TpmRightButton = 0x0002;
    private const uint TpmReturnCmd = 0x0100;

    private const int CmdOpenQr = 1001;
    private const int CmdExit = 1002;

    private readonly IHostApplicationLifetime _lifetime;
    private readonly int _port;
    private readonly ILogger<WindowsTrayService> _logger;

    private Thread? _trayThread;
    private IntPtr _hwnd;
    private WndProcDelegate? _wndProcDelegate;

    public WindowsTrayService(
        IHostApplicationLifetime lifetime,
        ConfigService configService,
        ILogger<WindowsTrayService> logger)
    {
        _lifetime = lifetime;
        _port = configService.Config.Port;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!Environment.UserInteractive)
            return Task.CompletedTask;

        _trayThread = new Thread(RunMessageLoop)
        {
            IsBackground = true,
            Name = "OpenShareTrayThread"
        };
        _trayThread.SetApartmentState(ApartmentState.STA);
        _trayThread.Start();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (_hwnd != IntPtr.Zero)
        {
            PostMessageW(_hwnd, WmDestroy, IntPtr.Zero, IntPtr.Zero);
        }
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
        {
            RemoveTrayIcon(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }

    private void RunMessageLoop()
    {
        try
        {
            _wndProcDelegate = WndProc;
            string className = $"OpenShareTrayClass_{Environment.ProcessId}";

            var wndClass = new WndClassEx
            {
                cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
                hInstance = GetModuleHandleW(null),
                lpszClassName = className
            };

            RegisterClassExW(ref wndClass);

            EnableDarkModeMenus();

            _hwnd = CreateWindowExW(
                0, className, "OpenShareBridgeTray",
                0, 0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero, wndClass.hInstance, IntPtr.Zero);

            if (_hwnd == IntPtr.Zero)
            {
                _logger.LogWarning("Failed to create tray message window.");
                return;
            }

            AddTrayIcon(_hwnd);

            while (GetMessageW(out MSG msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "System tray loop exited.");
        }
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WmTrayCallback)
        {
            uint mouseMsg = (uint)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg == WmLButtonDblClk)
            {
                OpenPairingPage();
            }
            else if (mouseMsg == WmRButtonUp)
            {
                ShowContextMenu(hwnd);
            }
            return IntPtr.Zero;
        }

        if (msg == WmDestroy)
        {
            RemoveTrayIcon(hwnd);
            PostQuitMessage(0);
            return IntPtr.Zero;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void ShowContextMenu(IntPtr hwnd)
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        try
        {
            AppendMenuW(menu, MfString, (UIntPtr)CmdOpenQr, "Открыть QR-код сопряжения");
            AppendMenuW(menu, MfSeparator, UIntPtr.Zero, null);
            AppendMenuW(menu, MfString, (UIntPtr)CmdExit, "Выход");

            GetCursorPos(out POINT pt);
            SetForegroundWindow(hwnd);
            uint cmd = TrackPopupMenu(menu, TpmRightButton | TpmReturnCmd, pt.X, pt.Y, 0, hwnd, IntPtr.Zero);

            if (cmd == CmdOpenQr)
            {
                OpenPairingPage();
            }
            else if (cmd == CmdExit)
            {
                _lifetime.StopApplication();
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private void OpenPairingPage()
    {
        run_open($"https://127.0.0.1:{_port}/pairing");
    }

    private static void run_open(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Ignore browser launch errors
        }
    }

    private static void AddTrayIcon(IntPtr hwnd)
    {
        var nid = new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hWnd = hwnd,
            uID = 1,
            uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = WmTrayCallback,
            hIcon = LoadIconW(IntPtr.Zero, (IntPtr)32512), // IDI_APPLICATION
            szTip = "OpenShareBridge (NFC Сервер)"
        };
        Shell_NotifyIconW(NimAdd, ref nid);
    }

    private static void RemoveTrayIcon(IntPtr hwnd)
    {
        var nid = new NotifyIconData
        {
            cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
            hWnd = hwnd,
            uID = 1
        };
        Shell_NotifyIconW(NimDelete, ref nid);
    }

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NotifyIconData lpData);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenu(
        IntPtr hMenu, uint uFlags, int x, int y, int nReserved, IntPtr hWnd, IntPtr prcRect);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("uxtheme.dll", EntryPoint = "#135", SetLastError = true)]
    private static extern int SetPreferredAppMode(int preferredAppMode);

    [DllImport("uxtheme.dll", EntryPoint = "#136", SetLastError = true)]
    private static extern void FlushMenuThemes();

    private static void EnableDarkModeMenus()
    {
        try
        {
            SetPreferredAppMode(1); // AllowDark
            FlushMenuThemes();
        }
        catch
        {
            // Ignore on older Windows versions
        }
    }
}
