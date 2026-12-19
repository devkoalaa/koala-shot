using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;

namespace KoalaShot;

/// <summary>Tela congelada e escurecida onde se escolhe a área. Coordenadas internas começam em 0,0 no canto da área virtual.</summary>
internal sealed partial class Overlay : Form
{
    private readonly Rectangle _screen;
    private readonly Bitmap _shot, _dim;
    private readonly List<Rectangle> _windows;
    private readonly Pill _hintPill, _sizePill = new(new Size(124, 34));
    private readonly Rectangle _hintArea;
    private readonly Rectangle? _limit;
    private readonly string _hint;
    private Point _start, _mouse;
    private bool _pressed, _dragging;
    private Rectangle _current;

    /// <summary>Área escolhida, relativa à imagem; vazia se cancelou.</summary>
    public Rectangle Selection { get; private set; }

    /// <param name="shot">A imagem a escolher. Se a pessoa desenhar, os traços são gravados nela ao confirmar.</param>
    /// <param name="limit">Ao recortar uma imagem: onde ela está. Fora dali não se seleciona.</param>
    /// <param name="draw">Já abre desenhando, sem passar pela escolha da área.</param>
    public Overlay(Bitmap shot, Rectangle screen, Rectangle? limit = null, bool draw = false)
    {
        _limit = limit;
        _hint = limit is null
            ? "Arraste a área  ·  Clique: janela  ·  Enter: monitor inteiro  ·  D: desenhar  ·  Esc: cancelar"
            : "Arraste o pedaço que quer recortar  ·  Enter: imagem inteira  ·  D: desenhar  ·  Esc: cancelar";
        _shot = shot;
        _screen = screen;
        _windows = limit is null ? FindWindows(screen) : new();
        _dim = new Bitmap(shot.Width, shot.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(_dim))
        {
            g.DrawImage(shot, new Rectangle(0, 0, shot.Width, shot.Height), 0, 0, shot.Width, shot.Height, GraphicsUnit.Pixel);
            using var shade = new SolidBrush(Color.FromArgb(120, 0, 0, 0));
            g.FillRectangle(shade, 0, 0, shot.Width, shot.Height);
        }

        Text = "Koala Shot - seleção";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        Cursor = Cursors.Cross;
        Bounds = screen;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);

