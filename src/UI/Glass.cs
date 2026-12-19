using System.Numerics;

namespace KoalaShot;

/// <summary>
/// Material de vidro. Miolo no estilo acrílico (desfoque, cor viva, grão) e borda que funciona como lente:
/// a imagem de trás entorta, separa levemente as cores e recebe um fio de luz.
/// A geometria é calculada uma vez por tamanho; cada quadro só reamostra o fundo.
/// </summary>
internal sealed unsafe class Glass
{
    private struct Px { public float Cover, Shadow, Edge, Dx, Dy, Light; }

    private const int Down = 4, BlurRadius = 4;
    private static readonly Vector4 Tint = new(30, 23, 18, 0); // BGR
    private static readonly Vector4 Luma = new(0.114f, 0.587f, 0.299f, 0);
    private static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };

    private readonly Px[] _map;
    private readonly int _sw, _sh;
    private Vector4[] _small, _temp;
    private readonly Vector4[] _lens; // fundo só levemente desfocado: é o que a borda entorta

    /// <summary>Tamanho total, com a margem onde fica a sombra.</summary>
    public int Width { get; }
    public int Height { get; }

    public Glass(int shapeWidth, int shapeHeight, float radius, int margin, float scale)
    {
        Width = shapeWidth + margin * 2;
        Height = shapeHeight + margin * 2;
        _map = new Px[Width * Height];
        _sw = (Width + Down - 1) / Down;
        _sh = (Height + Down - 1) / Down;
        _small = new Vector4[_sw * _sh];
        _temp = new Vector4[_sw * _sh];
        _lens = new Vector4[_sw * _sh];

        radius = Math.Min(radius, Math.Min(shapeWidth, shapeHeight) / 2f);
        float bezel = Math.Min(24 * scale, radius), bend = bezel * 1.35f;
        float cx = Width / 2f, cy = Height / 2f, hx = shapeWidth / 2f - radius, hy = shapeHeight / 2f - radius;
        var light = Vector2.Normalize(new Vector2(-0.55f, -0.83f));

        Parallel.For(0, Height, Threads, y =>
        {
            for (int x = 0; x < Width; x++)
            {
                float px = x + 0.5f - cx, py = y + 0.5f - cy;
                float inside = -Distance(px, py, hx, hy, radius, out var n);
                ref var p = ref _map[y * Width + x];
                p.Cover = Math.Clamp(inside + 0.5f, 0, 1);
                if (p.Cover < 1 && margin > 2)
                {
                    float outside = Math.Max(0, Distance(px, py - margin * 0.22f, hx, hy, radius, out _));
                    float k = outside / (margin * 0.74f);
                    p.Shadow = k < 1 ? 0.36f * (1 - k) * (1 - k) * (1 - k) : 0;
                }
                if (p.Cover <= 0) continue;

                float t = Math.Clamp(inside / bezel, 0, 1), back = 1 - t;
                float lens = 1 - MathF.Sqrt(1 - back * back); // perfil de uma borda arredondada
                p.Edge = back * back;
                p.Dx = -n.X * lens * bend;
                p.Dy = -n.Y * lens * bend;

                // fio de luz: só um brilho no alto à esquerda e um reflexo menor no canto oposto, nunca um contorno
                float facing = Vector2.Dot(n, light);
                float glint = facing > 0 ? MathF.Pow(facing, 1.6f) : 0.55f * MathF.Pow(-facing, 2.2f);
                float line = Math.Clamp(1.1f * scale - Math.Abs(inside - 0.8f * scale), 0, 1);
                float sheen = MathF.Pow(1 - Math.Clamp((py + cy - margin) / shapeHeight, 0, 1), 3) * 0.055f;
                p.Light = line * (0.05f + 0.24f * glint) + p.Edge * (0.015f + 0.05f * glint) + sheen;
            }
        });
    }

    /// <summary>Distância até a borda (negativa dentro) e para onde a borda aponta.</summary>
    private static float Distance(float px, float py, float hx, float hy, float r, out Vector2 n)
    {
        float qx = Math.Abs(px) - hx, qy = Math.Abs(py) - hy;
        float sx = px < 0 ? -1 : 1, sy = py < 0 ? -1 : 1;
        if (qx > 0 && qy > 0)
        {
            float len = MathF.Sqrt(qx * qx + qy * qy);
            n = len > 0.001f ? new Vector2(sx * qx / len, sy * qy / len) : new Vector2(sx, 0);
            return len - r;
        }
        if (qx > qy) { n = new Vector2(sx, 0); return qx - r; }
        n = new Vector2(0, sy);
        return qy - r;
    }

    /// <summary>src: o que está atrás, BGRA. dst: BGRA com alfa pré-multiplicado. Ambos Width x Height, sem folga entre linhas.</summary>
    public void Render(uint* src, uint* dst)
    {
        Shrink(src);
        for (int i = 0; i < 3; i++)
        {
            BlurRows(i == 0 ? 1 : BlurRadius);
            BlurColumns(i == 0 ? 1 : BlurRadius);
            if (i == 0) _small.CopyTo(_lens, 0);
        }

        var sum = Vector4.Zero;
        foreach (var c in _small) sum += c;
        float brightness = Vector4.Dot(sum / _small.Length, Luma) / 255f;

        Parallel.For(0, Height, Threads, y =>
        {
            uint seed = (uint)(y * 7919 + 17);
            for (int x = 0; x < Width; x++)
            {
                ref readonly var p = ref _map[y * Width + x];
                if (p.Cover <= 0) { dst[y * Width + x] = (uint)(p.Shadow * 255) << 24; continue; }

                var soft = Sample(_small, x + p.Dx, y + p.Dy);
                float gray = Vector4.Dot(soft, Luma);
                // fundo claro pede vidro mais escuro, para o texto continuar legível e a borda não virar um halo branco
                float tint = 0.40f + 0.38f * (0.4f * brightness + 0.6f * gray / 255f);
                var c = Vector4.Clamp(new Vector4(gray) + (soft - new Vector4(gray)) * 1.75f, Vector4.Zero, new Vector4(255));
                if (p.Edge > 0.004f)
                {
                    // cada cor entorta um pouco diferente, como em um prisma
                    var lens = new Vector4(
                        Sample(_lens, x + p.Dx * 1.06f, y + p.Dy * 1.06f).X,
                        Sample(_lens, x + p.Dx, y + p.Dy).Y,
                        Sample(_lens, x + p.Dx * 0.94f, y + p.Dy * 0.94f).Z, 0);
                    c = Vector4.Lerp(c, lens, Math.Min(1, p.Edge * 1.3f));
                }
                c = Vector4.Lerp(c, Tint, tint);
                seed = seed * 1664525 + 1013904223;
                c += new Vector4(((seed >> 24) - 127.5f) * 0.022f);
                c = Vector4.Lerp(c, new Vector4(255), Math.Min(1, p.Light));

                float a = p.Cover + p.Shadow * (1 - p.Cover);
                c = Vector4.Clamp(c * p.Cover, Vector4.Zero, new Vector4(a * 255));
                dst[y * Width + x] = (uint)(a * 255 + 0.5f) << 24 | (uint)c.Z << 16 | (uint)c.Y << 8 | (uint)c.X;
            }
        });
    }

    private static Vector4 Unpack(uint c) => new(c & 255, (c >> 8) & 255, (c >> 16) & 255, 0);

    private Vector4 Sample(Vector4[] from, float x, float y)
    {
        x = Math.Clamp((x + 0.5f) / Down - 0.5f, 0, _sw - 1);
        y = Math.Clamp((y + 0.5f) / Down - 0.5f, 0, _sh - 1);
        int ix = (int)x, iy = (int)y, jx = Math.Min(ix + 1, _sw - 1), jy = Math.Min(iy + 1, _sh - 1);
        return Vector4.Lerp(
            Vector4.Lerp(from[iy * _sw + ix], from[iy * _sw + jx], x - ix),
            Vector4.Lerp(from[jy * _sw + ix], from[jy * _sw + jx], x - ix), y - iy);
    }

    private void Shrink(uint* src)
    {
        for (int y = 0; y < _sh; y++)
            for (int x = 0; x < _sw; x++)
            {
                var sum = Vector4.Zero;
                int n = 0;
                for (int j = y * Down; j < Math.Min(Height, (y + 1) * Down); j++)
                    for (int i = x * Down; i < Math.Min(Width, (x + 1) * Down); i++) { sum += Unpack(src[j * Width + i]); n++; }
                _small[y * _sw + x] = sum / n;
            }
    }

    private void BlurRows(int radius) => Box(_sh, _sw, 1, _sw, radius);
    private void BlurColumns(int radius) => Box(_sw, _sh, _sw, 1, radius);

    /// <summary>Média móvel: custo fixo por ponto, qualquer que seja o raio.</summary>
    private void Box(int lines, int count, int step, int lineStep, int radius)
    {
        for (int l = 0; l < lines; l++)
        {
            int o = l * lineStep;
            Vector4 At(int i) => _small[o + Math.Clamp(i, 0, count - 1) * step];
            var sum = Vector4.Zero;
            for (int i = -radius; i <= radius; i++) sum += At(i);
            for (int i = 0; i < count; i++)
            {
                _temp[o + i * step] = sum / (radius * 2 + 1);
                sum += At(i + radius + 1) - At(i - radius);
            }
        }
        (_small, _temp) = (_temp, _small);
    }
}
