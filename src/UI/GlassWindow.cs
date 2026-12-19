using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace KoalaShot;

/// <summary>Imagem em memória que o GDI, o GDI+ e o vidro enxergam ao mesmo tempo.</summary>
internal sealed unsafe class Surface : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Header { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, Xppm, Yppm, Used, Important; }

    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref Header info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);

    private readonly IntPtr _dib, _old;
    public IntPtr Dc { get; }
    public uint* Bits { get; }
    public int Count { get; }
    public Bitmap Image { get; }

    public Surface(int width, int height)
    {
        Dc = CreateCompatibleDC(IntPtr.Zero);
        var info = new Header { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 };
        _dib = CreateDIBSection(Dc, ref info, 0, out IntPtr bits, IntPtr.Zero, 0);
        if (_dib == IntPtr.Zero) { DeleteDC(Dc); throw new InvalidOperationException("Sem memória para desenhar a janela"); }
        _old = SelectObject(Dc, _dib);
        Bits = (uint*)bits;
        Count = width * height;
        Image = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, bits);
    }

    public Span<uint> Pixels => new(Bits, Count);

    public void Dispose()
    {
        Image.Dispose();
        SelectObject(Dc, _old);
        DeleteObject(_dib);
        DeleteDC(Dc);
    }
}

