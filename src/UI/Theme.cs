using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace KoalaShot;

/// <summary>Cores, letras e peças de desenho comuns a toda a interface.</summary>
internal static class Theme
{
    public static readonly Color Text = Color.FromArgb(250, 255, 255, 255);
    public static readonly Color Muted = Color.FromArgb(205, 226, 234, 238);
    public static readonly Color Accent = Color.FromArgb(126, 232, 190);
    public static readonly Color Danger = Color.FromArgb(255, 138, 124);

    public static readonly Font Title = new("Segoe UI Semibold", 17, GraphicsUnit.Pixel);
    public static readonly Font Strong = new("Segoe UI Semibold", 14, GraphicsUnit.Pixel);
    public static readonly Font Body = new("Segoe UI", 13, GraphicsUnit.Pixel);
    public static readonly Font Small = new("Segoe UI", 12, GraphicsUnit.Pixel);
    private static readonly string IconFamily = FontFamily.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
    private static readonly Dictionary<float, Font> IconFonts = new();

    public const string IconArea = "\uF407", IconMonitor = "\uE7F4", IconCrop = "\uE7A8", IconCopy = "\uE8C8", IconFolder = "\uE838",
        IconClose = "\uE8BB", IconCheck = "\uE73E", IconWarning = "\uE7BA", IconReset = "\uE72C", IconShield = "\uEA18", IconPower = "\uE7E8";

    public static Color White(float alpha) => Color.FromArgb((int)(Math.Clamp(alpha, 0, 1) * 255), 255, 255, 255);

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        float d = Math.Max(0.1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>Peça de vidro sobre o vidro: véu claro e fio de luz que some para baixo.</summary>
    public static void Tile(Graphics g, RectangleF r, float radius, float veil, float rim = 0.17f)
    {
        using var path = Round(r, radius);
        using (var fill = new LinearGradientBrush(Grow(r), White(veil * 1.25f), White(veil * 0.75f), 90f)) g.FillPath(fill, path);
        Rim(g, r, radius, rim);
    }

    public static void Rim(Graphics g, RectangleF r, float radius, float strength)
    {
        var inner = RectangleF.Inflate(r, -0.5f, -0.5f);
        using var path = Round(inner, radius - 0.5f);
        using var brush = new LinearGradientBrush(Grow(r), White(strength), White(strength * 0.22f), 65f);
        using var pen = new Pen(brush, 1);
        g.DrawPath(pen, path);
    }

    private static RectangleF Grow(RectangleF r) => RectangleF.Inflate(r, 1, 1); // o degradê não pode repetir na última linha

    public static void Write(Graphics g, string text, Font font, Color color, RectangleF r,
        StringAlignment align = StringAlignment.Near, StringAlignment line = StringAlignment.Center, bool wrap = false)
    {
        if (text.Length == 0 || r.Width <= 0 || r.Height <= 0) return;
        using var t = g.Transform;
        float zoom = t.Elements[0];
        var at = new PointF(r.X * zoom + t.OffsetX, r.Y * zoom + t.OffsetY);
        int x = (int)MathF.Floor(at.X + 0.01f), y = (int)MathF.Floor(at.Y + 0.01f);
        var key = new Letters(text, font, color.ToArgb(), r.Size, zoom, align, line, wrap);
        if (!Ready.TryGetValue(key, out var image))
        {
            if (Ready.Count > 400) { foreach (var old in Ready.Values) old.Dispose(); Ready.Clear(); }
            Ready[key] = image = Smooth(key);
        }
        var state = g.Save();
        g.ResetTransform();
        g.InterpolationMode = InterpolationMode.NearestNeighbor; // cópia ponto a ponto
        g.DrawImage(image, new Rectangle(x - Spare, y - Spare, image.Width, image.Height), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
        g.Restore(state);
    }

    private readonly record struct Letters(string Text, Font Font, int Color, SizeF Size, float Zoom, StringAlignment Align, StringAlignment Line, bool Wrap);
    private static readonly Dictionary<Letters, Bitmap> Ready = new();
    private const int Fine = 4, Spare = 3;
    internal static readonly List<string> Vanished = new(); // testes: textos que saíram em branco
    private static readonly byte[] Weight = Enumerable.Range(0, 256).Select(i => (byte)Math.Round(255 * Math.Pow(i / 255.0, 0.78))).ToArray();

    /// <summary>
    /// O texto do GDI+ em tamanho pequeno sai serrilhado. Aqui ele é desenhado 4 vezes maior e reduzido,
    /// com um leve reforço no peso, porque letra clara em fundo escuro afina ao suavizar.
    /// </summary>
    private static unsafe Bitmap Smooth(Letters k)
    {
        int w = (int)MathF.Ceiling(k.Size.Width * k.Zoom) + Spare * 2, h = (int)MathF.Ceiling(k.Size.Height * k.Zoom) + Spare * 2;
        using var big = new Bitmap(w * Fine, h * Fine, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(big))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.ScaleTransform(k.Zoom * Fine, k.Zoom * Fine);
            g.TranslateTransform(Spare / k.Zoom, Spare / k.Zoom);
            var r = new RectangleF(PointF.Empty, k.Size);
            if (!k.Wrap && k.Line == StringAlignment.Center) r.Inflate(0, 12); // o GDI+ apaga a linha inteira se faltar uma fração de ponto na altura
            Plain(g, k.Text, k.Font, Color.White, r, k.Align, k.Line, k.Wrap);
        }
        var color = Color.FromArgb(k.Color);
        var small = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        var from = big.LockBits(new Rectangle(0, 0, big.Width, big.Height), ImageLockMode.ReadOnly, big.PixelFormat);
        var to = small.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, small.PixelFormat);
        bool any = false;
        for (int y = 0; y < h; y++)
        {
            uint* row = (uint*)(to.Scan0 + y * to.Stride);
            for (int x = 0; x < w; x++)
            {
                int sum = 0;
                for (int j = 0; j < Fine; j++)
                {
                    byte* p = (byte*)from.Scan0 + (y * Fine + j) * from.Stride + x * Fine * 4 + 3;
                    for (int i = 0; i < Fine; i++) sum += p[i * 4];
                }
                any |= sum > 0;
                float a = Weight[sum / (Fine * Fine)] / 255f * (color.A / 255f);
                row[x] = (uint)(a * 255 + 0.5f) << 24 | (uint)(a * color.R + 0.5f) << 16 | (uint)(a * color.G + 0.5f) << 8 | (uint)(a * color.B + 0.5f);
            }
        }
        big.UnlockBits(from);
        small.UnlockBits(to);
        if (!any && Vanished.Count < 50) Vanished.Add(k.Text);
        return small;
    }