        var cursor = Cursor.Position;
        _mouse = new Point(cursor.X - screen.X, cursor.Y - screen.Y);
        var m = MonitorAt(_mouse);
        int hintWidth = TextRenderer.MeasureText(_hint, Theme.Body).Width + 40;
        _hintArea = new Rectangle(m.X + (m.Width - hintWidth - 54) / 2, m.Y + 28, hintWidth, 44);
        _hintPill = new Pill(_hintArea.Size);
        _armArea = new Rectangle(_hintArea.Right + 10, _hintArea.Y, 44, 44);
        _current = TargetAt(_mouse);
        if (draw) BeginEdit(_limit ?? m);
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST; return cp; }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Bounds = _screen;
        Native.ForceForeground(Handle);
        Activate();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_DPICHANGED) return; // cobre monitores com escalas diferentes: nunca redimensionar
        base.WndProc(ref m);
    }

    private Rectangle MonitorAt(Point local)
    {
        var r = Screen.FromPoint(new Point(local.X + _screen.X, local.Y + _screen.Y)).Bounds;
        r.Offset(-_screen.X, -_screen.Y);
        return r;
    }

    private Rectangle TargetAt(Point p)
    {
        foreach (var w in _windows) if (w.Contains(p)) return w;
        return _limit ?? MonitorAt(p);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (_editing) { EditMouseDown(e); return; }
        if (e.Button == MouseButtons.Right) { Cancel(); return; }
        if (e.Button != MouseButtons.Left) return;
        if (_armArea.Contains(e.Location)) { BeginEdit(_limit ?? MonitorAt(e.Location)); return; }
        _pressed = true;
        _dragging = false;
        _start = _mouse = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_editing) { EditMouseMove(e); return; }
        _mouse = e.Location;
        if (_pressed && !_dragging && (Math.Abs(_mouse.X - _start.X) > 4 || Math.Abs(_mouse.Y - _start.Y) > 4))
        {
            _dragging = true;
            Invalidate(Rectangle.Inflate(Rectangle.Union(_hintArea, _armArea), Pill.Margin, Pill.Margin)); // a dica some durante o arraste
        }
        if (_dragging) SetCurrent(DragRect());
        else if (!_pressed) SetCurrent(TargetAt(_mouse));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_editing) { EditMouseUp(e); return; }
        if (e.Button != MouseButtons.Left || !_pressed) return;
        _mouse = e.Location;
        Accept(_dragging ? DragRect() : TargetAt(_start));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_editing) EditKeyDown(e);
        else if (e.KeyCode == Keys.Escape) Cancel();
        else if (e.KeyCode == Keys.Enter) Accept(_limit ?? MonitorAt(_mouse));
        else if (e.KeyCode == Keys.D && !_pressed) BeginEdit(_limit ?? MonitorAt(_mouse));
    }

    private Rectangle DragRect() => Rectangle.FromLTRB(
        Math.Min(_start.X, _mouse.X), Math.Min(_start.Y, _mouse.Y),
        Math.Max(_start.X, _mouse.X) + 1, Math.Max(_start.Y, _mouse.Y) + 1);

    private void Accept(Rectangle r)
    {
        r.Intersect(_limit ?? new Rectangle(0, 0, _shot.Width, _shot.Height));
        if (r.Width < 1 || r.Height < 1) { Cancel(); return; }
        Selection = r;
        DialogResult = DialogResult.OK;
    }

    public void Cancel()
    {
        Selection = Rectangle.Empty;
        DialogResult = DialogResult.Cancel;
    }

    private void SetCurrent(Rectangle next)
    {
        if (next == _current) return;
        InvalidateSelection();
        _current = next;
        InvalidateSelection();
    }

    private void InvalidateSelection()
    {
        Invalidate(Rectangle.Inflate(_current, 6, 6));
        Invalidate(Rectangle.Inflate(LabelRect(_current), Pill.Margin, Pill.Margin));
    }

    private Rectangle LabelRect(Rectangle r)
    {
        var (w, h) = (_sizePill.Size.Width, _sizePill.Size.Height);
        var m = MonitorAt(r.Location);
        int x = Math.Clamp(r.X, m.Left + 10, m.Right - w - 10);
        int y = r.Y - h - 12;
        if (y < m.Top + 4) y = r.Y + 12;
        return new Rectangle(x, y, w, h);
    }

    protected override void OnPaint(PaintEventArgs e) => Render(e.Graphics, e.ClipRectangle);

    /// <summary>Desenha com uma seleção dada, sem abrir janela (testes e prévias).</summary>
    internal Bitmap Preview(Rectangle selection, bool dragging)
    {
        (_current, _dragging) = (selection, dragging);
        var bmp = new Bitmap(_shot.Width, _shot.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        Render(g, new Rectangle(Point.Empty, bmp.Size));
        return bmp;
    }

    private void Render(Graphics g, Rectangle clip)
    {
        g.CompositingMode = CompositingMode.SourceCopy;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_dim, clip, clip, GraphicsUnit.Pixel);
        var lit = Rectangle.Intersect(_current, clip);
        if (lit.Width > 0 && lit.Height > 0) g.DrawImage(_shot, lit, lit, GraphicsUnit.Pixel);

        g.CompositingMode = CompositingMode.SourceOver;
        g.PixelOffsetMode = PixelOffsetMode.Default;
        if (_editing) DrawStrokes(g);
        DrawFrame(g, _current);
        if (_editing)
        {
            if (!_drew) _editHintPill!.Draw(g, _dim, _editHintArea, EditHint, Theme.Body);
            DrawBar(g);
            return;
        }
        if (!_dragging)
        {
            _hintPill.Draw(g, _dim, _hintArea, _hint, Theme.Body);
            DrawArmButton(g);
        }
        _sizePill.Draw(g, _dim, LabelRect(_current), $"{_current.Width} × {_current.Height}", Theme.Strong);
    }

    /// <summary>Contorno fino com cantoneiras, por fora da área para não cobrir nenhum pixel dela.</summary>
    private static void DrawFrame(Graphics g, Rectangle r)
    {
        using (var line = new Pen(Color.FromArgb(230, 255, 255, 255), 1)) g.DrawRectangle(line, r.X - 1, r.Y - 1, r.Width + 1, r.Height + 1);
        if (r.Width < 24 || r.Height < 24) return;
        int arm = Math.Min(22, Math.Min(r.Width, r.Height) / 3);
        using var corner = new SolidBrush(Theme.Accent);
        foreach (int side in new[] { 0, 1 })
            foreach (int end in new[] { 0, 1 })
            {
                int x = side == 0 ? r.X - 4 : r.Right + 1, y = end == 0 ? r.Y - 4 : r.Bottom + 1;
                g.FillRectangle(corner, side == 0 ? x : x + 3 - arm, y, arm, 3);
                g.FillRectangle(corner, x, end == 0 ? y : y + 3 - arm, 3, arm);
            }
    }

    /// <summary>Etiqueta de vidro sobre a tela congelada. Só refaz o vidro quando muda de lugar.</summary>
    private sealed class Pill : IDisposable
    {
        public const int Margin = 22;
        private readonly Glass _glass;
        private readonly Surface _back, _body;
        private Rectangle? _at;

        public Size Size { get; }

        public Pill(Size size)
        {
            Size = size;
            _glass = new Glass(size.Width, size.Height, size.Height / 2f, Margin, 1);
            _back = new Surface(_glass.Width, _glass.Height);
            _body = new Surface(_glass.Width, _glass.Height);
        }

        public void Draw(Graphics g, Bitmap behind, Rectangle r, string text, Font font)
        {
            Glass(g, behind, r);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            Theme.Write(g, text, font, Theme.Text, r, StringAlignment.Center);
        }

        /// <summary>Só a peça de vidro; quem chama desenha o conteúdo por cima.</summary>
        public unsafe void Glass(Graphics g, Bitmap behind, Rectangle r)
        {
            var outer = Rectangle.Inflate(r, Margin, Margin);
            if (_at != r)
            {
                using (var b = Graphics.FromImage(_back.Image)) { b.Clear(Color.Black); b.DrawImage(behind, new Rectangle(Point.Empty, outer.Size), outer, GraphicsUnit.Pixel); }
                _glass.Render(_back.Bits, _body.Bits);
                _at = r;
            }
            g.DrawImage(_body.Image, outer, new Rectangle(Point.Empty, outer.Size), GraphicsUnit.Pixel);
        }

        public void Dispose() { _back.Dispose(); _body.Dispose(); }
    }

    /// <summary>Janelas visíveis, da frente para trás.</summary>
    private static List<Rectangle> FindWindows(Rectangle screen)
    {
        var found = new List<Rectangle>();
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
            if (Native.DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            if ((Native.GetWindowLong(h, -20) & Native.WS_EX_TRANSPARENT) != 0) return true; // camadas que o mouse atravessa
            var name = new StringBuilder(64);
            Native.GetClassName(h, name, 64);
            if (name.ToString() is "Progman" or "WorkerW") return true; // área de trabalho
            if (Native.DwmGetWindowAttribute(h, 9, out Native.RECT raw, 16) != 0) return true;
            var r = Rectangle.Intersect(raw.ToRectangle(), screen);
            if (r.Width < 24 || r.Height < 24) return true;
            r.Offset(-screen.X, -screen.Y);
            found.Add(r);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _dim.Dispose();
            foreach (var pill in new[] { _hintPill, _sizePill, _armPill, _barPill, _editHintPill }) pill?.Dispose();
        }
        base.Dispose(disposing);
    }
}
