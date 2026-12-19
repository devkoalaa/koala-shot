namespace KoalaShot;

/// <summary>Onde ficam a configuração e o log: ao lado do executável; se a pasta não aceitar gravação, em %LOCALAPPDATA%\KoalaShot.</summary>
internal static class AppData
{
    public static readonly string Folder = Pick();

    private static string Pick()
    {
        try
        {
            string probe = Path.Combine(AppContext.BaseDirectory, ".koala-teste");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return AppContext.BaseDirectory;
        }
        catch
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KoalaShot");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
