using System.Text.Json;
using ERechnungCheck.Core.Config;

namespace ERechnungCheck.Gui.Filing;

/// <summary>
/// Kundenspezifisch (Stadt Pfungstadt): speichert den Basis-Ordner (Netzlaufwerk),
/// in dessen Unterordner abgelegte Rechnungen einsortiert werden.
/// </summary>
internal static class FilingStore
{
    private sealed class Dto { public string? Root { get; set; } }

    private static string Path_ => System.IO.Path.Combine(CheckConfig.AppDir, "filing.json");

    public static string? LoadRoot()
    {
        try
        {
            if (File.Exists(Path_))
                return JsonSerializer.Deserialize<Dto>(File.ReadAllText(Path_))?.Root;
        }
        catch { /* ignore */ }
        return null;
    }

    public static void SaveRoot(string root)
    {
        try
        {
            Directory.CreateDirectory(CheckConfig.AppDir);
            File.WriteAllText(Path_, JsonSerializer.Serialize(new Dto { Root = root },
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* best effort */ }
    }
}
