namespace KoalaShot;

/// <summary>Monitor 1, 2... na numeração que o Windows dá às saídas de vídeo.</summary>
internal static class Monitors
{
    private static Screen[] All() => Screen.AllScreens
        .OrderBy(s => int.TryParse(new string(s.DeviceName.Where(char.IsDigit).ToArray()), out int n) ? n : int.MaxValue).ToArray();

    public static bool IsNumbered(CaptureMode mode) => mode is CaptureMode.Monitor1 or CaptureMode.Monitor2;

    /// <summary>null = esse monitor não está ligado agora.</summary>
    public static Screen? Find(CaptureMode mode) => IsNumbered(mode) ? All().ElementAtOrDefault(mode - CaptureMode.Monitor1) : null;

    public static FullscreenInfo Info(Screen s) =>
        new(Native.MonitorFromPoint(new Point(s.Bounds.X + s.Bounds.Width / 2, s.Bounds.Y + s.Bounds.Height / 2), 2), s.Bounds, false, false, false);

    /// <summary>De que lado da mesa ele está, para ninguém ter que adivinhar o número.</summary>
    public static string Where(CaptureMode mode)
    {
        if (Find(mode) is not { } me) return "não conectado";
        var others = Screen.AllScreens.Where(s => s.DeviceName != me.DeviceName).Select(s => s.Bounds).ToArray();
        if (others.Length == 0) return "o único ligado";
        var b = me.Bounds;
        if (others.All(o => o.Left >= b.Right)) return "à esquerda";
        if (others.All(o => o.Right <= b.Left)) return "à direita";
        if (others.All(o => o.Top >= b.Bottom)) return "em cima";
        if (others.All(o => o.Bottom <= b.Top)) return "embaixo";
        return me.Primary ? "principal" : $"{b.Width} × {b.Height}";
    }
}
