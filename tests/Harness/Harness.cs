using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KoalaShot.Tests;

/// <summary>
/// Harness game exclusive|borderless segundos arquivo-de-status
/// Harness shortcuts arquivo-de-status
/// Harness grab pasta
/// Harness offline pasta [fundo.png]
/// </summary>
internal static class Harness
{
    /// <summary>Harness offline pasta: regras, configuração e desenho da tela de atalhos, sem mostrar nada.</summary>
    private static void Offline(string folder, string? wallpaper)
    {
        var lines = new List<string>();
        void Check(string name, bool ok, string extra = "") => lines.Add($"{(ok ? "OK   " : "FALHA")}  {name}  {extra}");
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        foreach (var (mods, key, safe, name) in new[]
        {
            (Mods.None, Keys.A, false, "A"), (Mods.Shift, Keys.A, false, "Shift+A"), (Mods.Ctrl | Mods.Shift, Keys.X, true, "Ctrl+Shift+X"),
            (Mods.None, Keys.F9, true, "F9"), (Mods.None, Keys.PrintScreen, true, "Print Screen"), (Mods.Win | Mods.Shift, Keys.S, true, "Win+Shift+S"),
            (Mods.None, Keys.NumPad5, true, "Num 5"), (Mods.None, Keys.Enter, false, "Enter"), (Mods.Alt, Keys.D1, true, "Alt+1"),
        })
        {
            var s = new Shortcut(mods, key);
            Check($"regra {name}", s.IsSafe == safe && s.ToString() == name, s.ToString());
        }

        var settings = new Settings { GameMode = GameMode.SempreEmTelaCheia, GameSound = false };
        settings.Shortcuts[CaptureMode.Area] = new Shortcut?[] { new(Mods.Ctrl | Mods.Alt, Keys.F8), null };
        settings.Save();
        var back = Settings.Load();
        Check("configuração grava e volta igual", back.Bindings().SequenceEqual(settings.Bindings()) && back.GameMode == settings.GameMode && !back.GameSound);
        string file = Path.Combine(AppData.Folder, "koala-shot.json");
        File.WriteAllText(file, "{ \"SaveToDisk\": false }");
        Check("configuração parcial completa com o padrão", Settings.Load() is { SaveToDisk: false } part && part.Bindings().Length == 7);
        File.WriteAllText(file, "lixo");
        Check("configuração estragada volta ao padrão", Settings.Load().Bindings().Length == 7);
        File.WriteAllText(file, "{ \"Shortcuts\": { \"Area\": [ { \"Mods\": \"None\", \"Key\": \"F9\" }, null ], \"Window\": [ { \"Mods\": \"Shift, Win\", \"Key\": \"D1\" }, null ] } }");
        var old = Settings.Load().Shortcuts;
        Check("configuração antiga ganha os monitores sem tomar atalho em uso", old[CaptureMode.Area][0]?.Key == Keys.F9 && old[CaptureMode.Window][0] == new Shortcut(Mods.Win | Mods.Shift, Keys.D1)
            && old[CaptureMode.Monitor1][0] is null && old[CaptureMode.Monitor2][0] == new Shortcut(Mods.Win | Mods.Shift, Keys.D2));
        File.Delete(file);

        using var hotkeys = new Hotkeys();
        using var wall = wallpaper is null ? Wallpaper() : new Bitmap(wallpaper);
        Bitmap? last = null;
        var host = Host(new Settings(), hotkeys, () => last, () => { });
        using (var panel = new Panel(host))
        {
            void Shot(string name, Bitmap back, float zoom) { using var b = panel.Preview(back, new Point(20, 20), zoom); b.Save(Path.Combine(folder, name)); }
            using var area = wall.Clone(new Rectangle(0, 0, Math.Min(wall.Width, 550), Math.Min(wall.Height, 700)), System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using var white = new Bitmap(550, 700);
            using (var g = Graphics.FromImage(white)) g.Clear(Color.White);
            Shot("painel-vazio.png", area, 1);
            last = wall;
            Shot("painel-1.png", area, 1);
            Shot("painel-claro.png", white, 1);
            Check("alvos do painel", panel.Targets.Count() == 9, string.Join(" ", panel.Targets.Select(t => t.Id)));
            panel.Page = 1; Shot("painel-2.png", area, 1);
            panel.Page = 2; Shot("painel-3.png", area, 1);
            using var big = new Bitmap(800, 960);
            using (var g = Graphics.FromImage(big)) g.DrawImage(wall, 0, 0, 1600, 960);
            Shot("painel-150.png", big, 1.5f);
        }
        using (var strip = wall.Clone(new Rectangle(0, 0, 480, 200), System.Drawing.Imaging.PixelFormat.Format32bppRgb))
        {
            using var ok = new Toast("Copiado!", "1920 × 1080\nClique para abrir o arquivo", false, wall, () => { });
            using (var b = ok.Preview(strip, new Point(10, 10), 1)) b.Save(Path.Combine(folder, "aviso.png"));
            using var bad = new Toast("Não copiou!", "Área de transferência travada por Discord. Imagem salva: clique para abrir.", true, wall);
            using (var b = bad.Preview(strip, new Point(10, 10), 1)) b.Save(Path.Combine(folder, "aviso-erro.png"));
        }
        using (var full = new Bitmap(1920, 1080))
        {
            using (var g = Graphics.FromImage(full)) g.DrawImage(wall, 0, 0, 1920, 1080);
            using var overlay = new Overlay(full, new Rectangle(0, 0, 1920, 1080));
            using var b = overlay.Preview(new Rectangle(620, 320, 700, 420), false);
            b.Save(Path.Combine(folder, "selecao.png"));
            using var editor = new Overlay(full, new Rectangle(0, 0, 1920, 1080));
            using var drawn = editor.PreviewEdit(new Rectangle(620, 320, 700, 420));
            drawn.Save(Path.Combine(folder, "desenho.png"));
        }

        using (var tray = KoalaIcon.Tray())
        using (var b = tray.ToBitmap())
        {
            b.Save(Path.Combine(folder, "bandeja.png"));
            Check("ícone da bandeja no tamanho certo", tray.Size == SystemInformation.SmallIconSize, $"{tray.Width}x{tray.Height}");
        }

        // quanto custa um quadro do vidro no tamanho do painel
        var glass = new Glass(440, 588, 34, 34, 1);
        using (Surface a = new(glass.Width, glass.Height), c = new(glass.Width, glass.Height))
        {
            unsafe
            {
                for (int i = 0; i < 20; i++) glass.Render(a.Bits, c.Bits);
                var clock = Stopwatch.StartNew();
                for (int i = 0; i < 50; i++) glass.Render(a.Bits, c.Bits);
                lines.Add($"vidro: {clock.Elapsed.TotalMilliseconds / 50:0.0} ms por quadro");
            }
        }
        using (var ghost = new Ghost())
            Check("Windows aceita vidro ao vivo", SetWindowDisplayAffinity(ghost.LayeredHandle, 0x11));
        File.WriteAllLines(Path.Combine(folder, "offline.txt"), lines);
    }

    /// <summary>Harness vidro arquivo: o painel sobre página clara, janela escura e as duas lado a lado.</summary>
    private static void Backdrops(string file)
    {
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using var hotkeys = new Hotkeys();
        using var wall = Wallpaper();
        using var sheet = new Bitmap(520 * 3, 668);
        using var all = Graphics.FromImage(sheet);
        for (int i = 0; i < 3; i++)
        {
            using var back = new Bitmap(520, 668, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(back))
            {
                g.Clear(i == 0 ? Color.White : Color.FromArgb(24, 26, 30));
                if (i == 2) g.FillRectangle(Brushes.White, 0, 0, 260, 668);
                using var font = new Font("Segoe UI", 12, GraphicsUnit.Pixel);
                for (int y = 8; y < 668; y += 22)
                    g.DrawString("Texto qualquer de uma janela que está atrás do painel, linha " + y, font, i == 1 ? Brushes.Gainsboro : Brushes.DimGray, 8, y);
            }
            using var panel = new Panel(Host(new Settings(), hotkeys, () => wall, () => { }));
            using var shot = panel.Preview(back, new Point(6, 6), 1);
            all.DrawImage(shot, new Rectangle(520 * i, 0, 520, 668));
        }
        sheet.Save(file);
    }

    /// <summary>Harness eu pasta: o painel precisa sair na própria captura. Não usa teclado, mouse nem área de transferência.</summary>
    private static void Self(string folder)
    {
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        void Pump(int ms) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(2); } }
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var lines = new List<string>();
        using var hotkeys = new Hotkeys();
        using var panel = new Panel(Host(new Settings(), hotkeys, () => null, () => { }));
        var app = (TrayApp)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(TrayApp));
        GC.SuppressFinalize(app);
        typeof(TrayApp).GetField("_panel", any)!.SetValue(app, panel);
        var capture = typeof(TrayApp).GetMethod("CaptureDesktop", any)!;
        for (int round = 0; round < 2; round++) // a segunda vez confere que ele volta a ficar ao vivo
        {
            typeof(GlassWindow).GetMethod("OpenInCorner", any)!.Invoke(panel, null);
            Pump(350);
            var shape = panel.ShapeBounds;
            bool live = panel.IsLive;
            var screen = Screen.FromRectangle(shape).Bounds;
            using var hidden = ScreenGrabber.Everything(shape, default);
            using var shot = (Bitmap)capture.Invoke(app, new object[] { CaptureMode.Monitor, default(FullscreenInfo), true })!;
            // o botão verde começa 132 abaixo do topo e 20 para dentro: se o recorte estiver deslocado, não bate
            bool Green(int x, int y) { var c = shot.GetPixel(shape.X - screen.X + x, shape.Y - screen.Y + y); return c.G > c.R + 40; }
            bool aligned = !Green(60, 129) && Green(60, 136) && !Green(17, 170) && Green(24, 170);
            using var mine = ScreenGrabber.Crop(shot, new Rectangle(shape.X - screen.X, shape.Y - screen.Y, shape.Width, shape.Height));
            int changed = 0, green = 0, n = 0;
            for (int x = 4; x < shape.Width; x += 8)
                for (int y = 4; y < shape.Height; y += 8)
                {
                    var a = hidden.GetPixel(x, y); var b = mine.GetPixel(x, y); n++;
                    if (Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 24) changed++;
                    if (b.G > b.R + 40) green++;
                }
            lines.Add($"{(live && aligned && changed > n / 2 && green > n / 20 && !panel.Visible ? "OK   " : "FALHA")}  painel sai no próprio print, rodada {round + 1}  ao vivo={live} alinhado={aligned} mudou={changed}/{n} botão verde={green} painel fechou={!panel.Visible}");
            if (round == 0) mine.Save(Path.Combine(folder, "eu.png"));
        }
        File.WriteAllLines(Path.Combine(folder, "eu.txt"), lines);
    }

    /// <summary>Harness live pasta: abre o painel e o aviso de verdade, sobre um fundo que muda de cor.</summary>
    private static void Live(string folder)
    {
        var lines = new List<string>();
        void Check(string name, bool ok, string extra = "") => lines.Add($"{(ok ? "OK   " : "FALHA")}  {name}  {extra}");
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        void Pump(int ms) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(2); } }
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var spot = new Rectangle(area.Right - 560, area.Bottom - 660, 560, 660);
        using var wall = Wallpaper();
        using var back = new Ghost { TopMost = true, BackgroundImage = wall, BackgroundImageLayout = ImageLayout.None };
        back.Bounds = spot;
        // o Ghost nasce transparente por ser "layered": aqui ele precisa aparecer
        SetLayeredWindowAttributes(back.Handle, 0, 255, 2);
        back.Show(); Pump(200);
        void Snap(string name) { using var b = new Bitmap(spot.Width, spot.Height); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(spot.Location, Point.Empty, spot.Size); b.Save(Path.Combine(folder, name)); }
        Color PixelAt(int x, int y) { using var b = new Bitmap(1, 1); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(spot.X + x, spot.Y + y, 0, 0, b.Size); return b.GetPixel(0, 0); }

        using var hotkeys = new Hotkeys();
        GlassWindow.VisibleToCapture = true;
        using (var panel = new Panel(Host(new Settings(), hotkeys, () => wall, () => { })))
        {
            panel.Open(); Pump(50); Snap("vivo-abrindo.png"); Pump(700); Snap("vivo-painel.png");
            panel.Page = 2; Pump(60); Snap("vivo-trocando.png"); Pump(600); Snap("vivo-ajustes.png");
            panel.HideNow();
        }
        using (var toast = new Toast("Copiado!", "1920 × 1080\nClique para abrir o arquivo", false, wall, () => { }))
        {
            IntPtr before = Native.GetForegroundWindow();
            toast.Open(); Pump(700); Snap("vivo-aviso.png");
            Check("aviso não rouba o foco", Native.GetForegroundWindow() == before);
            Pump(3200);
            Check("aviso some sozinho", toast.IsDisposed || !toast.Visible);
        }

        GlassWindow.VisibleToCapture = false;
        using (var panel = new Panel(Host(new Settings(), hotkeys, () => wall, () => { })))
        {
            back.BackgroundImage = null; back.BackColor = Color.Red; Pump(200);
            panel.Open(); Pump(700);
            var red = panel.BodyAt(250, 500);
            Check("modo ao vivo ligado", panel.IsLive);
            var seen = PixelAt(300, 400);
            Check("painel não aparece em capturas", seen.R == 255 && seen.G == 0 && seen.B == 0, seen.ToString());
            back.BackColor = Color.Blue; Pump(250);
            var blue = panel.BodyAt(250, 500);
            Check("vidro acompanha o fundo", red.R > red.B + 40 && blue.B > blue.R + 40, $"{red} -> {blue}");

            using var me = Process.GetCurrentProcess();
            var cpu = me.TotalProcessorTime; Pump(2000); me.Refresh();
            double still = (me.TotalProcessorTime - cpu).TotalMilliseconds / 20 / Environment.ProcessorCount;
            cpu = me.TotalProcessorTime;
            var t = Stopwatch.StartNew(); int n = 0;
            while (t.ElapsedMilliseconds < 2000) { back.BackColor = Color.FromArgb(n++ * 7 % 255, 90, 160); Pump(30); }
            me.Refresh();
            double moving = (me.TotalProcessorTime - cpu).TotalMilliseconds / 20 / Environment.ProcessorCount;
            Check("uso de processador com o painel aberto", still < 2 && moving < 6, $"parado {still:0.0}%, fundo mudando {moving:0.0}%");
            panel.HideNow();
        }
        File.WriteAllLines(Path.Combine(folder, "live.txt"), lines);
    }

    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    private static PanelHost Host(Settings settings, Hotkeys hotkeys, Func<Bitmap?> last, Action changed) => new()
    {
        Settings = settings, Hotkeys = hotkeys, Last = last, ShortcutsChanged = changed,
        Capture = _ => { }, CopyAgain = () => { }, OpenFolder = () => { }, RestartAsAdmin = () => { }, Exit = () => { },
    };

    /// <summary>Fundo com cores e linhas retas, para a distorção da lente aparecer.</summary>
    private static Bitmap Wallpaper()
    {
        var bmp = new Bitmap(1600, 1000);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var sky = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 1600, 1000), Color.FromArgb(255, 148, 92), Color.FromArgb(52, 64, 160), 60f)) g.FillRectangle(sky, 0, 0, 1600, 1000);
        var colors = new[] { Color.FromArgb(250, 210, 90), Color.FromArgb(40, 190, 170), Color.FromArgb(230, 70, 110), Color.FromArgb(90, 120, 240) };
        for (int i = 0; i < 26; i++) { using var b = new SolidBrush(colors[i % 4]); g.FillEllipse(b, i * 397 % 1600 - 90, i * 251 % 1000 - 90, 120 + i * 37 % 160, 120 + i * 37 % 160); }
        using var line = new Pen(Color.FromArgb(200, 255, 255, 255), 2);
        for (int i = 0; i < 1600; i += 40) { g.DrawLine(line, i, 0, i, 1000); g.DrawLine(line, 0, i, 1600, i); }
        return bmp;
    }

    /// <summary>Harness grab pasta: lê o que está em tela cheia agora, sem abrir janela nem mandar tecla.</summary>
    private static void Grab(string folder)
    {
        var full = FullscreenInfo.Detect();
        var clock = Stopwatch.StartNew();
        using var gpu = DesktopDuplication.Capture(full.Monitor);
        long ms = clock.ElapsedMilliseconds;
        var times = new List<long>();
        for (int i = 0; i < 4; i++) { clock.Restart(); DesktopDuplication.Capture(full.Monitor)?.Dispose(); times.Add(clock.ElapsedMilliseconds); }
        using var final = ScreenGrabber.Game(full);
        final.Save(Path.Combine(folder, "grab.png"));
        File.WriteAllText(Path.Combine(folder, "grab.txt"),
            $"{full} auto={full.IsGame(GameMode.Auto)} placa={(gpu is null ? "falhou" : $"{gpu.Width}x{gpu.Height} preto={ScreenGrabber.IsBlack(gpu)}")} {ms} ms; seguintes {string.Join(", ", times)} ms");
    }

    /// <summary>Harness monitores pasta: cada modo captura o monitor certo. Não usa teclado, mouse nem área de transferência.</summary>
    private static void MonitorModes(string folder)
    {
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        var lines = new List<string>();
        using var hotkeys = new Hotkeys();
        using var panel = new Panel(Host(new Settings(), hotkeys, () => null, () => { }));
        var app = (TrayApp)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(TrayApp));
        GC.SuppressFinalize(app);
        typeof(TrayApp).GetField("_panel", any)!.SetValue(app, panel);
        var capture = typeof(TrayApp).GetMethod("CaptureDesktop", any)!;
        double Same(Bitmap a, Bitmap b)
        {
            if (a.Size != b.Size) return 0;
            int same = 0, n = 0;
            for (int x = 3; x < a.Width; x += 13) for (int y = 3; y < a.Height; y += 13) { n++; if (a.GetPixel(x, y) == b.GetPixel(x, y)) same++; }
            return 100.0 * same / n;
        }
        // uma janela de cor diferente em cada monitor, sem foco: prova qual foi capturado sem depender do que está aberto
        var colors = new[] { Color.FromArgb(200, 30, 90), Color.FromArgb(20, 120, 220) };
        var modes = new[] { CaptureMode.Monitor1, CaptureMode.Monitor2 };
        var marks = new List<Form>();
        for (int i = 0; i < 2; i++)
            if (Monitors.Find(modes[i]) is { } s)
            {
                var f = new Mark { BackColor = colors[i], Bounds = new Rectangle(s.Bounds.X + 40, s.Bounds.Y + 40, 60, 60) };
                f.Show(); marks.Add(f);
            }
        var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < 250) { Application.DoEvents(); Thread.Sleep(5); }
        for (int i = 0; i < 2; i++)
        {
            var s = Monitors.Find(modes[i]);
            if (s is null) { lines.Add($"--     monitor {i + 1} não conectado"); continue; }
            using var desk = (Bitmap)capture.Invoke(app, new object[] { modes[i], default(FullscreenInfo), false })!;
            using var game = ScreenGrabber.Game(Monitors.Info(s));
            bool ok = desk.Size == s.Bounds.Size && desk.GetPixel(70, 70).ToArgb() == colors[i].ToArgb();
            bool okGame = game.Size == s.Bounds.Size && game.GetPixel(70, 70).ToArgb() == colors[i].ToArgb();
            lines.Add($"{(ok ? "OK   " : "FALHA")}  monitor {i + 1} ({Monitors.Where(modes[i])}) fora de jogo  {desk.Width}x{desk.Height}");
            lines.Add($"{(okGame ? "OK   " : "FALHA")}  monitor {i + 1} pelo caminho de jogo  {game.Width}x{game.Height}, igual ao comum em {Same(desk, game):0}% dos pontos");
        }
        marks.ForEach(f => f.Dispose());
        File.WriteAllLines(Path.Combine(folder, "monitores.txt"), lines);
    }

    private sealed class Mark : Form
    {
        public Mark() { FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; ShowInTaskbar = false; TopMost = true; }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000088; return cp; } }
    }

    /// <summary>Harness escalas: nenhum texto pode sumir em nenhuma escala de tela do Windows.</summary>
    private static string Scales()
    {
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using var hotkeys = new Hotkeys();
        using var back = new Bitmap(1400, 1400, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        var lines = new List<string>();
        foreach (float zoom in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f, 2.25f, 2.5f })
        {
            Theme.Vanished.Clear();
            for (int page = 0; page < 3; page++)
            {
                using var panel = new Panel(Host(new Settings(), hotkeys, () => null, () => { })) { Page = page };
                panel.Preview(back, Point.Empty, zoom).Dispose();
            }
            using var toast = new Toast("Não copiou!", "Área de transferência travada por Discord. Imagem salva: clique para abrir.", true, back, () => { });
            toast.Preview(back, Point.Empty, zoom).Dispose();
            lines.Add($"{(Theme.Vanished.Count == 0 ? "OK   " : "FALHA")}  textos em {zoom * 100}%  {string.Join(" | ", Theme.Vanished.Distinct())}");
        }
        return string.Join("\r\n", lines);
    }

    /// <summary>Harness texto: quanto custa redesenhar o painel com o texto novo.</summary>
    private static string TextCost()
    {
        using var b = new Bitmap(440, 540, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(b);
        double Run() { var t = Stopwatch.StartNew(); for (int i = 0; i < 16; i++) Theme.Write(g, "Texto de teste número " + i, Theme.Body, Theme.Text, new RectangleF(10, 20 * i, 300, 20)); return t.Elapsed.TotalMilliseconds; }
        Run(); // aquece
        Theme.Write(g, "outro", Theme.Body, Theme.Text, new RectangleF(0, 0, 301, 20));
        double ready = Enumerable.Range(0, 20).Average(_ => Run());
        var first = Stopwatch.StartNew();
        for (int i = 0; i < 16; i++) Theme.Write(g, "Novo texto " + i, Theme.Body, Theme.Text, new RectangleF(10, 20 * i, 300, 20));
        return $"16 textos: primeira vez {first.Elapsed.TotalMilliseconds:0.0} ms, depois {ready:0.00} ms";
    }

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args[0] == "monitores") { MonitorModes(args[1]); return; }
        if (args[0] == "escalas") { File.WriteAllText(args[1], Scales()); return; }
        if (args[0] == "texto") { File.WriteAllText(args[1], TextCost()); return; }
        if (args[0] == "eu") { Self(args[1]); return; }
        if (args[0] == "vidro") { Backdrops(args[1]); return; }
        if (args[0] == "live") { Live(args[1]); return; }
        if (args[0] == "frames")
        {
            var log = new List<string>();
            var w = Stopwatch.StartNew();
            for (int i = 0; i < 6; i++)
            {
                var f = FullscreenInfo.Detect();
                long t0 = w.ElapsedMilliseconds;
                using var b = DesktopDuplication.Capture(f.Monitor, f.Exclusive);
                log.Add($"{t0} ms levou {w.ElapsedMilliseconds - t0} exclusiva={f.Exclusive} cor={b?.GetPixel(900, 500)}");
                Thread.Sleep(400);
            }
            File.WriteAllLines(args[1], log);
            return;
        }
        if (args[0] == "grab") { Grab(args[1]); return; }
        if (args[0] == "offline") { Offline(args[1], args.ElementAtOrDefault(2)); return; }
        if (args[0] == "game") { new FakeGame(args[1] == "exclusive", double.Parse(args[2]), args[3]).Play(); return; }

        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        using var hotkeys = new Hotkeys();
        var settings = new Settings();
        string saved = "nada";
        using var panel = new Panel(Host(settings, hotkeys, () => null, () =>
        {
            hotkeys.SetBindings(settings.Bindings());
            saved = string.Join("|", settings.Shortcuts.Select(p => $"{p.Key}={p.Value[0]?.ToString() ?? "-"},{p.Value[1]?.ToString() ?? "-"}"));
        }));
        panel.Open();
        panel.Page = 1;
        var ready = new System.Windows.Forms.Timer { Interval = 900, Enabled = true };
        ready.Tick += (_, _) => { ready.Stop(); File.WriteAllLines(args[1] + ".pronto", panel.Targets.Select(t => $"{t.Id};{t.At.X};{t.At.Y}")); };
        panel.VisibleChanged += (_, _) => { if (!panel.Visible) Application.ExitThread(); };
        Application.Run();
        File.WriteAllText(args[1], saved);
    }
}

