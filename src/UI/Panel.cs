using System.Drawing.Drawing2D;

namespace KoalaShot;

/// <summary>O que o painel precisa do aplicativo.</summary>
internal sealed class PanelHost
{
    public required Settings Settings { get; init; }
    public required Hotkeys Hotkeys { get; init; }
    public required Func<Bitmap?> Last { get; init; }
    public required Action<CaptureMode> Capture { get; init; }
    public required Action CopyAgain { get; init; }
    public required Action OpenFolder { get; init; }
    public required Action ShortcutsChanged { get; init; }
    public required Action RestartAsAdmin { get; init; }
    public required Action Exit { get; init; }
}

/// <summary>Painel principal: captura, atalhos e ajustes em uma peça de vidro ao lado do relógio.</summary>
internal sealed class Panel : GlassWindow
{
    public static readonly (CaptureMode Mode, string Name)[] Actions =
    {
        (CaptureMode.Area, "Selecionar área"),
        (CaptureMode.Monitor, "Monitor atual"),
        (CaptureMode.Monitor1, "Monitor 1"),
        (CaptureMode.Monitor2, "Monitor 2"),
        (CaptureMode.Window, "Janela ativa"),
        (CaptureMode.CropLast, "Recortar última"),
    };

    private new const float Top = 132;
    private const float W = 440, H = 588, Pad = 20, Inner = W - Pad * 2;
    private static readonly string[] Pages = { "Capturar", "Atalhos", "Ajustes" };

    private sealed record Hit(string Id, RectangleF Area, Action Click);

    private readonly PanelHost _host;
    private readonly Bitmap _koala = KoalaIcon.Picture();
    private readonly List<Hit> _hits = new();
    private int _page;
    private string? _hover, _down, _focus;
    private bool _showFocus;
    private (CaptureMode Mode, int Slot)? _recording;
    private string _message = "";
    private Bitmap? _thumb, _thumbOf;
    private long _hiddenAt;
    private bool _choosingFolder;

    public Panel(PanelHost host) : base(new SizeF(W, H), 34)
    {
        _host = host;
        Text = "Koala Shot";
        AccessibleName = "Koala Shot";
    }

    internal int Page { get => _page; set { _page = value; StopRecording(); _message = ""; _focus = null; Redraw(); } }

    /// <summary>Centro de cada área clicável, em pixels da janela (testes).</summary>
    internal IEnumerable<(string Id, Point At)> Targets => _hits.Select(h =>
        (h.Id, new Point((int)((h.Area.X + h.Area.Width / 2 + Edge) * Zoom), (int)((h.Area.Y + h.Area.Height / 2 + Edge) * Zoom))));

    public void Toggle()
    {
        // Clicar no coala com o painel aberto já o fechou, por perder o foco: não reabre.
        if (Visible) { Vanish(); return; }
        if (Environment.TickCount64 - _hiddenAt > 350) Open();
    }

    public void Open()
    {
        if (!Visible) { Page = 0; _hover = null; _showFocus = false; OpenInCorner(); }
        else Stay();
        Native.ForceForeground(Handle);
        Activate();
    }

    public void HideNow() { if (Visible) VanishNow(); }

