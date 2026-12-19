using System.Text.Json.Serialization;

namespace KoalaShot;

/// <summary>Mesmos valores dos MOD_* do Windows.</summary>
[Flags]
internal enum Mods { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 }

internal readonly record struct Shortcut(Mods Mods, Keys Key)
{
    /// <summary>Teclas que podem ser atalho sozinhas, sem atrapalhar a digitação.</summary>
    [JsonIgnore]
    public bool IsSafe => (Mods & ~Mods.Shift) != 0
        || Key is >= Keys.F1 and <= Keys.F24 or >= Keys.NumPad0 and <= Keys.Divide
            or Keys.PrintScreen or Keys.Pause or Keys.Scroll or Keys.Insert;

    public override string ToString()
    {
        var parts = new List<string>();
        if (Mods.HasFlag(Mods.Ctrl)) parts.Add("Ctrl");
        if (Mods.HasFlag(Mods.Win)) parts.Add("Win");
        if (Mods.HasFlag(Mods.Alt)) parts.Add("Alt");
        if (Mods.HasFlag(Mods.Shift)) parts.Add("Shift");
        parts.Add(KeyName(Key));
        return string.Join("+", parts);
    }

    private static string KeyName(Keys key)
    {
        switch (key)
        {
            case Keys.PrintScreen: return "Print Screen";
            case Keys.Scroll: return "Scroll Lock";
            case Keys.Space: return "Espaço";
            case Keys.Enter: return "Enter";
            case Keys.PageUp: return "Page Up";
            case Keys.PageDown: return "Page Down";
            case >= Keys.NumPad0 and <= Keys.NumPad9: return "Num " + (key - Keys.NumPad0);
            case >= Keys.Multiply and <= Keys.Divide: return "Num " + "*+,-./"[key - Keys.Multiply];
        }
        uint c = Native.MapVirtualKey((uint)key, 2) & 0xFFFF; // letra, número ou símbolo do teclado do usuário
        return c > 32 ? char.ToUpper((char)c).ToString() : key.ToString();
    }
}

internal readonly record struct Binding(CaptureMode Mode, Shortcut Shortcut);
