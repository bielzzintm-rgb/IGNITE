using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Nexcore.Desktop.Services;

/// <summary>
/// Zero-WinForms, lightweight Win32 Shell_NotifyIconW system tray service for IGNITE 4.0 (F23, AC77-AC78, DEC-002).
/// Provides: Abrir IGNITE, Mostrar/ocultar HUD, Pausar/retomar monitoramento, Sair do agente.
/// Avoids loading System.Windows.Forms (~20 MB Working Set savings).
/// </summary>
public sealed class SystemTrayService : IDisposable
{
    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint WM_USER_TRAY = 0x0400 + 42;
    private const int WM_POWERBROADCAST = 0x0218;
    private const int PBT_APMRESUMEAUTOMATIC = 0x0012;
    private const int PBT_APMRESUMESUSPEND = 0x0007;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;
    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x00000010;
    private const uint LR_DEFAULTSIZE = 0x00000040;
    private const int IDI_APPLICATION = 32512;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadImageW(nint hInst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(string lpszFile, int nIconIndex, nint[]? phiconLarge, nint[]? phiconSmall, uint nIcons);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint LoadIconW(nint hInstance, nint lpIconName);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint hIcon);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);

    private HwndSource? _messageWindow;
    private nint _hIcon;
    private bool _ownsIcon;
    private bool _installed;
    private bool _disposed;
    private ContextMenu? _menu;
    private MenuItem? _pauseItem;
    private MenuItem? _hudItem;

    public event EventHandler? OpenRequested;
    public event EventHandler? ToggleHudRequested;
    public event EventHandler? TogglePauseRequested;
    public event EventHandler? ExitRequested;
    public event EventHandler? SystemResumed;

    public bool IsInstalled => _installed;

    public void Initialize(string tooltip = "IGNITE 4.0 • Monitoramento ativo")
    {
        if (_installed || _disposed) return;

        var parameters = new HwndSourceParameters("IGNITE_TrayMessageWindow")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);

        _hIcon = LoadTrayIcon(out _ownsIcon);
        BuildContextMenu();

        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _messageWindow.Handle,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_USER_TRAY,
            hIcon = _hIcon,
            szTip = TruncateTip(tooltip)
        };

        _installed = Shell_NotifyIconW(NIM_ADD, ref data);
    }

    public void UpdateStatus(string tooltip, bool isPaused, bool isHudVisible)
    {
        if (_pauseItem is not null)
        {
            _pauseItem.Header = isPaused ? "Retomar monitoramento" : "Pausar monitoramento";
        }
        if (_hudItem is not null)
        {
            _hudItem.Header = isHudVisible ? "Ocultar HUD externo" : "Mostrar HUD externo";
        }

        if (!_installed || _messageWindow is null) return;

        var data = new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _messageWindow.Handle,
            uID = 1,
            uFlags = NIF_TIP,
            szTip = TruncateTip(tooltip)
        };
        Shell_NotifyIconW(NIM_MODIFY, ref data);
    }

    private void BuildContextMenu()
    {
        var openItem = new MenuItem { Header = "Abrir IGNITE" };
        openItem.Click += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);

        _hudItem = new MenuItem { Header = "Mostrar HUD externo" };
        _hudItem.Click += (_, _) => ToggleHudRequested?.Invoke(this, EventArgs.Empty);

        _pauseItem = new MenuItem { Header = "Pausar monitoramento" };
        _pauseItem.Click += (_, _) => TogglePauseRequested?.Invoke(this, EventArgs.Empty);

        var exitItem = new MenuItem { Header = "Sair do agente" };
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        _menu = new ContextMenu();
        _menu.Items.Add(openItem);
        _menu.Items.Add(_hudItem);
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(exitItem);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WM_POWERBROADCAST)
        {
            int ev = unchecked((int)wParam.ToInt64());
            if (ev is PBT_APMRESUMEAUTOMATIC or PBT_APMRESUMESUSPEND)
            {
                SystemResumed?.Invoke(this, EventArgs.Empty);
            }
        }
        else if (msg == WM_USER_TRAY)
        {
            int mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouseMsg == WM_LBUTTONDBLCLK)
            {
                OpenRequested?.Invoke(this, EventArgs.Empty);
                handled = true;
            }
            else if (mouseMsg == WM_RBUTTONUP && _menu is not null)
            {
                SetForegroundWindow(hwnd);
                _menu.IsOpen = true;
                handled = true;
            }
        }
        return nint.Zero;
    }

    private static nint LoadTrayIcon(out bool ownsIcon)
    {
        string icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "ignite.ico");
        if (File.Exists(icoPath))
        {
            nint h = LoadImageW(nint.Zero, icoPath, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);
            if (h != nint.Zero)
            {
                ownsIcon = true;
                return h;
            }
        }

        // L-05 fix: extract small icon from running EXE cleanly via ExtractIconExW
        string? exe = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
        {
            var small = new nint[1];
            if (ExtractIconExW(exe, 0, null, small, 1) > 0 && small[0] != nint.Zero)
            {
                ownsIcon = true;
                return small[0];
            }
        }

        ownsIcon = false;
        return LoadIconW(nint.Zero, (nint)IDI_APPLICATION);
    }

    private static string TruncateTip(string s) =>
        string.IsNullOrEmpty(s) ? "IGNITE 4.0" : (s.Length <= 120 ? s : s[..120]);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_installed && _messageWindow is not null)
        {
            var data = new NOTIFYICONDATAW
            {
                cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _messageWindow.Handle,
                uID = 1
            };
            Shell_NotifyIconW(NIM_DELETE, ref data);
            _installed = false;
        }

        if (_ownsIcon && _hIcon != nint.Zero)
        {
            DestroyIcon(_hIcon);
            _hIcon = nint.Zero;
        }

        _messageWindow?.Dispose();
        _messageWindow = null;
    }
}
