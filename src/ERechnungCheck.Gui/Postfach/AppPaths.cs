namespace ERechnungCheck.Gui.Postfach;

/// <summary>
/// Branch-spezifisch (Stadt Pfungstadt): Ablageort fuer die netzlaufwerktauglichen Daten
/// (Konto, Tracking-DB, Vorlage, Ablage-Pfade, Fenstereinstellungen). Standard: Unterordner
/// „Data" neben der EXE; wenn dort nicht schreibbar, Rueckfall auf %AppData%\ERechnungCheck.
/// (WebView2-Cache und KoSIT-Validator bleiben bewusst lokal bzw. unter CheckConfig.AppDir.)
/// </summary>
internal static class AppPaths
{
    private static string? _dataDir;

    public static string DataDir => _dataDir ??= Resolve();

    public static string File(string name) => System.IO.Path.Combine(DataDir, name);

    private static string Resolve()
    {
        try
        {
            string dir = System.IO.Path.Combine(AppContext.BaseDirectory, "Data");
            Directory.CreateDirectory(dir);
            string probe = System.IO.Path.Combine(dir, ".writetest");
            System.IO.File.WriteAllText(probe, "x");
            System.IO.File.Delete(probe);
            return dir;
        }
        catch
        {
            string fallback = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ERechnungCheck");
            Directory.CreateDirectory(fallback);
            return fallback;
        }
    }
}
