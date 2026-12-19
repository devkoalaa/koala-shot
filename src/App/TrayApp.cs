using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Imaging;

namespace KoalaShot;

internal sealed class TrayApp : ApplicationContext
{
    private readonly Settings _settings = Settings.Load();
    private readonly Hotkeys _hotkeys;
    private readonly NotifyIcon _tray;
    private readonly Panel _panel;
    private readonly RegisteredWaitHandle _wait;
    private readonly System.Windows.Forms.Timer _updates = new() { Interval = 20_000 }; // primeira olhada logo depois de abrir
    private Version? _announced; // atualização já avisada: não repete o aviso a cada olhada
    private Overlay? _overlay;
    private Toast? _toast;
    private Bitmap? _source; // última captura inteira, de onde se recorta
    private Bitmap? _last;   // última imagem entregue (pode ser um recorte de _source)
    private bool _busy;
    private CaptureMode? _next; // apertado enquanto a captura anterior ainda era salva

    public TrayApp(EventWaitHandle openSignal, bool quiet)
    {
        _hotkeys = new Hotkeys();
        _hotkeys.Triggered += m => _ = CaptureAsync(m, byShortcut: true);
        _hotkeys.EscapePressed += () => _overlay?.Cancel();

        _panel = new Panel(new PanelHost
        {
            Settings = _settings,
            Hotkeys = _hotkeys,
            Last = () => _last,
            Capture = mode => _ = CaptureAsync(mode),
            CopyAgain = () => _ = CopyAgainAsync(),
            OpenFolder = OpenFolder,
            ShortcutsChanged = () => { _settings.Save(); _hotkeys.SetBindings(_settings.Bindings()); },
            RestartAsAdmin = RestartAsAdmin,
            Exit = ExitThread,
        });

        // Abrir o programa de novo (atalho, barra de tarefas) mostra o painel.
        var ui = SynchronizationContext.Current!;
        _wait = ThreadPool.RegisterWaitForSingleObject(openSignal,
            (_, _) => ui.Post(_ => _panel.Open(), null), null, -1, false);

        var menu = DarkMenu.Create();
        menu.Items.Add(Item("Abrir Koala Shot", _panel.Open));
        menu.Items.Add(Item("Atalhos", () => { _panel.Open(); _panel.Page = 1; }));
        menu.Items.Add(Item("Ajustes", () => { _panel.Open(); _panel.Page = 2; }));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Capturar área", () => _ = CaptureFromMenuAsync(CaptureMode.Area)));
        menu.Items.Add(Item("Capturar monitor inteiro", () => _ = CaptureFromMenuAsync(CaptureMode.Monitor)));
        foreach (var mode in new[] { CaptureMode.Monitor1, CaptureMode.Monitor2 })
        {
            var item = Item("", () => _ = CaptureFromMenuAsync(mode));
            menu.Items.Add(item);
            menu.Opening += (_, _) =>
            {
                item.Visible = Screen.AllScreens.Length > 1;
                item.Text = $"Capturar monitor {1 + (mode - CaptureMode.Monitor1)} ({Monitors.Where(mode)})";
            };
        }
        menu.Items.Add(new ToolStripSeparator());
        var update = Item("", () => { if (Updater.Pending is null) _ = CheckForUpdateAsync(asked: true); else Restart(); });
        menu.Items.Add(update);
        menu.Opening += (_, _) => update.Text = Updater.Pending is { } v ? $"Reiniciar para atualizar ({v})" : $"Procurar atualização (versão {AppVersion.Text})";
        menu.Items.Add(Item("Sair", ExitThread));

        _tray = new NotifyIcon { Icon = KoalaIcon.Tray(), Text = "Koala Shot", ContextMenuStrip = menu, Visible = true };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) _panel.Toggle(); };

        _hotkeys.SetBindings(_settings.Bindings());
        IntPtr primary = Native.MonitorFromWindow(IntPtr.Zero, 1);
        Task.Run(() => DesktopDuplication.Prepare(primary));
        Log.Write($"Koala Shot {AppVersion.Text} iniciado{(Environment.IsPrivilegedProcess ? " como administrador" : "")}");

        Updater.CleanUp();
        _updates.Tick += (_, _) =>
        {
            _updates.Interval = 6 * 60 * 60 * 1000; // depois, de seis em seis horas
            _ = CheckForUpdateAsync(asked: false);
        };
        _updates.Start();

        if (!quiet) _panel.Open();
    }

    private static ToolStripMenuItem Item(string text, Action action) => new(text, null, (_, _) => action());

    private void RestartAsAdmin()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--wait {Environment.ProcessId}") { UseShellExecute = true, Verb = "runas" });
            ExitThread();
        }
        catch (Win32Exception ex) { Log.Write("Não reabriu como administrador: " + ex.Message); } // inclui "Não" na pergunta do Windows
    }

    /// <summary>Fecha e abre de novo, já na versão que o atualizador deixou no lugar.</summary>
    private void Restart()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--wait {Environment.ProcessId}") { UseShellExecute = true });
            ExitThread();
        }
        catch (Exception ex)
        {
            Log.Write("Não reiniciou: " + ex.Message);
            Notify(new Toast("Não deu para reiniciar", "Feche e abra o Koala Shot para atualizar.", error: true));
        }
    }

    /// <summary>asked = a pessoa pediu pelo menu: responde sempre. Sozinho, só fala quando há versão nova.</summary>
    private async Task CheckForUpdateAsync(bool asked)
    {
        if (!asked && !_settings.AutoUpdate) return;
        var result = await Updater.CheckAsync();
        bool inGame = FullscreenInfo.Detect().IsGame(_settings.GameMode); // no meio do jogo nada aparece; o menu da bandeja guarda o recado

        switch (result.Outcome)
        {
            case UpdateOutcome.Ready when asked || (result.Version != _announced && !inGame && !_busy):
                _announced = result.Version;
                Notify(new Toast("Atualização pronta", $"Versão {result.Version} baixada.\nClique para reiniciar agora.", onClick: Restart, seconds: 12));
                break;
            case UpdateOutcome.UpToDate when asked:
                Notify(new Toast("Já está atualizado", $"Você usa a versão {AppVersion.Text}."));
                break;
            case UpdateOutcome.Failed when asked:
                Notify(new Toast("Não deu para atualizar", $"{result.Error}\nClique para baixar pelo site.", error: true,
                    onClick: () => Process.Start(new ProcessStartInfo(Updater.ReleasesPage) { UseShellExecute = true })));
                break;
        }
    }

    private async Task CaptureFromMenuAsync(CaptureMode mode)
    {
        await Task.Delay(200); // deixa o menu sumir da tela
        await CaptureAsync(mode);
    }

    /// <summary>Pelo atalho, a foto é do que está na tela, inclusive o painel. Pelos botões, o painel sai da frente.</summary>
    private async Task CaptureAsync(CaptureMode mode, bool byShortcut = false)
    {
        if (_busy)
        {
            if (byShortcut && _overlay is null && mode is not (CaptureMode.Area or CaptureMode.CropLast)) _next = mode;
            return;
        }
        _busy = true;
        bool inGame = false;
        try
        {
            bool withPanel = byShortcut && _panel.Visible && mode != CaptureMode.CropLast;
            if (!withPanel) _panel.HideNow();
            var full = FullscreenInfo.Detect();
            inGame = full.IsGame(_settings.GameMode);
            if (inGame) _panel.HideNow();

            if (mode == CaptureMode.CropLast)
            {
                // No meio do jogo não dá para abrir a seleção sem minimizar: fica para depois.
                if (_source is null || inGame) { if (inGame) GameFeedback(false); return; }
                CloseToast();
                if (CropLast() is { } cropped) await DeliverAsync(cropped, _settings.SaveToDisk, inGame);
                return;
            }

            var chosen = Monitors.Find(mode);
            if (Monitors.IsNumbered(mode) && chosen is null)
            {
                if (inGame) GameFeedback(false);
                else Notify(new Toast($"Cadê o monitor {1 + (mode - CaptureMode.Monitor1)}?", "Ele não está conectado agora.", error: true));
                return;
            }

            Bitmap? result;
            if (inGame)
            {
                result = ScreenGrabber.Game(chosen is null || chosen.Bounds == full.Bounds ? full : Monitors.Info(chosen));
                if (ScreenGrabber.IsBlack(result)) Log.Write("A imagem do jogo veio toda preta");
            }
            else
            {
                CloseToast();
                Native.DwmFlush(); // o aviso anterior não pode sair na foto
                result = CaptureDesktop(mode, full, withPanel);
            }
            if (result is null) return;

            if (!ReferenceEquals(_last, _source)) _last?.Dispose();
            _source?.Dispose();
            _last = _source = result;
            await DeliverAsync(result, _settings.SaveToDisk, inGame);
        }
        catch (Exception ex)
        {
            Log.Write("Captura falhou: " + ex);
            if (inGame) GameFeedback(false);
            else Notify(new Toast("Não deu para capturar", ex.Message, error: true));
        }
        finally { _panel.HideNow(); FreeMemory(); Finish(); }
    }

    private void Finish()
    {
        _busy = false;
        if (_next is not { } mode) return;
        _next = null;
        _ = CaptureAsync(mode, byShortcut: true);
    }

    /// <summary>Cada captura usa dezenas de MB por um instante; parado na bandeja, o app devolve tudo.</summary>
    private static void FreeMemory()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
    }

    private Bitmap? CaptureDesktop(CaptureMode mode, FullscreenInfo full, bool withPanel)
    {
        var screen = SystemInformation.VirtualScreen;
        var area = (Monitors.Find(mode) ?? Screen.FromPoint(Cursor.Position)).Bounds;
        if (withPanel) _panel.ShowInCaptures();
        if (mode == CaptureMode.Window && withPanel && Native.GetForegroundWindow() == _panel.Handle)
            area = Rectangle.Intersect(_panel.ShapeBounds, screen);
        else if (mode == CaptureMode.Window
            && Native.DwmGetWindowAttribute(Native.GetForegroundWindow(), 9, out Native.RECT window, 16) == 0)
        {
            var visible = Rectangle.Intersect(window.ToRectangle(), screen);
            if (visible.Width > 0 && visible.Height > 0) area = visible;
        }
        area.Offset(-screen.X, -screen.Y);

        using var shot = ScreenGrabber.Everything(screen, full);
        _panel.HideNow(); // já saiu na foto; não pode ficar por cima da seleção
        if (mode == CaptureMode.Area) area = Select(shot, screen, null);
        return area.IsEmpty ? null : ScreenGrabber.Crop(shot, area);
    }

    /// <summary>Mostra a última captura centralizada sobre fundo escuro, em tamanho real, para recortar.</summary>
    private Bitmap? CropLast()
    {
        var screen = SystemInformation.VirtualScreen;
        var m = Screen.FromPoint(Cursor.Position).Bounds;
        var size = _source!.Size;
        if (size.Width > screen.Width || size.Height > screen.Height)
            throw new InvalidOperationException("A última captura é maior que a tela atual.");
        var place = new Rectangle(
            Math.Clamp(m.X - screen.X + (m.Width - size.Width) / 2, 0, screen.Width - size.Width),
            Math.Clamp(m.Y - screen.Y + (m.Height - size.Height) / 2, 0, screen.Height - size.Height), size.Width, size.Height);

        using var canvas = new Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.FromArgb(40, 46, 52));
            g.DrawImage(_source, place, 0, 0, size.Width, size.Height, GraphicsUnit.Pixel);
        }
        var area = Select(canvas, screen, place);
        if (area.IsEmpty) return null;

        var cropped = ScreenGrabber.Crop(canvas, area);
        if (!ReferenceEquals(_last, _source)) _last?.Dispose();
        return _last = cropped;
    }

    private Rectangle Select(Bitmap image, Rectangle screen, Rectangle? limit)
    {
        IntPtr previous = Native.GetForegroundWindow();
        using (_overlay = new Overlay(image, screen, limit, draw: limit is not null)) // o último print já abre para desenhar; recortar é uma ferramenta da barra
        {
            _hotkeys.OverlayOpen = true;
            try { return _overlay.ShowDialog() == DialogResult.OK ? _overlay.Selection : Rectangle.Empty; }
            finally
            {
                _hotkeys.OverlayOpen = false;
                _overlay = null;
                Native.SetForegroundWindow(previous); // devolve o foco a quem estava usando
            }
        }
    }

    private async Task CopyAgainAsync()
    {
        if (_busy || _last is null) return;
        _busy = true;
        try { await DeliverAsync(_last, save: false, inGame: false); }
        catch (Exception ex)
        {
            Log.Write("Recópia falhou: " + ex);
            Notify(new Toast("Não deu para copiar", ex.Message, error: true));
        }
        finally { Finish(); }
    }

    /// <summary>Salva e copia. Uma falha em um dos dois nunca impede o outro.</summary>
    private async Task DeliverAsync(Bitmap image, bool save, bool inGame)
    {
        using var ms = new MemoryStream();
        image.Save(ms, ImageFormat.Png);
        byte[] png = ms.ToArray();

        string? file = null, saveError = null;
        if (save)
        {
            try
            {
                Directory.CreateDirectory(_settings.Folder);
                string path = Path.Combine(_settings.Folder, $"Koala {DateTime.Now:yyyy-MM-dd HH.mm.ss.fff}.png");
                await File.WriteAllBytesAsync(path, png);
                file = path;
            }
            catch (Exception ex) { saveError = ex.Message; Log.Write("Não salvou o arquivo: " + ex.Message); }
        }

        var copy = await ClipboardWriter.CopyAsync(_hotkeys.Handle, image, png);
        Log.Write($"Captura {image.Width}x{image.Height}{(inGame ? " em jogo" : "")}: cópia={(copy.Ok ? "ok" : copy.Error)} arquivo={(file is null ? "não" : "ok")}");

        if (inGame) { GameFeedback(copy.Ok && saveError is null && !ScreenGrabber.IsBlack(image)); return; }

        Action? open = file is null ? null : () => Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
        if (!copy.Ok)
            Notify(new Toast("Não copiou!", $"{copy.Error}. " + (file is null ? "Use \"Copiar última captura de novo\"." : "Imagem salva: clique para abrir."), true, image, open));
        else if (saveError is not null)
            Notify(new Toast("Copiado, mas não salvo", saveError, true, image));
        else
            Notify(new Toast("Copiado!", $"{image.Width} × {image.Height}" + (file is null ? "" : "\nClique para abrir o arquivo"), false, image, open));
    }

    /// <summary>Em jogo nada aparece na tela, para não tirar o foco: só o som.</summary>
    private void GameFeedback(bool ok) { if (_settings.GameSound) Sounds.Play(ok); }

    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(_settings.Folder);
            Process.Start(new ProcessStartInfo(_settings.Folder) { UseShellExecute = true });
        }
        catch (Exception ex) { Notify(new Toast("Não abriu a pasta", ex.Message, error: true)); }
    }

    private void Notify(Toast toast)
    {
        CloseToast();
        _toast = toast;
        toast.Open();
    }

    private void CloseToast()
    {
        if (_toast is { IsDisposed: false }) _toast.Close();
        _toast = null;
    }

    protected override void ExitThreadCore()
    {
        _wait.Unregister(null);
        _updates.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        CloseToast();
        _panel.Dispose();
        _hotkeys.Dispose();
        base.ExitThreadCore();
    }
}
