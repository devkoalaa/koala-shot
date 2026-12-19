using System.Drawing.Drawing2D;

namespace KoalaShot;

/// <summary>
/// Modo desenho da tela de seleção. O lápis (ou D) abre na hora a barra com caneta, seta e retângulo
/// sobre o monitor inteiro ou a imagem inteira; recortar vira uma ferramenta da barra, usada antes ou
/// depois de riscar. Enter (ou o botão verde) copia a área com os traços.
/// </summary>
internal sealed partial class Overlay
{
    private static readonly Color[] Palette =
    {
        Color.FromArgb(235, 64, 52), Color.FromArgb(255, 204, 0), Color.FromArgb(52, 199, 89), Color.FromArgb(10, 132, 255), Color.White,
    };
    private static readonly float[] Sizes = { 3, 5, 9 };
    private const string EditHint = "Desenhe  ·  C: recortar  ·  Enter: copiar  ·  Ctrl+Z: desfazer  ·  Esc: cancelar";
    private const string IconPencil = "\uE70F", IconUndo = "\uE7A7";
    private const int BarHeight = 48, ButtonSize = 36;

    private readonly record struct Button(string Id, Rectangle Area);

    private readonly List<Stroke> _strokes = new();
    private readonly List<Button> _buttons = new();
    private readonly Pill _armPill = new(new Size(44, 44));
    private Rectangle _armArea, _barArea, _editHintArea, _beforeCrop;
    private Pill? _barPill, _editHintPill;
    private Stroke? _live;
    private DrawTool _tool = DrawTool.Pen;
    private int _color, _size = 1;
    private bool _editing, _drew, _cropping, _cropDrag;
    private Point _cropStart;
    private string? _hot, _downButton;

    /// <summary>Até onde dá para recortar: a imagem que está sendo editada ou a tela toda.</summary>
    private Rectangle Limits => _limit ?? new Rectangle(0, 0, _shot.Width, _shot.Height);

    private void DrawArmButton(Graphics g)
    {
        _armPill.Glass(g, _dim, _armArea);
        Theme.Icon(g, IconPencil, 17, Theme.Text, _armArea);
    }

    // ---- entrar e sair

    /// <summary>Abre o desenho sobre a área dada. Os botões ficam em posições relativas à barra.</summary>
    private void BeginEdit(Rectangle area)
    {
        _editing = true;
        _pressed = _dragging = false;
        _current = area;

        int x = 6, gap = 4, group = 14;
        void Add(string id, int width) { _buttons.Add(new Button(id, new Rectangle(x, (BarHeight - ButtonSize) / 2, width, ButtonSize))); x += width + gap; }
        foreach (string id in new[] { "caneta", "seta", "caixa" }) Add(id, ButtonSize);
        x += group - gap;
        Add("recortar", ButtonSize);
        x += group - gap;
        for (int i = 0; i < Palette.Length; i++) Add("cor" + i, 28);
        x += group - gap;
        Add("espessura", ButtonSize);
        Add("desfazer", ButtonSize);
        x += group - gap;
        Add("cancelar", ButtonSize);
        Add("copiar", ButtonSize);
        _barPill = new Pill(new Size(x - gap + 6, BarHeight));
        PlaceBar();

        var m = MonitorAt(new Point(area.X + area.Width / 2, area.Y + area.Height / 2));
        int hintWidth = TextRenderer.MeasureText(EditHint, Theme.Body).Width + 40;
        _editHintArea = new Rectangle(m.X + (m.Width - hintWidth) / 2, m.Y + 28, hintWidth, 44);
        _editHintPill = new Pill(_editHintArea.Size);
        Cursor = Cursors.Cross;
        Invalidate();
    }

    /// <summary>Barra embaixo da área; sem espaço, em cima; sem espaço também, por dentro.</summary>
    private void PlaceBar()
    {
        var size = _barPill!.Size;
        var m = MonitorAt(new Point(_current.X + _current.Width / 2, _current.Y + _current.Height / 2));
        int x = Math.Clamp(_current.X + (_current.Width - size.Width) / 2, m.Left + 10, Math.Max(m.Left + 10, m.Right - size.Width - 10));
        int y = _current.Bottom + 14;
        if (y + size.Height > m.Bottom - 10) y = _current.Y - size.Height - 14;
        if (y < m.Top + 10) y = _current.Bottom - size.Height - 14;
        _barArea = new Rectangle(new Point(x, y), size);
    }

