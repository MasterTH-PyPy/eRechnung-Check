using System.Text.Json;
using ERechnungCheck.Core.Config;

namespace ERechnungCheck.Gui.Filing;

/// <summary>
/// Kundenspezifisch (Stadt Pfungstadt): speichert den Basis-Ordner (Netzlaufwerk) fuer die
/// manuelle Ablage (Baum) sowie den Zielordner der automatischen Batch-Ablage.
/// </summary>
internal static class FilingStore
{
    private sealed class Dto
    {
        public string? Root { get; set; }        // manuelle Ablage (Ordnerbaum)
        public string? BatchRoot { get; set; }    // automatische Batch-Ablage (valide Rechnungen)
    }

    private static string Path_ => System.IO.Path.Combine(CheckConfig.AppDir, "filing.json");

    private static Dto Load()
    {
        try
        {
            if (File.Exists(Path_))
                return JsonSerializer.Deserialize<Dto>(File.ReadAllText(Path_)) ?? new Dto();
        }
        catch { /* ignore */ }
        return new Dto();
    }

    private static void Save(Dto dto)
    {
        try
        {
            Directory.CreateDirectory(CheckConfig.AppDir);
            File.WriteAllText(Path_, JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* best effort */ }
    }

    public static string? LoadRoot() => Load().Root;

    public static void SaveRoot(string root)
    {
        var d = Load();
        d.Root = root;
        Save(d);
    }

    public static string? LoadBatchRoot() => Load().BatchRoot;

    public static void SaveBatchRoot(string root)
    {
        var d = Load();
        d.BatchRoot = root;
        Save(d);
    }
}
