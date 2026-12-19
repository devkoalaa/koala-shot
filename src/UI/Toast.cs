namespace KoalaShot;

/// <summary>Aviso de vidro no canto da tela. Nunca rouba o foco. Clicar executa a ação e fecha.</summary>
internal sealed class Toast : GlassWindow
{
    private readonly Bitmap? _thumb;
    private readonly string _title, _detail;
    private readonly bool _error;
    private readonly Action? _onClick;
    private readonly System.Windows.Forms.Timer _life;

    public Toast(string title, string detail, bool error = false, Image? image = null, Action? onClick = null) : base(new SizeF(384, 116), 30)
    {
        _title = title;
        _detail = detail;
        _error = error;
        _onClick = onClick;
        Text = "Koala Shot - aviso";
        Cursor = onClick is null ? Cursors.Default : Cursors.Hand;
        if (image is not null) _thumb = Theme.Thumbnail(image, 348, 252);
        _life = new System.Windows.Forms.Timer { Interval = error ? 9000 : 2800 };
        _life.Tick += (_, _) => { _life.Stop(); Vanish(); };
    }

    public void Open() { OpenInCorner(); _life.Start(); }

    protected override void OnVanished() => Close();

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= Native.WS_EX_NOACTIVATE; return cp; }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        try { if (e.Button == MouseButtons.Left) _onClick?.Invoke(); }
        catch (Exception ex) { Log.Write("Não abriu o arquivo: " + ex.Message); }
        Vanish();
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
