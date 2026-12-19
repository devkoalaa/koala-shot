using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace KoalaShot;

/// <summary>Preferências do usuário, gravadas em koala-shot.json na pasta de dados (<see cref="AppData"/>).</summary>
internal sealed class Settings
{
    private static readonly string FilePath = Path.Combine(AppData.Folder, "koala-shot.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public bool SaveToDisk { get; set; } = true;
    public bool GameSound { get; set; } = true;
    public bool AutoUpdate { get; set; } = true;
    public GameMode GameMode { get; set; } = GameMode.Auto;
    public Dictionary<CaptureMode, Shortcut?[]> Shortcuts { get; set; } = DefaultShortcuts();
    public string Folder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Koala Shot");

    public static Dictionary<CaptureMode, Shortcut?[]> DefaultShortcuts() => new()
    {
        [CaptureMode.Area] = new Shortcut?[] { new(Mods.None, Keys.PrintScreen), new(Mods.Win | Mods.Shift, Keys.S) },
        [CaptureMode.Monitor] = new Shortcut?[] { new(Mods.Ctrl, Keys.PrintScreen), null },
        [CaptureMode.Monitor1] = new Shortcut?[] { new(Mods.Win | Mods.Shift, Keys.D1), null },
        [CaptureMode.Monitor2] = new Shortcut?[] { new(Mods.Win | Mods.Shift, Keys.D2), null },
        [CaptureMode.Window] = new Shortcut?[] { new(Mods.Alt, Keys.PrintScreen), null },
        [CaptureMode.CropLast] = new Shortcut?[] { new(Mods.Shift, Keys.PrintScreen), null },
    };

    public Binding[] Bindings() =>
        Shortcuts.SelectMany(p => (p.Value ?? Array.Empty<Shortcut?>()).OfType<Shortcut>().Select(s => new Binding(p.Key, s))).ToArray();

    public static Settings Load()
    {
        var s = new Settings();
        try { if (File.Exists(FilePath)) s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? s; }
        catch (Exception ex) { Log.Write("Configuração ilegível, usando o padrão: " + ex.Message); }
        s.Shortcuts ??= new();
        foreach (var (mode, slots) in DefaultShortcuts())
            if (!s.Shortcuts.TryGetValue(mode, out var mine) || mine is not { Length: 2 })
            {
                // ação nova em configuração antiga: o padrão não pode tomar um atalho que a pessoa já usa
                var used = s.Bindings().Select(b => b.Shortcut).ToHashSet();
                s.Shortcuts[mode] = slots.Select(x => x is { } k && used.Contains(k) ? null : x).ToArray();
            }
        return s;
    }

    public void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json)); }
        catch (Exception ex) { Log.Write("Não salvou a configuração: " + ex.Message); }
    }

    public static bool StartWithWindows
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("KoalaShot") is string; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("KoalaShot", $"\"{Environment.ProcessPath}\" --background");
            else k.DeleteValue("KoalaShot", false);
        }
    }
}
