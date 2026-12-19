namespace KoalaShot;

/// <summary>Aviso de vidro no canto da tela. Nunca rouba o foco. Clicar executa a ação e fecha; arrastar para a direita dispensa.</summary>
internal sealed class Toast : GlassWindow
{
    private readonly Bitmap? _thumb;
    private readonly string _title, _detail;
    private readonly bool _error;
    private readonly Action? _onClick;
    private readonly System.Windows.Forms.Timer _life;

    /// <param name="seconds">Quanto tempo fica na tela; sem valor, some rápido se deu certo e demora se for erro.</param>
    public Toast(string title, string detail, bool error = false, Image? image = null, Action? onClick = null, double? seconds = null) : base(new SizeF(384, 116), 30)
    {
        _title = title;
        _detail = detail;
        _error = error;
        _onClick = onClick;
        Text = "Koala Shot - aviso";
        Cursor = onClick is null ? Cursors.Default : Cursors.Hand;
        if (image is not null) _thumb = Theme.Thumbnail(image, 348, 252);
        _life = new System.Windows.Forms.Timer { Interval = (int)((seconds ?? (error ? 9 : 2.8)) * 1000) };
        _life.Tick += (_, _) => { _life.Stop(); Vanish(); };
    }

    public void Open() { OpenInCorner(); _life.Start(); }

    protected override void OnVanished() => Close();

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= Native.WS_EX_NOACTIVATE; return cp; }
    }

    // ---- arrastar para a direita dispensa o aviso

    private const string DragSpring = "arrasto";
    private bool _dragging, _dragged, _flung;
    private int _grabX, _lastX;
    private long _lastMove;
    private float _velocity; // pixels por segundo, positivo para a direita

    /// <summary>Quanto o aviso anda até sumir de vez.</summary>
    private float FlingDistance => Shape.Width * Zoom;

    private void SlideTo(float x)
    {
        Slide = (int)x;
        Fade = 1 - Math.Max(0, x) / FlingDistance;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _life.Stop(); // na mão da pessoa, o aviso não some sozinho
        Stay();
        _dragging = true;
        _dragged = _flung = false;
        _velocity = 0;
        _lastX = Cursor.Position.X;
        _grabX = _lastX - Slide;
        _lastMove = Environment.TickCount64;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_dragging) return;
        int x = Cursor.Position.X; // posição na tela: a janela anda junto com o mouse
        float dx = x - _grabX;
        if (dx < 0) dx *= 0.2f; // para a esquerda ele resiste
        if (Math.Abs(dx) > 5 * Zoom) _dragged = true;

        long now = Environment.TickCount64;
        if (now > _lastMove)
        {
            _velocity = (x - _lastX) * 1000f / (now - _lastMove);
            _lastX = x;
            _lastMove = now;
        }
        SetSpring(DragSpring, dx, _velocity);
        SlideTo(dx);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) { Vanish(); return; }
        if (!_dragging) return;
        _dragging = false;

        if (!_dragged) // foi um clique
        {
            SetSpring(DragSpring, 0);
            SlideTo(0);
            try { _onClick?.Invoke(); }
            catch (Exception ex) { Log.Write("Não abriu o arquivo: " + ex.Message); }
            Vanish();
            return;
        }

        if (Environment.TickCount64 - _lastMove > 80) _velocity = 0; // parou antes de soltar
        _flung = Slide > FlingDistance * 0.3f || _velocity > 800 * Zoom;
        if (!_flung) _life.Start();
        Redraw();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!_dragging || Capture) return;
        _dragging = false; // o Windows tirou o mouse no meio do arrasto: volta ao lugar
        _life.Start();
        Redraw();
    }

    protected override void Animate()
    {
        if (_dragging) return;
        float x = Spring(DragSpring, _flung ? FlingDistance : 0, _flung ? 26 : 22, _flung ? 0 : 0.2f);
        SlideTo(x);
        if (_flung && x >= FlingDistance - 1) Vanish();
    }

    protected override void Draw(Graphics g)
    {
        float x = 22;
        if (_thumb is not null) { Theme.Picture(g, _thumb, new RectangleF(16, 16, 116, 84), 10); x = 150; }
        var badge = new RectangleF(x, 18, 22, 22);
        using (var b = new SolidBrush(_error ? Color.FromArgb(230, 196, 62, 48) : Color.FromArgb(235, 34, 150, 112))) g.FillEllipse(b, badge);
        Theme.Icon(g, _error ? Theme.IconWarning : Theme.IconCheck, 11, Color.White, badge);
        Theme.Write(g, _title, Theme.Title, Theme.Text, new RectangleF(x + 31, 17, Shape.Width - x - 45, 24));
        Theme.Write(g, _detail, Theme.Body, Theme.Muted, new RectangleF(x, 46, Shape.Width - x - 18, 56), line: StringAlignment.Near, wrap: true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _life.Dispose(); _thumb?.Dispose(); }
        base.Dispose(disposing);
    }
}
