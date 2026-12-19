namespace KoalaShot;

/// <summary>Log em texto (koala-shot.log), recomeçado ao passar de 500 KB.</summary>
internal static class Log
{
    private static readonly string FilePath = Path.Combine(AppData.Folder, "koala-shot.log");
    private static readonly object Gate = new();

    public static void Write(string text)
    {
        lock (Gate)
        {
            try
            {
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 500_000) File.Delete(FilePath);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {text}{Environment.NewLine}");
            }
            catch { /* o log nunca derruba o app */ }
        }
    }
}