/// <summary>Janela fora da tela que nunca pega o foco.</summary>
internal sealed class Ghost : Form
{
    public Ghost() { FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; Location = new Point(-20000, 0); ShowInTaskbar = false; }
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= Native.WS_EX_NOACTIVATE | 0x80000; return cp; } }
    public IntPtr LayeredHandle { get { Show(); Application.DoEvents(); return Handle; } }
}

/// <summary>Jogo mínimo em Direct3D 11: tela verde, mouse escondido e preso, atalhos do Windows bloqueados.</summary>
internal sealed unsafe class FakeGame : Form
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SwapDesc
    {
        public uint Width, Height, RateNum, RateDen, Format, Scanline, Scaling, SampleCount, SampleQuality, Usage, BufferCount;
        public IntPtr Window; public int Windowed; public uint SwapEffect, Flags;
    }
    [StructLayout(LayoutKind.Sequential)] private struct RawDevice { public ushort Page, Usage; public uint Flags; public IntPtr Target; }

    [DllImport("d3d11.dll")] private static extern int D3D11CreateDeviceAndSwapChain(void* adapter, int type, IntPtr sw, uint flags, void* levels, uint n,
        uint sdk, SwapDesc* desc, void** swap, void** device, void* level, void** context);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RawDevice* d, uint n, uint size);
    private static void** Vt(void* o) => *(void***)o;

    private readonly bool _exclusive;
    private readonly double _seconds;
    private readonly string _status;
    private int _focusLost;
    private string _events = "";
    private readonly Stopwatch _run = Stopwatch.StartNew();

    public FakeGame(bool exclusive, double seconds, string status)
    {
        (_exclusive, _seconds, _status) = (exclusive, seconds, status);
        Text = "Koala jogo falso";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = (Screen.AllScreens.FirstOrDefault(s => !s.Primary) ?? Screen.PrimaryScreen!).Bounds;
        Deactivate += (_, _) => { _focusLost++; _events += $" saiu@{_run.ElapsedMilliseconds}"; };
        Activated += (_, _) => _events += $" voltou@{_run.ElapsedMilliseconds}";
    }

    public void Play()
    {
        Show();
        Native.ForceForeground(Handle);
        var d = new SwapDesc { Width = (uint)Width, Height = (uint)Height, Format = 28, SampleCount = 1, Usage = 0x20, BufferCount = 1, Window = Handle, Windowed = 1 };
        void* swap, device, context, back, view;
        int hr = D3D11CreateDeviceAndSwapChain(null, 1, IntPtr.Zero, 0, null, 0, 7, &d, &swap, &device, null, &context);
        if (hr < 0) { File.WriteAllText(_status, $"erro d3d 0x{hr:X8}"); return; }
        if (_exclusive) hr = ((delegate* unmanaged<void*, int, void*, int>)Vt(swap)[10])(swap, 1, null);
        if (hr < 0) { File.WriteAllText(_status, $"erro tela cheia 0x{hr:X8}"); return; }
        var iid = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        ((delegate* unmanaged<void*, uint, Guid*, void**, int>)Vt(swap)[9])(swap, 0, &iid, &back);
        ((delegate* unmanaged<void*, void*, void*, void**, int>)Vt(device)[9])(device, back, null, &view);

        var raw = new RawDevice { Page = 1, Usage = 6, Flags = 0x200, Target = Handle }; // RIDEV_NOHOTKEYS
        bool noHotkeys = RegisterRawInputDevices(&raw, 1, (uint)sizeof(RawDevice));
        Cursor.Hide();
        Cursor.Clip = Bounds;
        Application.DoEvents();
        _focusLost = 0;

        var clock = Stopwatch.StartNew();
        int lost = 0, frames = 0, state3 = 0;
        var color = stackalloc float[] { 0f, 200 / 255f, 80 / 255f, 1f };
        while (clock.Elapsed.TotalSeconds < _seconds)
        {
            Application.DoEvents();
            ((delegate* unmanaged<void*, void*, float*, void>)Vt(context)[50])(context, view, color);
            ((delegate* unmanaged<void*, uint, uint, int>)Vt(swap)[8])(swap, 1, 0);
            if (_exclusive)
            {
                int on = 0;
                ((delegate* unmanaged<void*, int*, void**, int>)Vt(swap)[11])(swap, &on, null);
                if (on == 0) lost++;
            }
            if (frames++ % 30 == 0 && Native.SHQueryUserNotificationState(out int s) == 0 && s == 3) state3++;
            if (frames == 30) File.WriteAllText(_status + ".pronto", "");
        }
        Cursor.Clip = Rectangle.Empty;
        if (_exclusive) ((delegate* unmanaged<void*, int, void*, int>)Vt(swap)[10])(swap, 0, null);
        File.WriteAllText(_status, $"foco_perdido={_focusLost} tela_cheia_perdida={lost} estado_exclusivo={(state3 > 0 ? "sim" : "nao")} bloqueia_atalhos={noHotkeys} quadros={frames}{_events}");
    }
}
