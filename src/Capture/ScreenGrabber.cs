using System.Drawing.Imaging;

namespace KoalaShot;

/// <summary>Tira a foto da tela: GDI no uso comum, placa de vídeo no que estiver em tela cheia.</summary>
internal static class ScreenGrabber
{
    /// <summary>Monitor do jogo. Placa de vídeo primeiro, caminho comum como reserva.</summary>
    public static Bitmap Game(FullscreenInfo game)
    {
        var image = DesktopDuplication.Capture(game.Monitor, game.Exclusive);
        if (image is not null && !IsBlack(image)) return image;
        try
        {
            var common = Gdi(game.Bounds);
            if (image is null || !IsBlack(common)) { image?.Dispose(); return common; }
            common.Dispose();
        }
        catch (Exception ex) when (image is not null) { Log.Write("GDI: " + ex.Message); }
        return image!;
    }

    /// <summary>Todos os monitores. O que estiver em tela cheia é lido da placa de vídeo.</summary>
    public static Bitmap Everything(Rectangle screen, FullscreenInfo full)
    {
        var shot = Gdi(screen);
        if (!full.Covers) return shot;
        using var precise = DesktopDuplication.Capture(full.Monitor, full.Exclusive);
        if (precise is null || precise.Size != full.Bounds.Size || IsBlack(precise)) return shot;
        using var g = Graphics.FromImage(shot);
        g.DrawImage(precise, new Rectangle(full.Bounds.X - screen.X, full.Bounds.Y - screen.Y, precise.Width, precise.Height),
            0, 0, precise.Width, precise.Height, GraphicsUnit.Pixel);
        return shot;
    }

    private static Bitmap Gdi(Rectangle area)
    {
        var bmp = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb);
        try
        {
            using var g = Graphics.FromImage(bmp);
            g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            return bmp;
        }
        catch { bmp.Dispose(); throw; }
    }

    public static Bitmap Crop(Bitmap source, Rectangle area)
    {
        var result = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb);
        using var g = Graphics.FromImage(result);
        g.DrawImage(source, new Rectangle(Point.Empty, area.Size), area, GraphicsUnit.Pixel);
        return result;
    }

    /// <summary>Amostra uma grade de 64 x 64 pontos.</summary>
    public static bool IsBlack(Bitmap image)
    {
        for (int i = 0; i < 64; i++)
            for (int j = 0; j < 64; j++)
                if ((image.GetPixel(image.Width * i / 64, image.Height * j / 64).ToArgb() & 0xFFFFFF) != 0) return false;
        return true;
    }
}