    protected override void OnVanished() { StopRecording(); _hiddenAt = Environment.TickCount64; }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_choosingFolder) return; // a janela de escolher pasta é do próprio painel: ele fica
        StopRecording(); // gravando, o teclado inteiro vem para cá: nunca sem o painel na frente
        _hiddenAt = Environment.TickCount64;
        Vanish();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Vanish(); } // Alt+F4 só esconde
        base.OnFormClosing(e);
    }

    // ---- mouse e teclado

    private Hit? At(Point client)
    {
        var p = ToShape(client);
        return _hits.LastOrDefault(h => h.Area.Contains(p));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var id = At(e.Location)?.Id;
        if (id == _hover) return;
        _hover = id;
        Cursor = id is null ? Cursors.Default : Cursors.Hand;
        Redraw();
    }

    protected override void OnMouseLeave(EventArgs e) { _hover = null; Redraw(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _down = At(e.Location)?.Id;
        _showFocus = false;
        if (_down is null) StopRecording();
        Redraw();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        var hit = At(e.Location);
        bool click = e.Button == MouseButtons.Left && hit is not null && hit.Id == _down;
        _down = null;
        Redraw();
        if (click) { _focus = hit!.Id; hit.Click(); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        switch (key)
        {
            case Keys.Escape: Vanish(); return true;
            case Keys.Tab or (Keys.Tab | Keys.Shift) when _hits.Count > 0:
                int i = _hits.FindIndex(h => h.Id == _focus), n = _hits.Count;
                _focus = _hits[key == Keys.Tab ? (i + 1) % n : (i <= 0 ? n : i) - 1].Id;
                _showFocus = true;
                Redraw();
                return true;
            case Keys.Enter or Keys.Space:
                _hits.Find(h => h.Id == _focus)?.Click();
                return true;
        }
        return base.ProcessCmdKey(ref msg, key);
    }

    // ---- gravação de atalho

    private void Record(CaptureMode mode, int slot)
    {
        _recording = (mode, slot);
        _message = "";
        _host.Hotkeys.Recorder = s => Recorded(mode, slot, s);
        Redraw();
    }

    private void StopRecording()
    {
        if (_recording is null) return;
        _recording = null;
        _host.Hotkeys.Recorder = null;
        Redraw();
    }

    private void Recorded(CaptureMode mode, int slot, Shortcut s)
    {
        if (_recording != (mode, slot)) return;
        var all = _host.Settings.Shortcuts;
        if (s == new Shortcut(Mods.None, Keys.Escape)) { StopRecording(); return; }
        if (s.Mods == Mods.None && s.Key is Keys.Back or Keys.Delete) all[mode][slot] = null;
        else if (!s.IsSafe) { _message = $"{s} sozinho atrapalharia a digitação. Junte com Ctrl, Alt ou Win."; Redraw(); return; }
        else
        {
            foreach (var (other, name) in Actions)
                for (int i = 0; i < 2; i++)
                    if (all[other][i] == s && (other, i) != (mode, slot)) { _message = $"{s} já está em \"{name}\"."; Redraw(); return; }
            all[mode][slot] = s;
        }
        _message = "";
        StopRecording();
        _host.ShortcutsChanged();
    }

    // ---- desenho

    /// <summary>Registra a área clicável e devolve quanto ela está acesa (0 a 1).</summary>
    private float Touch(string id, RectangleF r, Action click, bool enabled = true)
    {
        if (!enabled) return 0;
        _hits.Add(new Hit(id, r, click));
        float glow = Spring("luz " + id, _down == id ? 1.5f : _hover == id ? 1 : 0, 22);
        return Math.Max(0, glow);
    }

    private void FocusRing(Graphics g, string id, RectangleF r, float radius)
    {
        if (!_showFocus || _focus != id) return;
        using var path = Theme.Round(RectangleF.Inflate(r, 2.5f, 2.5f), radius + 2.5f);
        using var pen = new Pen(Theme.Accent, 2);
        g.DrawPath(pen, path);
    }

    protected override void Draw(Graphics g)
    {
        _hits.Clear();
        g.DrawImage(_koala, 20, 16, 44, 44);
        Theme.Write(g, "Koala Shot", Theme.Title, Theme.Text, new RectangleF(76, 17, 260, 22));
        var main = _host.Settings.Shortcuts[CaptureMode.Area].OfType<Shortcut>().Select(s => s.ToString()).FirstOrDefault();
        Theme.Write(g, main is null ? "Pronto para capturar" : $"Pronto. Aperte {main}", Theme.Small, Theme.Muted, new RectangleF(76, 39, 290, 18));

        Theme.Write(g, "v" + AppVersion.Text, Theme.Small, Theme.Muted, new RectangleF(W - Pad - 32 - 10 - 70, 17, 70, 22), StringAlignment.Far);

        var close = new RectangleF(W - Pad - 32, 22, 32, 32);
        float lit = Touch("fechar", close, Vanish);
        Theme.Tile(g, close, 16, 0.08f + 0.12f * lit, 0.14f);
        Theme.Icon(g, Theme.IconClose, 10, Theme.Text, close);
        FocusRing(g, "fechar", close, 16);

        Segments(g, "aba", new RectangleF(Pad, 76, Inner, 40), Pages, _page, i => Page = i);

        // a página nova entra deslizando do lado para onde a aba andou
        float slide = Spring("pagina", _page, 16) - _page;
        var state = g.Save();
        g.TranslateTransform(Math.Clamp(-slide, -1, 1) * 14, 0);
        switch (_page)
        {
            case 0: DrawCapture(g); break;
            case 1: DrawShortcuts(g); break;
            default: DrawSettings(g); break;
        }
        g.Restore(state);
    }

    /// <summary>Seletor com uma gota de vidro que escorre até a opção escolhida.</summary>
    private void Segments(Graphics g, string id, RectangleF r, string[] names, int selected, Action<int> choose)
    {
        float radius = r.Height / 2, w = (r.Width - 8) / names.Length;
        using (var path = Theme.Round(r, radius))
        using (var well = new SolidBrush(Color.FromArgb(70, 0, 0, 0))) g.FillPath(well, path);

        float at = Spring("gota " + id, selected, 20, 0.28f);
        float stretch = Math.Min(16, Math.Abs(selected - at) * 26); // estica enquanto anda
        var drop = RectangleF.Intersect(new RectangleF(r.X + 4 + at * w - stretch / 2, r.Y + 4, w + stretch, r.Height - 8), RectangleF.Inflate(r, -4, -4));
        Theme.Tile(g, drop, radius - 4, 0.22f, 0.26f);

        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var cell = new RectangleF(r.X + 4 + i * w, r.Y + 4, w, r.Height - 8);
            Touch($"{id}{i}", cell, () => choose(index));
            Theme.Write(g, names[i], Theme.Strong, i == selected || _hover == $"{id}{i}" ? Theme.Text : Theme.Muted, cell, StringAlignment.Center);
            FocusRing(g, $"{id}{i}", cell, radius - 4);
        }
    }

    private void DrawCapture(Graphics g)
    {
        var big = new RectangleF(Pad, Top, Inner, 88);
        float lit = Touch("area", big, () => _host.Capture(CaptureMode.Area));
        using (var path = Theme.Round(big, 24))
        using (var fill = new LinearGradientBrush(RectangleF.Inflate(big, 1, 1), Color.FromArgb(215, 30, 138, 104), Color.FromArgb(215, 22, 100, 132), 20f))
        {
            g.FillPath(fill, path);
            using var glow = new SolidBrush(Theme.White(0.10f * lit));
            g.FillPath(glow, path);
        }
        Theme.Rim(g, big, 24, 0.32f);
        Theme.Icon(g, Theme.IconArea, 30, Theme.Text, new RectangleF(big.X + 18, big.Y, 48, big.Height));
        Theme.Write(g, "Capturar área", Theme.Title, Theme.Text, new RectangleF(big.X + 82, big.Y + 21, 290, 24));
        Theme.Write(g, ShortcutLabel(CaptureMode.Area, "Arraste ou clique em uma janela"), Theme.Body, Theme.Text, new RectangleF(big.X + 82, big.Y + 45, 300, 20));
        FocusRing(g, "area", big, 24);

        bool has = _host.Last() is not null;
        float half = (Inner - 12) / 2;
        ActionTile(g, "monitor", new RectangleF(Pad, Top + 100, half, 76), Theme.IconMonitor, "Monitor inteiro", ShortcutLabel(CaptureMode.Monitor, "Tela onde está o mouse"), () => _host.Capture(CaptureMode.Monitor), true);
        ActionTile(g, "recortar", new RectangleF(Pad + half + 12, Top + 100, half, 76), Theme.IconCrop, "Recortar última", ShortcutLabel(CaptureMode.CropLast, "Sem tirar outra foto"), () => _host.Capture(CaptureMode.CropLast), has);

        var card = new RectangleF(Pad, Top + 188, Inner, H - Top - 188 - Pad);
        Theme.Tile(g, card, 24, 0.07f, 0.12f);
        var view = new RectangleF(card.X + 14, card.Y + 14, card.Width - 28, card.Height - 28 - 48);
        if (RefreshThumb() is { } thumb) Theme.Picture(g, thumb, view, 12);
        else Theme.Write(g, "Sua última captura aparece aqui.", Theme.Body, Theme.Muted, view, StringAlignment.Center);

        var row = new RectangleF(card.X + 14, card.Bottom - 14 - 36, card.Width - 28, 36);
        float bw = (row.Width - 10) / 2;
        Pill(g, "copiar", new RectangleF(row.X, row.Y, bw, 36), Theme.IconCopy, "Copiar de novo", _host.CopyAgain, has);
        Pill(g, "pasta", new RectangleF(row.X + bw + 10, row.Y, bw, 36), Theme.IconFolder, "Abrir pasta", _host.OpenFolder);
    }

    private string ShortcutLabel(CaptureMode mode, string fallback) =>
        _host.Settings.Shortcuts[mode].OfType<Shortcut>().ToArray() is { Length: > 0 } s ? string.Join("  ou  ", s) : fallback;

    private Bitmap? RefreshThumb()
    {
        var last = _host.Last();
        if (ReferenceEquals(last, _thumbOf)) return _thumb;
        _thumb?.Dispose();
        _thumb = last is null ? null : Theme.Thumbnail(last, 800, 320);
        _thumbOf = last;
        return _thumb;
    }

    private void ActionTile(Graphics g, string id, RectangleF r, string icon, string title, string detail, Action click, bool enabled)
    {
        float lit = Touch(id, r, click, enabled);
        Theme.Tile(g, r, 22, enabled ? 0.12f + 0.09f * lit : 0.05f, enabled ? 0.20f : 0.09f);
        var ink = enabled ? Theme.Text : Color.FromArgb(120, 255, 255, 255);
        Theme.Icon(g, icon, 20, ink, new RectangleF(r.X + 10, r.Y, 34, r.Height));
        Theme.Write(g, title, Theme.Strong, ink, new RectangleF(r.X + 52, r.Y + 18, r.Width - 60, 20));
        Theme.Write(g, detail, Theme.Small, enabled ? Theme.Muted : ink, new RectangleF(r.X + 52, r.Y + 38, r.Width - 60, 18));
        FocusRing(g, id, r, 22);
    }

    private void Pill(Graphics g, string id, RectangleF r, string icon, string text, Action click, bool enabled = true)
    {
        float lit = Touch(id, r, click, enabled);
        Theme.Tile(g, r, r.Height / 2, enabled ? 0.13f + 0.10f * lit : 0.05f, enabled ? 0.21f : 0.09f);
        var ink = enabled ? Theme.Text : Color.FromArgb(120, 255, 255, 255);
        float tw = g.MeasureString(text, Theme.Body, 999, StringFormat.GenericTypographic).Width, x = r.X + (r.Width - tw - 24) / 2;
        Theme.Icon(g, icon, 14, ink, new RectangleF(x - 2, r.Y, 18, r.Height));
        Theme.Write(g, text, Theme.Body, ink, new RectangleF(x + 24, r.Y, tw + 6, r.Height));
        FocusRing(g, id, r, r.Height / 2);
    }

    private void DrawShortcuts(Graphics g)
    {
        Theme.Write(g, "Clique em um campo e aperte a combinação. Backspace limpa.", Theme.Body, Theme.Muted, new RectangleF(Pad + 4, Top, Inner - 8, 20));
        const float label = 126, row = 48;
        float y = Top + 32, cell = (Inner - label - 8) / 2;
        foreach (var (mode, name) in Actions)
        {
            string? note = mode == CaptureMode.Monitor ? "onde está o mouse" : Monitors.IsNumbered(mode) ? Monitors.Where(mode) : null;
            Theme.Write(g, name, Theme.Strong, Theme.Text, new RectangleF(Pad + 4, note is not null ? y - 1 : y + 7, label, 20));
            if (note is not null) Theme.Write(g, note, Theme.Small, Theme.Muted, new RectangleF(Pad + 4, y + 17, label, 18));
            for (int slot = 0; slot < 2; slot++)
            {
                int s = slot;
                string id = $"atalho {mode} {slot}";
                var r = new RectangleF(Pad + label + slot * (cell + 8), y, cell, 34);
                bool rec = _recording == (mode, slot);
                float lit = Touch(id, r, () => Record(mode, s));
                Theme.Tile(g, r, 17, rec ? 0.22f : 0.10f + 0.10f * lit, 0.18f);
                if (rec)
                {
                    using var path = Theme.Round(RectangleF.Inflate(r, -0.75f, -0.75f), 16);
                    using var pen = new Pen(Theme.Accent, 1.5f);
                    g.DrawPath(pen, path);
                }
                var value = _host.Settings.Shortcuts[mode][slot];
                Theme.Write(g, rec ? "Aperte as teclas..." : value?.ToString() ?? (slot == 0 ? "Nenhum" : "Adicionar"),
                    Theme.Body, rec ? Theme.Accent : value is null ? Theme.Muted : Theme.Text, r, StringAlignment.Center);
                FocusRing(g, id, r, 17);
            }
            y += row;
        }
        if (_message != "") Theme.Write(g, _message, Theme.Small, Theme.Danger, new RectangleF(Pad + 4, H - Pad - 36, 222, 36), wrap: true);
        Pill(g, "padrao", new RectangleF(W - Pad - 164, H - Pad - 36, 164, 36), Theme.IconReset, "Restaurar padrão", () =>
        {
            StopRecording();
            _message = "";
            _host.Settings.Shortcuts = Settings.DefaultShortcuts();
            _host.ShortcutsChanged();
            Redraw();
        });
    }

    private void DrawSettings(Graphics g)
    {
        var s = _host.Settings;
        var card = new RectangleF(Pad, Top, Inner, 204);
        Theme.Tile(g, card, 24, 0.08f, 0.13f);
        Switch(g, "salvar", card.Y + 6, "Salvar também em arquivo", s.SaveToDisk, () => { s.SaveToDisk = !s.SaveToDisk; s.Save(); });
        FolderRow(g, card.Y + 54);
        Switch(g, "iniciar", card.Y + 102, "Iniciar com o Windows", Settings.StartWithWindows, () =>
        {
            try { Settings.StartWithWindows = !Settings.StartWithWindows; }
            catch (Exception ex) { Log.Write("Iniciar com o Windows: " + ex.Message); }
        });
        Switch(g, "som", card.Y + 150, "Som de confirmação no jogo", s.GameSound, () => { s.GameSound = !s.GameSound; s.Save(); });

        var game = new RectangleF(Pad, Top + 216, Inner, 128);
        Theme.Tile(g, game, 24, 0.08f, 0.13f);
        Theme.Write(g, "Capturar na hora em tela cheia", Theme.Strong, Theme.Text, new RectangleF(game.X + 18, game.Y + 14, 340, 20));
        Segments(g, "jogo", new RectangleF(game.X + 14, game.Y + 44, game.Width - 28, 38), new[] { "Automático", "Sempre", "Nunca" }, (int)s.GameMode, i => { s.GameMode = (GameMode)i; s.Save(); Redraw(); });
        Theme.Write(g, s.GameMode switch
        {
            GameMode.Auto => "Durante o jogo, captura sem abrir a seleção.",
            GameMode.SempreEmTelaCheia => "Qualquer programa em tela cheia é capturado direto.",
            _ => "Sempre abre a seleção. Alguns jogos podem minimizar.",
        }, Theme.Small, Theme.Muted, new RectangleF(game.X + 18, game.Y + 92, game.Width - 36, 20));

        float y = H - Pad - 36;
        bool admin = Environment.IsPrivilegedProcess;
        if (!admin) Theme.Write(g, "O atalho não pega em algum jogo? Reabra como administrador.", Theme.Small, Theme.Muted, new RectangleF(Pad + 4, y - 27, Inner, 18));
        Pill(g, "admin", new RectangleF(Pad, y, 252, 36), Theme.IconShield, admin ? "Aberto como administrador" : "Reabrir como administrador", _host.RestartAsAdmin, !admin);
        Pill(g, "sair", new RectangleF(Pad + 264, y, Inner - 264, 36), Theme.IconPower, "Sair", _host.Exit);
    }

    /// <summary>Onde os prints são salvos. Clicar abre a escolha de pasta.</summary>
    private void FolderRow(Graphics g, float y)
    {
        var row = new RectangleF(Pad + 6, y, Inner - 12, 48);
        float lit = Touch("destino", row, ChooseFolder);
        if (lit > 0.01f) { using var path = Theme.Round(row, 18); using var b = new SolidBrush(Theme.White(0.07f * lit)); g.FillPath(b, path); }
        Theme.Write(g, "Pasta dos prints", Theme.Strong, Theme.Text, new RectangleF(row.X + 12, y + 5, 200, 20));
        Theme.Write(g, Shorten(_host.Settings.Folder, 44), Theme.Small, Theme.Muted, new RectangleF(row.X + 12, y + 25, row.Width - 100, 18));
        Theme.Write(g, "Alterar", Theme.Strong, Theme.Accent, new RectangleF(row.Right - 12 - 80, y, 80, 48), StringAlignment.Far);
        FocusRing(g, "destino", row, 18);
    }

    /// <summary>Caminho comprido demais perde o meio, não o começo nem o fim.</summary>
    private static string Shorten(string path, int max) =>
        path.Length <= max ? path : string.Concat(path.AsSpan(0, max / 3), "…", path.AsSpan(path.Length - (max - max / 3 - 1)));

    private void ChooseFolder()
    {
        var s = _host.Settings;
        using var dialog = new FolderBrowserDialog
        {
            Description = "Onde o Koala Shot salva os prints",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
        };
        if (Directory.Exists(s.Folder)) dialog.SelectedPath = s.Folder; // a pasta padrão só nasce no primeiro print

        _choosingFolder = true;
        try
        {
            if (dialog.ShowDialog(this) == DialogResult.OK) { s.Folder = dialog.SelectedPath; s.Save(); }
        }
        finally { _choosingFolder = false; }
        Activate();
        Redraw();
    }

    private void Switch(Graphics g, string id, float y, string text, bool on, Action toggle)
    {
        var row = new RectangleF(Pad + 6, y, Inner - 12, 48);
        float lit = Touch(id, row, () => { toggle(); Redraw(); });
        if (lit > 0.01f) { using var path = Theme.Round(row, 18); using var b = new SolidBrush(Theme.White(0.07f * lit)); g.FillPath(b, path); }
        Theme.Write(g, text, Theme.Strong, Theme.Text, new RectangleF(row.X + 12, y, 300, 48));

        var track = new RectangleF(row.Right - 12 - 46, y + 11, 46, 26);
        float k = Spring("chave " + id, on ? 1 : 0, 22, 0.25f), c = Math.Clamp(k, 0, 1);
        using (var path = Theme.Round(track, 13))
        using (var off = new SolidBrush(Color.FromArgb(90, 0, 0, 0)))
        using (var fill = new SolidBrush(Color.FromArgb((int)(235 * c), 44, 178, 134))) { g.FillPath(off, path); g.FillPath(fill, path); }
        Theme.Rim(g, track, 13, 0.22f);
        using (var knob = new SolidBrush(Color.White)) g.FillEllipse(knob, track.X + 3 + 20 * k, track.Y + 3, 20, 20);
        FocusRing(g, id, row, 18);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _koala.Dispose(); _thumb?.Dispose(); }
        base.Dispose(disposing);
    }
}
