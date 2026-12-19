using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace KoalaShot;

/// <summary>
/// Lê a imagem final do monitor direto da placa de vídeo (DXGI Desktop Duplication).
/// Enxerga jogos em tela cheia exclusiva e não toca no processo do jogo.
/// Os números entre colchetes são as posições dos métodos nas interfaces COM.
/// </summary>
internal static unsafe class DesktopDuplication
{
    private const int WaitTimeout = unchecked((int)0x887A0027), AccessLost = unchecked((int)0x887A0026), InvalidCall = unchecked((int)0x887A0001);
    private const uint FormatBgra8 = 87;

    [StructLayout(LayoutKind.Sequential)]
    private struct OutputDesc { public fixed char Name[32]; public Native.RECT Bounds; public int Attached; public int Rotation; public IntPtr Monitor; }

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameInfo
    {
        public long LastPresentTime, LastMouseUpdateTime;
        public uint AccumulatedFrames; public int RectsCoalesced, ProtectedContentMaskedOut;
        public int PointerX, PointerY, PointerVisible;
        public uint MetadataSize, PointerShapeSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TextureDesc { public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccess, Misc; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mapped { public byte* Data; public uint RowPitch, DepthPitch; }

    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(in Guid iid, out void* factory);
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(void* adapter, int driverType, IntPtr software, uint flags,
        void* levels, uint levelCount, uint sdkVersion, out void* device, void* level, out void* context);

    private static readonly Guid IidFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Guid IidOutput1 = new("00cddea8-939b-4b83-a340-a685226666cc");
    private static readonly Guid IidTexture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    private static void** Vt(void* obj) => *(void***)obj;

    private static void Release(void* obj)
    {
        if (obj != null) ((delegate* unmanaged<void*, uint>)Vt(obj)[2])(obj);
    }

    private static void* Query(void* obj, Guid iid)
    {
        void* result = null;
        Check(((delegate* unmanaged<void*, Guid*, void**, int>)Vt(obj)[0])(obj, &iid, &result), "QueryInterface");
        return result;
    }

    private static void Check(int hr, string step)
    {
        if (hr < 0) throw new InvalidOperationException($"{step} 0x{hr:X8}");
    }

    // Abrir o dispositivo leva uns 250 ms, tempo demais para pegar uma jogada: fica aberto entre capturas.
    private static readonly object Gate = new();
    private static IntPtr _monitor;
    private static void* _output, _device, _context;
    private static int _rotation;

    /// <summary>Deixa a conexão pronta para a primeira captura já sair rápida.</summary>
    public static void Prepare(IntPtr monitor)
    {
        lock (Gate)
        {
            try { Open(monitor); }
            catch (Exception ex) { Log.Write("DXGI: " + ex.Message); Close(); }
        }
    }

    /// <summary>null se a placa de vídeo não deixou ler este monitor; quem chama usa o caminho comum.</summary>
    public static Bitmap? Capture(IntPtr monitor, bool exclusive = false)
    {
        lock (Gate)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    Open(monitor);
                    return _rotation > 1 ? null : Read(exclusive); // monitor girado: o caminho comum já entrega na posição certa
                }
                catch (Exception ex)
                {
                    // A conexão guardada caduca se o driver reinicia ou o modo de vídeo muda: reabre uma vez.
                    Log.Write($"DXGI, tentativa {attempt}: {ex.Message}");
                    Close();
                    if (attempt == 2) return null;
                }
            }
        }
    }

    private static void Open(IntPtr monitor)
    {
        if (_device != null && _monitor == monitor) return;
        Close();
        if (!FindOutput(monitor, out void* adapter, out _output, out _rotation)) throw new InvalidOperationException("monitor não encontrado");
        try { Check(D3D11CreateDevice(adapter, 0, IntPtr.Zero, 0x20, null, 0, 7, out _device, null, out _context), "D3D11CreateDevice"); }
        finally { Release(adapter); }
        _monitor = monitor;
    }

    private static void Close()
    {
        Release(_context); Release(_device); Release(_output);
        _context = _device = _output = null;
        _monitor = IntPtr.Zero;
    }

    private static bool FindOutput(IntPtr monitor, out void* adapter, out void* output, out int rotation)
    {
        adapter = output = null;
        rotation = 0;
        Check(CreateDXGIFactory1(IidFactory1, out void* factory), "CreateDXGIFactory1");
        try
        {
            for (uint a = 0; ; a++)
            {
                void* ad = null;
                if (((delegate* unmanaged<void*, uint, void**, int>)Vt(factory)[12])(factory, a, &ad) < 0) return false;
                for (uint o = 0; ; o++)
                {
                    void* ou = null;
                    if (((delegate* unmanaged<void*, uint, void**, int>)Vt(ad)[7])(ad, o, &ou) < 0) break;
                    OutputDesc desc;
                    ((delegate* unmanaged<void*, OutputDesc*, int>)Vt(ou)[7])(ou, &desc);
                    if (desc.Monitor == monitor) { adapter = ad; output = ou; rotation = desc.Rotation; return true; }
                    Release(ou);
                }
                Release(ad);
            }
        }
        finally { Release(factory); }
    }

    private static void* Duplicate(void* output1)
    {
        // Durante uma troca de modo de vídeo a placa recusa por instantes: tenta de novo.
        void* dup = null;
        int hr = 0;
        for (int i = 0; i < 8; i++)
        {
            hr = ((delegate* unmanaged<void*, void*, void**, int>)Vt(output1)[22])(output1, _device, &dup);
            if (hr >= 0) return dup;
            Thread.Sleep(40);
        }
        Check(hr, "DuplicateOutput");
        return null;
    }

    private static Bitmap? Read(bool exclusive)
    {
        void* output1 = null, dup = null;
        Bitmap? best = null;
        bool done = false;
        try
        {
            output1 = Query(_output, IidOutput1);
            int frames = 0, lost = 0;
            long deadline = Environment.TickCount64 + (exclusive ? 1200 : 600), firstAt = 0;
            while (Environment.TickCount64 < deadline)
            {
                if (dup == null) { dup = Duplicate(output1); frames = 0; }
                FrameInfo info;
                void* resource = null;
                int hr = ((delegate* unmanaged<void*, uint, FrameInfo*, void**, int>)Vt(dup)[8])(dup, 50, &info, &resource);
                if (hr == WaitTimeout)
                {
                    if (frames > 0 && Environment.TickCount64 - firstAt > 400) break; // nada novo: a tela está parada
                    continue;
                }
                if (hr is AccessLost or InvalidCall && ++lost <= 6) { Release(dup); dup = null; continue; } // o modo de vídeo mexeu: reconecta
                Check(hr, "AcquireNextFrame");
                try
                {
                    best?.Dispose();
                    best = null;
                    best = ToBitmap(_device, _context, resource);
                }
                finally
                {
                    Release(resource);
                    ((delegate* unmanaged<void*, int>)Vt(dup)[14])(dup);
                }
                if (++frames == 1) firstAt = Environment.TickCount64;
                // Em tela cheia exclusiva o primeiro quadro é o que havia ANTES do jogo. Fora dela, pode vir vazio.
                if (exclusive && frames == 1) continue;
                if (!ScreenGrabber.IsBlack(best)) { done = true; return best; }
            }
            if (exclusive && frames <= 1) Log.Write("DXGI: só veio o primeiro quadro, a imagem pode ser antiga");
            done = true;
            return best;
        }
        finally
        {
            if (!done) best?.Dispose();
            Release(dup);
            Release(output1);
        }
    }

    private static Bitmap ToBitmap(void* device, void* context, void* resource)
    {
        void* texture = null, staging = null;
        try
        {
            texture = Query(resource, IidTexture2D);
            TextureDesc d;
            ((delegate* unmanaged<void*, TextureDesc*, void>)Vt(texture)[10])(texture, &d);
            if (d.Format != FormatBgra8) throw new InvalidOperationException($"formato de cor {d.Format} não suportado");
            d.MipLevels = d.ArraySize = d.SampleCount = 1;
            d.SampleQuality = d.BindFlags = d.Misc = 0;
            d.Usage = 3;            // STAGING
            d.CpuAccess = 0x20000;  // READ
            Check(((delegate* unmanaged<void*, TextureDesc*, void*, void**, int>)Vt(device)[5])(device, &d, null, &staging), "CreateTexture2D");
            ((delegate* unmanaged<void*, void*, void*, void>)Vt(context)[47])(context, staging, texture);

            Mapped map;
            Check(((delegate* unmanaged<void*, void*, uint, int, uint, Mapped*, int>)Vt(context)[14])(context, staging, 0, 1, 0, &map), "Map");
            try
            {
                int w = (int)d.Width, h = (int)d.Height;
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                for (int y = 0; y < h; y++)
                    Buffer.MemoryCopy(map.Data + (long)y * map.RowPitch, (byte*)data.Scan0 + (long)y * data.Stride, data.Stride, w * 4L);
                bmp.UnlockBits(data);
                return bmp;
            }
            finally { ((delegate* unmanaged<void*, void*, uint, void>)Vt(context)[15])(context, staging, 0); }
        }
        finally { Release(staging); Release(texture); }
    }
}
