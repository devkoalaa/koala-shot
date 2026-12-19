using System.Media;

namespace KoalaShot;

/// <summary>Confirmação sonora para quando não dá para mostrar aviso na tela. Só toca depois da cópia conferida.</summary>
internal static class Sounds
{
    private static readonly SoundPlayer Good = Make((1500, 0.05), (2100, 0.09));
    private static readonly SoundPlayer Bad = Make((330, 0.14), (220, 0.22));

    public static void Play(bool ok)
    {
        try { (ok ? Good : Bad).Play(); }
        catch (Exception ex) { Log.Write("Som: " + ex.Message); }
    }

    private static SoundPlayer Make(params (double Hz, double Seconds)[] notes)
    {
        const int rate = 44100;
        var samples = new List<short>();
        foreach (var (hz, seconds) in notes)
        {
            int n = (int)(rate * seconds);
            for (int i = 0; i < n; i++)
                samples.Add((short)(Math.Sin(2 * Math.PI * hz * i / rate) * Math.Min(1, i / 60.0) * (1 - (double)i / n) * 7000));
        }
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        int bytes = samples.Count * 2;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(bytes);
        foreach (short s in samples) w.Write(s);
        ms.Position = 0;
        var player = new SoundPlayer(ms);
        player.Load();
        return player;
    }
}
