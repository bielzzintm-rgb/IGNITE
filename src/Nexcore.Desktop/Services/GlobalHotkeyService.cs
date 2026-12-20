using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Nexcore.Desktop.Services;

/// <summary>
/// Lightweight Win32 RegisterHotKey listener for toggling the external IGNITE HUD (default Ctrl+Shift+H, F22).
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int HOTKEY_ID = 0x4947; // "IG"
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_NOREPEAT = 0x4000;
    private const uint VK_H = 0x48;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint hWnd, int id);

    private HwndSource? _source;
    private bool _registered;
    private bool _disposed;

    public event EventHandler? HudHotkeyPressed;
    public bool IsRegistered => _registered;
    public string ActiveShortcutLabel { get; private set; } = "Ctrl+Shift+H";

    public bool TryRegisterHudHotkey(uint modifiers = MOD_CONTROL | MOD_SHIFT, uint virtualKey = VK_H, string label = "Ctrl+Shift+H")
    {
        Unregister();
        if (_disposed) return false;

        var parameters = new HwndSourceParameters("IGNITE_HotkeyWindow")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);

        _registered = RegisterHotKey(_source.Handle, HOTKEY_ID, modifiers | MOD_NOREPEAT, virtualKey);
        if (!_registered)
        {
            // L-07 fix: do not leak HwndSource if hotkey registration fails
            _source.Dispose();
            _source = null;
        }
        ActiveShortcutLabel = label;
        return _registered;
    }

    public void Unregister()
    {
        if (_registered && _source is not null)
        {
            _ = UnregisterHotKey(_source.Handle, HOTKEY_ID);
            _registered = false;
        }
        _source?.Dispose();
        _source = null;
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
        {
            HudHotkeyPressed?.Invoke(this, EventArgs.Empty);
            handled = true;
        }
        return nint.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unregister();
    }
}
