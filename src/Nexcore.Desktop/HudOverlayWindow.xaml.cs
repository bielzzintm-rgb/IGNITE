using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Nexcore.Desktop;

/// <summary>
/// Real external borderless transparent Always-On-Top WPF HUD overlay (IGNITE 4.0 F22, AC84-AC85).
/// Zero DLL injection into game or anti-cheat processes. Supports Win32 WS_EX_TRANSPARENT click-through
/// mode, unlock-to-drag positioning, 4 themes via DynamicResource, and explicit fullscreen-exclusive fallback note.
/// </summary>
public partial class HudOverlayWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    private bool _clickThrough = true;

    public bool IsClickThrough => _clickThrough;

    public HudOverlayWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ApplyWindowExtendedStyle();
    }

    public void SetClickThrough(bool enabled)
    {
        _clickThrough = enabled;
        ModeBadgeText.Text = enabled ? "CLICK-THROUGH" : "ARRASTÁVEL";
        ApplyWindowExtendedStyle();
    }

    public void UpdateMetrics(
        string fpsText,
        string onePctText,
        string p99Text,
        string cpuText,
        string gpuText,
        string tempText,
        string ramText,
        bool isPreliminary,
        string? note = null)
    {
        FpsValueText.Text = fpsText;
        OnePctValueText.Text = onePctText;
        P99ValueText.Text = p99Text;
        CpuHudText.Text = cpuText;
        GpuHudText.Text = gpuText;
        TempHudText.Text = tempText;
        RamHudText.Text = ramText;
        FooterNoteText.Text = !string.IsNullOrWhiteSpace(note)
            ? note
            : isPreliminary
                ? "Preliminar (< 1000 quadros) • Externo sem injeção • Ctrl+Shift+H"
                : "Externo sem injeção • Borderless/Janela • Ctrl+Shift+H";
    }

    private void ApplyWindowExtendedStyle()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero) return;

        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        exStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        if (_clickThrough)
        {
            exStyle |= WS_EX_TRANSPARENT;
        }
        else
        {
            exStyle &= ~WS_EX_TRANSPARENT;
        }
        _ = SetWindowLong(hwnd, GWL_EXSTYLE, exStyle);
    }

    private void HudBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_clickThrough && e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