    private static void Plain(Graphics g, string text, Font font, Color color, RectangleF r, StringAlignment align, StringAlignment line, bool wrap)
    {
        using var f = new StringFormat(StringFormat.GenericTypographic) { Alignment = align, LineAlignment = line, Trimming = StringTrimming.EllipsisCharacter };
        if (!wrap) f.FormatFlags |= StringFormatFlags.NoWrap;
        using var b = new SolidBrush(color);
        g.DrawString(text, font, b, r, f);
    }

    public static void Icon(Graphics g, string glyph, float size, Color color, RectangleF r)
    {
        if (!IconFonts.TryGetValue(size, out var font)) IconFonts[size] = font = new Font(IconFamily, size, GraphicsUnit.Pixel);
        Write(g, glyph, font, color, r, StringAlignment.Center);
    }

    /// <summary>Encaixa a imagem inteira no retângulo, com cantos arredondados.</summary>
    public static void Picture(Graphics g, Image image, RectangleF r, float radius)
    {
        float k = Math.Min(r.Width / image.Width, r.Height / image.Height);
        float w = Math.Max(2, image.Width * k), h = Math.Max(2, image.Height * k);
        var at = new RectangleF(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
        radius = Math.Min(radius, Math.Min(w, h) / 4);
        using var path = Round(at, radius);
        using var fill = new TextureBrush(image, WrapMode.TileFlipXY); // preencher, e não recortar, deixa o canto liso
        fill.TranslateTransform(at.X, at.Y);
        fill.ScaleTransform(w / image.Width, h / image.Height);
        g.FillPath(fill, path);
        Rim(g, at, radius, 0.22f);
    }

    /// <summary>Miniatura própria, para não segurar a captura inteira.</summary>
    public static Bitmap Thumbnail(Image src, int maxWidth, int maxHeight)
    {
        float k = Math.Min(1, Math.Min((float)maxWidth / src.Width, (float)maxHeight / src.Height));
        var bmp = new Bitmap(Math.Max(1, (int)(src.Width * k)), Math.Max(1, (int)(src.Height * k)));
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(src, 0, 0, bmp.Width, bmp.Height);
        return bmp;
    }
}

/// <summary>Menu do botão direito, escuro e arredondado.</summary>
internal sealed class DarkMenu : ToolStripProfessionalRenderer
{
    private static readonly Color Back = Color.FromArgb(32, 38, 42);

    public static ContextMenuStrip Create()
    {
        var menu = new ContextMenuStrip { Renderer = new DarkMenu(), BackColor = Back, ForeColor = Color.White, ShowImageMargin = false, Font = new Font("Segoe UI", 9.75f), Padding = new Padding(4, 6, 4, 6) };
        menu.HandleCreated += (_, _) => { int round = 2; DwmSetWindowAttribute(menu.Handle, 33, ref round, 4); }; // cantos do Windows 11; o 10 ignora
        return menu;
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { using var b = new SolidBrush(Back); e.Graphics.FillRectangle(b, e.AffectedBounds); }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.Round(new RectangleF(3, 1, e.Item.Width - 6, e.Item.Height - 2), 6);
        using var b = new SolidBrush(Color.FromArgb(62, 72, 78));
        e.Graphics.FillPath(b, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Color.White : Color.FromArgb(140, 150, 156);
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var p = new Pen(Color.FromArgb(66, 76, 82));
        e.Graphics.DrawLine(p, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2);
    }
}