/// <summary>
/// Janela inteira de vidro. Fica invisível para capturas de tela, e por isso consegue olhar
/// o que está atrás dela o tempo todo: o vidro acompanha o fundo ao vivo.
/// Se o Windows não permitir (10 antigo), usa a foto do momento em que abriu.
/// </summary>
internal abstract class GlassWindow : Form
{
    [StructLayout(LayoutKind.Sequential)] private struct Blend { public byte Op, Flags, Alpha, Format; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr screen, ref Point position, ref Size size, IntPtr source, ref Point origin, uint key, ref Blend blend, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint op);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint action, uint param, out int value, uint flags);

    /// <summary>Margem em volta da forma, onde mora a sombra. Medidas em unidades de 96 dpi.</summary>
    protected const int Edge = 34;

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<string, (float Value, float Speed)> _springs = new();
    private readonly float _radius;
    private Glass? _glass;
    private Surface? _back, _next, _body, _frame;
    private Point _home, _grabbedAt;
    private bool _live, _moving, _dirty, _closing;
    private int _slide;
    private float _step, _fade = 1;
    private double _lastTick, _lastGrab;

    /// <summary>Testes: deixa a janela aparecer em capturas, sem o modo ao vivo.</summary>
    internal static bool VisibleToCapture { get; set; }
    internal Color BodyAt(int x, int y) => _body!.Image.GetPixel(x, y);
    internal bool IsLive => _live;

    protected SizeF Shape { get; }
    protected float Zoom { get; private set; } = 1;
    protected static bool Animated { get; } = !SystemParametersInfo(0x1042, 0, out int on, 0) || on != 0; // respeita "efeitos de animação" do Windows

    protected GlassWindow(SizeF shape, float radius)
    {
        Shape = shape;
        _radius = radius;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        _timer.Tick += (_, _) => Tick();
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST; return cp; }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_DPICHANGED) return; // o tamanho é decidido ao abrir
        base.WndProc(ref m);
    }

    /// <summary>Desenha o conteúdo. A origem é o canto da forma, em unidades de 96 dpi.</summary>
    protected abstract void Draw(Graphics g);

    /// <summary>Abre no canto inferior direito da área livre do monitor onde está o mouse.</summary>
    protected void OpenInCorner()
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        GetDpiForMonitor(Native.MonitorFromPoint(Cursor.Position, 2), 0, out uint dpi, out _);
        Build(dpi == 0 ? 1 : dpi / 96f);
        int gap = (int)(14 * Zoom), edge = (int)(Edge * Zoom);
        _home = new Point(area.Right - gap - _glass!.Width + edge, area.Bottom - gap - _glass.Height + edge);
        Bounds = new Rectangle(_home, new Size(_glass.Width, _glass.Height));
        _live = !VisibleToCapture && SetWindowDisplayAffinity(Handle, 0x11); // WDA_EXCLUDEFROMCAPTURE

        _slide = 0;
        _fade = 1;
        Grab(); // antes de aparecer: o fundo está limpo mesmo sem o modo ao vivo
        _closing = false;
        _springs["abrir"] = (Animated ? 0 : 1, 0);
        _lastTick = _clock.Elapsed.TotalSeconds;
        Compose();
        Show();
        _timer.Start();
    }

    /// <summary>Some suavemente; em seguida chama OnVanished.</summary>
    protected void Vanish() { if (Visible) { _closing = true; _dirty = true; } }

    /// <summary>Desiste de sumir, se estava sumindo.</summary>
    protected void Stay() { _closing = false; _dirty = true; }

    /// <summary>Volta a aparecer em capturas, para a pessoa poder fotografar o próprio Koala Shot. Vale até a janela reabrir.</summary>
    internal void ShowInCaptures()
    {
        if (!_live) return;
        _live = false; // sem isto o vidro leria a si mesmo
        SetWindowDisplayAffinity(Handle, 0);
        for (int i = 0; i < 3; i++) Native.DwmFlush(); // espera a tela ser montada de novo com ela
    }

    /// <summary>Onde está a forma visível, sem a margem da sombra. Bounds não serve: fica parado no começo da animação.</summary>
    internal Rectangle ShapeBounds => Rectangle.Inflate(new Rectangle(_home, new Size(_glass!.Width, _glass.Height)), -(int)(Edge * Zoom), -(int)(Edge * Zoom));

    protected void VanishNow()
    {
        _timer.Stop();
        Hide();
        OnVanished();
    }

    protected virtual void OnVanished() { }

    protected void Redraw() => _dirty = true;

    /// <summary>Deslocamento horizontal em pixels a partir do canto onde abriu. O vidro acompanha o fundo novo.</summary>
    protected int Slide
    {
        get => _slide;
        set { if (_slide != value) { _slide = value; _dirty = true; } }
    }

    /// <summary>Opacidade da janela inteira, de 0 a 1.</summary>
    protected float Fade
    {
        get => _fade;
        set { value = Math.Clamp(value, 0, 1); if (_fade != value) { _fade = value; _dirty = true; } }
    }

    private Point Place => new(_home.X + _slide, _home.Y);

    /// <summary>Chamado antes de cada quadro que vai ser redesenhado: lugar de mover molas próprias.</summary>
    protected virtual void Animate() { }

    /// <summary>Põe a mola em um valor e velocidade dados, para ela continuar dali.</summary>
    protected void SetSpring(string id, float value, float speed = 0) => _springs[id] = (value, speed);

    /// <summary>Valor que persegue o alvo como uma mola. bounce = 0 chega sem passar do ponto.</summary>
    protected float Spring(string id, float target, float speed = 18, float bounce = 0)
    {
        if (!_springs.TryGetValue(id, out var s)) { _springs[id] = (target, 0); return target; }
        if (!Animated) { _springs[id] = (target, 0); return target; }
        float damping = 2 * (1 - bounce) * speed, left = _step;
        while (left > 0)
        {
            float dt = Math.Min(left, 0.004f);
            s.Speed += ((target - s.Value) * speed * speed - s.Speed * damping) * dt;
            s.Value += s.Speed * dt;
            left -= dt;
        }
        if (Math.Abs(target - s.Value) < 0.002f && Math.Abs(s.Speed) < 0.02f) s = (target, 0);
        else _moving = true;
        _springs[id] = s;
        return s.Value;
    }

    private void Build(float zoom)
    {
        if (_glass is not null && zoom == Zoom) return;
        DisposeSurfaces();
        Zoom = zoom;
        _glass = new Glass((int)(Shape.Width * zoom), (int)(Shape.Height * zoom), _radius * zoom, (int)(Edge * zoom), zoom);
        _back = new Surface(_glass.Width, _glass.Height);
        _next = new Surface(_glass.Width, _glass.Height);
        _body = new Surface(_glass.Width, _glass.Height);
        _frame = new Surface(_glass.Width, _glass.Height);
    }

    /// <summary>Olha o fundo de novo. false = nada mudou, nada a refazer.</summary>
    private unsafe bool Grab(bool onlyIfChanged = false)
    {
        IntPtr screen = GetDC(IntPtr.Zero);
        var place = Place;
        try { BitBlt(_next!.Dc, 0, 0, _glass!.Width, _glass.Height, screen, place.X, place.Y, 0x00CC0020); }
        finally { ReleaseDC(IntPtr.Zero, screen); }
        _grabbedAt = place;
        if (onlyIfChanged && _next.Pixels.SequenceEqual(_back!.Pixels)) return false;
        (_back, _next) = (_next, _back);
        _glass.Render(_back.Bits, _body!.Bits);
        return true;
    }

    private void Tick()
    {
        double now = _clock.Elapsed.TotalSeconds;
        _step = (float)Math.Min(0.05, now - _lastTick);
        _lastTick = now;
        bool paint = _moving || _dirty;
        _moving = _dirty = false;
        if (paint) Animate();
        bool moved = Place != _grabbedAt; // saiu do lugar: o fundo atrás do vidro é outro
        if (_live && !_closing && (moved || now - _lastGrab > 0.04)) { _lastGrab = now; paint |= Grab(onlyIfChanged: !moved); }
        if (!paint) return;
        Compose();
    }

    private void Compose()
    {
        float open = Spring("abrir", _closing ? 0 : 1, _closing ? 34 : 20);
        if (_closing && open < 0.03f) { VanishNow(); return; }
        PaintFrame();

        IntPtr screen = GetDC(IntPtr.Zero);
        try
        {
            var at = new Point(_home.X + _slide, _home.Y + (int)((1 - open) * 18 * Zoom));
            var size = new Size(_glass!.Width, _glass.Height);
            var origin = Point.Empty;
            var blend = new Blend { Alpha = (byte)(Math.Clamp(open, 0, 1) * _fade * 255), Format = 1 };
            if (!UpdateLayeredWindow(Handle, screen, ref at, ref size, _frame!.Dc, ref origin, 0, ref blend, 2))
                Log.Write($"UpdateLayeredWindow falhou ({Marshal.GetLastWin32Error()})");
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }
    }

    private void PaintFrame()
    {
        _body!.Pixels.CopyTo(_frame!.Pixels);
        using var g = Graphics.FromImage(_frame.Image);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.ScaleTransform(Zoom, Zoom);
        g.TranslateTransform(Edge, Edge);
        Draw(g);
    }

    /// <summary>Desenha sobre um fundo dado, sem abrir janela (testes e prévias).</summary>
    internal unsafe Bitmap Preview(Bitmap backdrop, Point at, float zoom, float seconds = 2)
    {
        Build(zoom);
        using (var g = Graphics.FromImage(_back!.Image))
            g.DrawImage(backdrop, new Rectangle(0, 0, _glass!.Width, _glass.Height), new Rectangle(at, new Size(_glass.Width, _glass.Height)), GraphicsUnit.Pixel);
        _glass.Render(_back.Bits, _body!.Bits);
        _step = 0;
        PaintFrame();
        _step = seconds; // segunda passada com as molas já assentadas
        PaintFrame();
        var result = new Bitmap(backdrop.Width, backdrop.Height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(result))
        {
            g.DrawImage(backdrop, new Rectangle(Point.Empty, backdrop.Size));
            g.DrawImage(_frame!.Image, new Rectangle(at, new Size(_glass.Width, _glass.Height)));
        }
        return result;
    }

    protected PointF ToShape(Point client) => new(client.X / Zoom - Edge, client.Y / Zoom - Edge);

    // O conteúdo vem todo do UpdateLayeredWindow.
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    private void DisposeSurfaces() { _back?.Dispose(); _next?.Dispose(); _body?.Dispose(); _frame?.Dispose(); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _timer.Dispose(); DisposeSurfaces(); }
        base.Dispose(disposing);
    }
}
