namespace KoalaShot;

/// <summary>O ícone vem pronto de design\gerar.py e viaja dentro do executável.</summary>
internal static class KoalaIcon
{
    private static Stream Open(string name) =>
        typeof(KoalaIcon).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"Faltou {name} no executável");

    /// <summary>Desenho grande, 256 x 256.</summary>
    public static Bitmap Picture()
    {
        using var s = Open("koala.png");
        using var raw = new Bitmap(s);
        return new Bitmap(raw); // cópia própria: o GDI+ exigiria o arquivo aberto
    }

    /// <summary>Versão simplificada para a bandeja, no tamanho que o Windows pede para a escala da tela.</summary>
    public static Icon Tray()
    {
        using var s = Open("koala.ico");
        return new Icon(s, SystemInformation.SmallIconSize);
    }
}
