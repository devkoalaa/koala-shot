using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace KoalaShot;

internal readonly record struct CopyResult(bool Ok, string? Error);

/// <summary>
/// Cópia direta pelo Win32. Os dados vão inteiros para o Windows (sem "entrega sob demanda"),
/// então continuam disponíveis mesmo se o Koala Shot fechar.
/// </summary>
internal static class ClipboardWriter
{
    private static readonly uint PngFormat = Native.RegisterClipboardFormat("PNG");
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(5);

    public static async Task<CopyResult> CopyAsync(IntPtr owner, Bitmap image, byte[] png)
    {
        byte[] dib = ToDib(image);
        string error = "";

        for (int attempt = 1; attempt <= 3; attempt++)
        {
            // Outro programa pode estar com a área de transferência aberta: insiste em vez de desistir.
            var sw = Stopwatch.StartNew();
            bool opened;
            while (!(opened = Native.OpenClipboard(owner)) && sw.Elapsed < OpenTimeout)
                await Task.Delay(30);
            if (!opened) return new(false, $"Área de transferência travada por {WhoHoldsIt()}");

            try
            {
                if (!Native.EmptyClipboard()) error = $"EmptyClipboard falhou ({Marshal.GetLastWin32Error()})";
                else if (!Put(Native.CF_DIB, dib)) error = "O Windows recusou a imagem";
                else { Put(PngFormat, png); error = ""; }
            }
            finally { Native.CloseClipboard(); }

            // Confere depois de um instante se a imagem realmente ficou lá.
            await Task.Delay(120);
            if (error == "" && Native.IsClipboardFormatAvailable(Native.CF_DIB)) return new(true, null);
            if (error == "") error = "Outro programa apagou a área de transferência logo após a cópia";
            Log.Write($"Cópia, tentativa {attempt}: {error}");
        }
        return new(false, error);
    }

    private static bool Put(uint format, byte[] data)
    {
        IntPtr mem = Native.GlobalAlloc(Native.GMEM_MOVEABLE, (UIntPtr)data.Length);
        if (mem == IntPtr.Zero) return false;
        IntPtr ptr = Native.GlobalLock(mem);
        if (ptr == IntPtr.Zero) { Native.GlobalFree(mem); return false; }
        Marshal.Copy(data, 0, ptr, data.Length);
        Native.GlobalUnlock(mem);
        if (Native.SetClipboardData(format, mem) != IntPtr.Zero) return true; // agora a memória é do Windows
        Log.Write($"SetClipboardData({format}) falhou ({Marshal.GetLastWin32Error()})");
        Native.GlobalFree(mem);
        return false;
    }

    /// <summary>BITMAPINFOHEADER + pixels 32bpp, de baixo para cima.</summary>
    private static byte[] ToDib(Bitmap image)
    {
        int w = image.Width, h = image.Height, stride = w * 4;
        var dib = new byte[40 + stride * h];
        BitConverter.TryWriteBytes(dib.AsSpan(0), 40);
        BitConverter.TryWriteBytes(dib.AsSpan(4), w);
        BitConverter.TryWriteBytes(dib.AsSpan(8), h);
        BitConverter.TryWriteBytes(dib.AsSpan(12), (short)1);
        BitConverter.TryWriteBytes(dib.AsSpan(14), (short)32);
        BitConverter.TryWriteBytes(dib.AsSpan(20), stride * h);

        var data = image.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (int y = 0; y < h; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, dib, 40 + (h - 1 - y) * stride, stride);
        }
        finally { image.UnlockBits(data); }
        for (int i = 43; i < dib.Length; i += 4) dib[i] = 255; // opaco
        return dib;
    }

    private static string WhoHoldsIt()
    {
        try
        {
            IntPtr hwnd = Native.GetOpenClipboardWindow();
            if (hwnd == IntPtr.Zero) return "programa desconhecido";
            Native.GetWindowThreadProcessId(hwnd, out uint pid);
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch { return "programa desconhecido"; }
    }
}
