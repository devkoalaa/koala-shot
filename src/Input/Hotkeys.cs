using System.Runtime.InteropServices;

namespace KoalaShot;

/// <summary>
/// Dois caminhos independentes para cada atalho:
///  1. um gancho de teclado, que chega antes da Ferramenta de Captura do Windows e de jogos que bloqueiam atalhos;
///  2. RegisterHotKey, que cobre o gancho caso o Windows o derrube ou o jogo rode como administrador.
/// O gancho vive em thread própria e é reinstalado periodicamente.
/// </summary>
internal sealed class Hotkeys : NativeWindow, IDisposable
{
    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_ESCAPE = 0x1B, VK_TAB = 0x09;
    private const uint MOD_NOREPEAT = 0x4000;
    private const int RepeatWindowMs = 1100; // maior atraso de repetição que o Windows permite, com folga

    private readonly SynchronizationContext _ui;
    private readonly Native.HookProc _proc; // referência viva: o GC não pode recolher o callback
    private volatile Binding[] _bindings = Array.Empty<Binding>();
    private ApplicationContext? _loop;
    private IntPtr _hook;
    private int _heldKey, _heldTime;

    public event Action<CaptureMode>? Triggered;
    public event Action? EscapePressed;
    public volatile bool OverlayOpen;

    /// <summary>Enquanto preenchido, toda combinação vai para cá em vez de disparar (tela de atalhos).</summary>
    public volatile Action<Shortcut>? Recorder;

    public Hotkeys()
    {
        _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Precisa da thread de interface");
        _proc = OnKey;
        CreateHandle(new CreateParams());
        var thread = new Thread(HookLoop) { IsBackground = true, Name = "KoalaHook", Priority = ThreadPriority.AboveNormal };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public void SetBindings(Binding[] bindings)
    {
        for (int i = 0; i < _bindings.Length; i++) Native.UnregisterHotKey(Handle, i + 1);
        _bindings = bindings;
        for (int i = 0; i < bindings.Length; i++)
        {
            var s = bindings[i].Shortcut;
            if (!Native.RegisterHotKey(Handle, i + 1, (uint)s.Mods | MOD_NOREPEAT, (uint)s.Key))
                Log.Write($"{s}: outro programa já registrou ({Marshal.GetLastWin32Error()}); vale o gancho de teclado");
        }
    }

    private void HookLoop()
    {
        Reinstall();
        using var timer = new System.Windows.Forms.Timer { Interval = 30_000 };
        timer.Tick += (_, _) => Reinstall();
        timer.Start();
        _loop = new ApplicationContext();
        Application.Run(_loop);
        if (_hook != IntPtr.Zero) Native.UnhookWindowsHookEx(_hook);
    }

    private void Reinstall()
    {
        IntPtr fresh = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _proc, Native.GetModuleHandle(null), 0);
        if (fresh == IntPtr.Zero) { Log.Write($"Gancho de teclado falhou ({Marshal.GetLastWin32Error()})"); return; }
        if (_hook != IntPtr.Zero) Native.UnhookWindowsHookEx(_hook);
        _hook = fresh;
    }

    private IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var key = Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam);
            if (ShouldSwallow((int)wParam, key.vkCode, key.time)) return 1;
        }
        return Native.CallNextHookEx(_hook, code, wParam, lParam);
    }

    /// <summary>true = a tecla é nossa e não segue para o Windows nem para o jogo.</summary>
    private bool ShouldSwallow(int msg, int vk, int time)
    {
        if (vk is (>= VK_SHIFT and <= VK_MENU) or VK_LWIN or VK_RWIN or (>= 0xA0 and <= 0xA5) or Native.DummyKey) return false;

        if (msg is Native.WM_KEYUP or Native.WM_SYSKEYUP)
        {
            if (_heldKey != vk) return false;
            _heldKey = 0;
            return true;
        }

        // Repetição da tecla segurada. O prazo evita ignorar o próximo aperto se o "soltar" se perder.
        if (_heldKey == vk && unchecked(time - _heldTime) < RepeatWindowMs) { _heldTime = time; return true; }

        var recorder = Recorder;
        if (recorder is null && OverlayOpen && vk == VK_ESCAPE)
        {
            _ui.Post(_ => EscapePressed?.Invoke(), null);
            return Hold(vk, time);
        }

        var pressed = new Shortcut(CurrentMods(), (Keys)vk);
        if (recorder is not null)
        {
            if (vk == VK_TAB && (pressed.Mods & ~Mods.Shift) is Mods.None or Mods.Alt) return false; // navegar continua valendo
            Post(pressed, () => recorder(pressed));
            return Hold(vk, time);
        }
        foreach (var b in _bindings)
        {
            if (b.Shortcut != pressed) continue;
            Post(pressed, () => Triggered?.Invoke(b.Mode));
            return Hold(vk, time);
        }
        return false;
    }

    private bool Hold(int vk, int time)
    {
        _heldKey = vk;
        _heldTime = time;
        return true;
    }

    private static Mods CurrentMods()
    {
        var m = Mods.None;
        if (Native.IsDown(VK_MENU)) m |= Mods.Alt;
        if (Native.IsDown(VK_CONTROL)) m |= Mods.Ctrl;
        if (Native.IsDown(VK_SHIFT)) m |= Mods.Shift;
        if (Native.IsDown(VK_LWIN) || Native.IsDown(VK_RWIN)) m |= Mods.Win;
        return m;
    }

    private void Post(Shortcut pressed, Action action) => _ui.Post(_ =>
    {
        // Soltar Win ou Alt sozinhos abriria o Iniciar ou o menu do programa. Sem eles, nada é injetado.
        if ((pressed.Mods & (Mods.Win | Mods.Alt)) != 0) Native.TapDummyKey();
        action();
    }, null);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg != Native.WM_HOTKEY) { base.WndProc(ref m); return; }
        int i = (int)m.WParam - 1;
        if (Recorder is null && i >= 0 && i < _bindings.Length) Triggered?.Invoke(_bindings[i].Mode);
    }

    public void Dispose()
    {
        SetBindings(Array.Empty<Binding>());
        _loop?.ExitThread();
        DestroyHandle();
    }
}