    /// <summary>Grava os traços na imagem e entrega a área.</summary>
    private void Finish()
    {
        using (var g = Graphics.FromImage(_shot))
        {
            g.SetClip(_current);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var s in _strokes) s.Paint(g);
        }
        Selection = _current;
        DialogResult = DialogResult.OK;
    }

    private void Undo()
    {
        if (_strokes.Count == 0) return;
        Invalidate(_strokes[^1].Bounds);
        _strokes.RemoveAt(_strokes.Count - 1);
        InvalidateBar();
    }

    // ---- mouse e teclado

    private string? ButtonAt(Point p)
    {
        if (!_barArea.Contains(p)) return null;
        p.Offset(-_barArea.X, -_barArea.Y);
        foreach (var b in _buttons) if (b.Area.Contains(p)) return b.Id;
        return null;
    }

    private Rectangle CropRect(Point to) => Rectangle.Intersect(Limits, Rectangle.FromLTRB(
        Math.Min(_cropStart.X, to.X), Math.Min(_cropStart.Y, to.Y), Math.Max(_cropStart.X, to.X) + 1, Math.Max(_cropStart.Y, to.Y) + 1));

    private void InvalidateBar() => Invalidate(Rectangle.Inflate(_barArea, Pill.Margin, Pill.Margin));

    private void EditMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (_barArea.Contains(e.Location)) { _downButton = ButtonAt(e.Location); return; }
        if (_cropping)
        {
            if (!Limits.Contains(e.Location)) return;
            _cropDrag = true;
            _cropStart = e.Location;
            _beforeCrop = _current;
            return;
        }
        if (!_current.Contains(e.Location)) return;

        _live = new Stroke(_tool, Palette[_color], Sizes[_size], e.Location);
        Invalidate(_live.Bounds);
        if (_drew) return;
        _drew = true; // a dica sai da frente no primeiro traço
        Invalidate(Rectangle.Inflate(_editHintArea, Pill.Margin, Pill.Margin));
    }

    private void EditMouseMove(MouseEventArgs e)
    {
        if (_live is not null) { Invalidate(_live.Extend(e.Location)); return; }
        if (_cropDrag)
        {
            var r = CropRect(e.Location);
            if (r.Width > 0 && r.Height > 0) SetCurrent(r);
            return;
        }
        bool canAct = _cropping ? Limits.Contains(e.Location) : _current.Contains(e.Location);
        Cursor = canAct && !_barArea.Contains(e.Location) ? Cursors.Cross : Cursors.Default;
        string? hot = ButtonAt(e.Location);
        if (hot == _hot) return;
        _hot = hot;
        InvalidateBar();
    }

    private void EditMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (_live is not null)
        {
            _strokes.Add(_live);
            _live = null;
            InvalidateBar(); // o desfazer acende
            return;
        }
        if (_cropDrag)
        {
            _cropDrag = false;
            if (_current.Width < 8 || _current.Height < 8) _current = _beforeCrop; // clique ou esbarrão: fica como estava
            _cropping = false; // recortou, volta a desenhar
            PlaceBar();
            Invalidate();
            return;
        }
        string? pressed = _downButton;
        _downButton = null;
        if (pressed is not null && pressed == ButtonAt(e.Location)) Press(pressed);
    }

    private void Press(string id)
    {
        switch (id)
        {
            case "caneta": _tool = DrawTool.Pen; _cropping = false; break;
            case "seta": _tool = DrawTool.Arrow; _cropping = false; break;
            case "caixa": _tool = DrawTool.Box; _cropping = false; break;
            case "recortar": _cropping = !_cropping; break;
            case "espessura": _size = (_size + 1) % Sizes.Length; break;
            case "desfazer": Undo(); break;
            case "cancelar": Cancel(); return;
            case "copiar": Finish(); return;
            default: _color = id[^1] - '0'; break;
        }
        InvalidateBar();
    }

    private void EditKeyDown(KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Escape: Cancel(); break;
            case Keys.Enter: Finish(); break;
            case Keys.C when e.Control: Finish(); break;
            case Keys.C: Press("recortar"); break;
            case Keys.Z when e.Control: Undo(); break;
            case Keys.P when !e.Control: Press("caneta"); break;
            case Keys.S when !e.Control: Press("seta"); break;
            case Keys.R when !e.Control: Press("caixa"); break;
        }
    }

    // ---- desenho

    private void DrawStrokes(Graphics g)
    {
        if (_strokes.Count == 0 && _live is null) return;
        var state = g.Save();
        g.IntersectClip(_current);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var s in _strokes) s.Paint(g);
        _live?.Paint(g);
        g.Restore(state);
    }

    private void DrawBar(Graphics g)
    {
        _barPill!.Glass(g, _dim, _barArea);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var ink = new Pen(Theme.Text, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        foreach (var (id, area) in _buttons)
        {
            RectangleF r = area;
            r.Offset(_barArea.X, _barArea.Y);
            float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            bool chosen = id == (_cropping ? "recortar" : ToolId(_tool));
            if (chosen) Theme.Tile(g, r, 12, 0.22f, 0.28f);
            else if (id == _hot && !id.StartsWith("cor")) Theme.Tile(g, r, 12, 0.10f, 0.14f);

            switch (id)
            {
                case "caneta":
                    Theme.Icon(g, IconPencil, 16, Theme.Text, r);
                    break;
                case "seta":
                    g.DrawLine(ink, cx - 7, cy + 7, cx + 7, cy - 7);
                    g.DrawLines(ink, new[] { new PointF(cx, cy - 7), new PointF(cx + 7, cy - 7), new PointF(cx + 7, cy) });
                    break;
                case "caixa":
                    g.DrawRectangle(ink, cx - 8, cy - 6, 16, 12);
                    break;
                case "recortar":
                    Theme.Icon(g, Theme.IconCrop, 16, Theme.Text, r);
                    break;
                case "espessura":
                    float d = Sizes[_size] + 3;
                    using (var dot = new SolidBrush(Palette[_color])) g.FillEllipse(dot, cx - d / 2, cy - d / 2, d, d);
                    break;
                case "desfazer":
                    Theme.Icon(g, IconUndo, 15, _strokes.Count > 0 ? Theme.Text : Color.FromArgb(110, 255, 255, 255), r);
                    break;
                case "cancelar":
                    Theme.Icon(g, Theme.IconClose, 11, Theme.Text, r);
                    break;
                case "copiar":
                    using (var green = new SolidBrush(Color.FromArgb(id == _hot ? 255 : 235, 34, 150, 112))) g.FillEllipse(green, cx - 15, cy - 15, 30, 30);
                    Theme.Icon(g, Theme.IconCheck, 13, Color.White, r);
                    break;
                default: // cor
                    int i = id[^1] - '0';
                    float size = i == _color || id == _hot ? 20 : 16;
                    using (var paint = new SolidBrush(Palette[i])) g.FillEllipse(paint, cx - size / 2, cy - size / 2, size, size);
                    if (i == _color) { using var ring = new Pen(Theme.Text, 2); g.DrawEllipse(ring, cx - 13, cy - 13, 26, 26); }
                    break;
            }
        }
        g.Restore(state);
    }

    private static string ToolId(DrawTool tool) => tool switch { DrawTool.Pen => "caneta", DrawTool.Arrow => "seta", _ => "caixa" };

    /// <summary>O modo desenho com alguns traços de exemplo, sem abrir janela (testes e prévias).</summary>
    internal Bitmap PreviewEdit(Rectangle area)
    {
        BeginEdit(area);
        var arrow = new Stroke(DrawTool.Arrow, Palette[0], Sizes[1], new Point(area.X + 60, area.Bottom - 60));
        arrow.Extend(new Point(area.X + 260, area.Y + 120));
        var box = new Stroke(DrawTool.Box, Palette[1], Sizes[1], new Point(area.X + 300, area.Y + 70));
        box.Extend(new Point(area.X + 520, area.Y + 200));
        var pen = new Stroke(DrawTool.Pen, Palette[3], Sizes[2], new Point(area.X + 340, area.Bottom - 90));
        for (int i = 1; i <= 40; i++) pen.Extend(new Point(area.X + 340 + i * 6, area.Bottom - 90 + (int)(Math.Sin(i / 4.0) * 24)));
        _strokes.AddRange(new[] { arrow, box, pen });
        _drew = true;

        var bmp = new Bitmap(_shot.Width, _shot.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        Render(g, new Rectangle(Point.Empty, bmp.Size));
        return bmp;
    }
}
