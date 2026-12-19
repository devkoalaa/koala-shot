namespace KoalaShot;

/// <summary>Versão do programa, a mesma do <c>Version</c> no .csproj.</summary>
internal static class AppVersion
{
    public static readonly Version Current = Normalize(typeof(AppVersion).Assembly.GetName().Version);

    public static string Text => Current.ToString(3);

    /// <summary>Sempre três números, para "1.2" e "1.2.0.0" serem a mesma versão que "1.2.0".</summary>
    public static Version Normalize(Version? v) => v is null ? new(0, 0, 0) : new(v.Major, v.Minor, Math.Max(v.Build, 0));
}
