using System.Runtime.InteropServices;
using System.Text;

namespace KoalaShot;

internal enum GameMode { Auto, SempreEmTelaCheia, Desligado }

/// <summary>O que está em tela cheia agora, se houver algo.</summary>
internal readonly record struct FullscreenInfo(IntPtr Monitor, Rectangle Bounds, bool Covers, bool Exclusive, bool MouseTaken)
{
    /// <summary>true = não abrir nada por cima: o jogo perderia o foco e minimizaria.</summary>
    public bool IsGame(GameMode mode) => mode switch
    {
        GameMode.Desligado => false,
        GameMode.SempreEmTelaCheia => Covers || Exclusive,
        _ => Exclusive || (Covers && MouseTaken),
    };

    public static FullscreenInfo Detect()
    {
        IntPtr hwnd = Native.GetForegroundWindow();
        IntPtr monitor = Native.MonitorFromWindow(hwnd, 2);
        Rectangle bounds = Native.MonitorBounds(monitor);
        if (hwnd == IntPtr.Zero) return new(monitor, bounds, false, false, false);

        var name = new StringBuilder(64);
        Native.GetClassName(hwnd, name, 64);
        bool desktop = name.ToString() is "Progman" or "WorkerW";
        const int caption = 0x00C00000; // janela comum maximizada tem barra de título; tela cheia não
        bool covers = !desktop
            && (Native.GetWindowLong(hwnd, -16) & caption) != caption
            && Native.GetWindowRect(hwnd, out var r) && r.ToRectangle().Contains(bounds);
        bool exclusive = Native.SHQueryUserNotificationState(out int state) == 0 && state == 3; // QUNS_RUNNING_D3D_FULL_SCREEN

        // Jogo em ação esconde o mouse ou o prende na janela.
        var cursor = new Native.CURSORINFO { cbSize = Marshal.SizeOf<Native.CURSORINFO>() };
        bool hidden = Native.GetCursorInfo(ref cursor) && (cursor.flags & 1) == 0;
        bool clipped = Native.GetClipCursor(out var clip) && !clip.ToRectangle().Contains(SystemInformation.VirtualScreen);
        return new(monitor, bounds, covers, exclusive, hidden || clipped);
    }
}
