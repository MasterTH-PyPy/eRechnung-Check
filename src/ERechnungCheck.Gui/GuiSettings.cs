using System.Text.Json;
using ERechnungCheck.Core.Config;

namespace ERechnungCheck.Gui;

/// <summary>Persistente GUI-Einstellungen (Fenstergroesse/-position, Splitter) je Benutzer.</summary>
public sealed class GuiSettings
{
    public int Width { get; set; }
    public int Height { get; set; }
    public int X { get; set; } = int.MinValue;
    public int Y { get; set; } = int.MinValue;
    public bool Maximized { get; set; }
    public int SplitterDistance { get; set; }

    /// <summary>Zuletzt verwendeter Ordner beim Datei-Oeffnen.</summary>
    public string? LastDir { get; set; }

    public bool HasLocation => X != int.MinValue && Y != int.MinValue;

    private static string Path_ => System.IO.Path.Combine(CheckConfig.AppDir, "gui-settings.json");

    public static GuiSettings Load()
    {
        try
        {
            if (File.Exists(Path_))
                return JsonSerializer.Deserialize<GuiSettings>(File.ReadAllText(Path_)) ?? new GuiSettings();
        }
        catch { /* beschaedigt -> Standard */ }
        return new GuiSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(CheckConfig.AppDir);
            File.WriteAllText(Path_, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* best effort */ }
    }
}
