using System.Text.Json;

namespace ERechnungCheck.Gui.Postfach;

/// <summary>
/// Branch-spezifische Einstellungen des Postfach-Fensters (Größe/Position/Splitter) und die
/// konfigurierbare Standardfrist. Liegt im netzlaufwerktauglichen Data-Ordner (siehe AppPaths).
/// </summary>
internal sealed class PostfachSettings
{
    public int Width { get; set; }
    public int Height { get; set; }
    public int X { get; set; } = int.MinValue;
    public int Y { get; set; } = int.MinValue;
    public bool Maximized { get; set; }
    public int SplitterDistance { get; set; }

    /// <summary>Standardfrist (YYYY-MM-DD), bis zu der einfache Rechnungen akzeptiert werden.</summary>
    public string AcceptsUntil { get; set; } = "2028-01-01";

    public bool HasLocation => X != int.MinValue && Y != int.MinValue;

    private static string Path_ => AppPaths.File("postfach-settings.json");

    public static PostfachSettings Load()
    {
        try
        {
            if (File.Exists(Path_))
                return JsonSerializer.Deserialize<PostfachSettings>(File.ReadAllText(Path_)) ?? new PostfachSettings();
        }
        catch { /* Standard */ }
        return new PostfachSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllText(Path_, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* best effort */ }
    }
}
