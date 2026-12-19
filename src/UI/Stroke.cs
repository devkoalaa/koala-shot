using System.Drawing.Drawing2D;

namespace KoalaShot;

internal enum DrawTool { Pen, Arrow, Box }

/// <summary>Um traço feito sobre o print: caneta livre, seta ou retângulo.</summary>
internal sealed class Stroke
{
    private readonly List<Point> _points = new();

    public Stroke(DrawTool tool, Color color, float width, Point start)
    {
        Tool = tool;
        Color = color;
        Width = width;
        _points.Add(start);
    }

    public DrawTool Tool { get; }
    public Color Color { get; }
    public float Width { get; }

    /// <summary>Leva o traço até o ponto e devolve a região que precisa ser redesenhada.</summary>
    public Rectangle Extend(Point p)
    {
        if (Tool == DrawTool.Pen)
        {
            var last = _points[^1];
            if (last != p) _points.Add(p);
            return Around(last, p); // só o pedaço novo: o resto do risco não mudou
        }
        var before = Bounds;
        if (_points.Count == 1) _points.Add(p); else _points[1] = p;
        return Rectangle.Union(before, Bounds);
    }

    /// <summary>Tudo o que o traço ocupa, com folga para a espessura e a ponta da seta.</summary>
    public Rectangle Bounds
    {
        get
        {
            var all = Around(_points[0], _points[0]);
            foreach (var p in _points) all = Rectangle.Union(all, Around(p, p));
            return all;
        }
    }

    private Rectangle Around(Point a, Point b)
    {
        int pad = (int)(Width * 5) + 6;
        return Rectangle.Inflate(Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1), pad, pad);
    }

    public void Paint(Graphics g)
    {
        using var pen = new Pen(Color, Width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(Color);
        Point a = _points[0], b = _points[^1];

        switch (Tool)
        {
            case DrawTool.Pen when _points.Count == 1:
                g.FillEllipse(fill, a.X - Width / 2, a.Y - Width / 2, Width, Width);
                break;
            case DrawTool.Pen:
                g.DrawLines(pen, _points.ToArray());
                break;
            case DrawTool.Box when _points.Count == 2:
                pen.LineJoin = LineJoin.Miter;
                g.DrawRectangle(pen, Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
                break;
            case DrawTool.Arrow when _points.Count == 2:
                PaintArrow(g, pen, fill, a, b);
                break;
        }
    }

    private void PaintArrow(Graphics g, Pen pen, Brush fill, PointF a, PointF b)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y, length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 1) return;
        float ux = dx / length, uy = dy / length;
        float head = Math.Min(length, Math.Max(12, Width * 4.5f)), half = head * 0.5f;
        var neck = new PointF(b.X - ux * head, b.Y - uy * head);

        if (length > head) g.DrawLine(pen, a, neck);
        g.FillPolygon(fill, new[] { b, new PointF(neck.X - uy * half, neck.Y + ux * half), new PointF(neck.X + uy * half, neck.Y - ux * half) });
    }
}
