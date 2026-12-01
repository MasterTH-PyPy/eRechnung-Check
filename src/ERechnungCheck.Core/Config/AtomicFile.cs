namespace ERechnungCheck.Core.Config;

/// <summary>
/// Schreibt Dateien atomar: erst in eine temporaere Datei im selben Verzeichnis, dann per
/// Umbenennen an die Zielstelle. Verhindert beschaedigte/halb geschriebene Dateien, auch auf
/// Netzlaufwerken bei (seltenem) parallelem Zugriff.
/// </summary>
public static class AtomicFile
{
    public static void WriteAllText(string path, string content)
    {
        string full = Path.GetFullPath(path);
        string dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);

        string tmp = Path.Combine(dir, "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllText(tmp, content);
        try
        {
            if (File.Exists(full))
                File.Replace(tmp, full, destinationBackupFileName: null, ignoreMetadataErrors: true);
            else
                File.Move(tmp, full);
        }
        catch (Exception) when (TryFallback(tmp, full))
        {
            // Fallback hat gegriffen.
        }
        finally
        {
            if (File.Exists(tmp)) { try { File.Delete(tmp); } catch { /* ignore */ } }
        }
    }

    // Manche Netz-Dateisysteme unterstuetzen File.Replace nicht -> direktes Ueberschreiben als Rueckfall.
    private static bool TryFallback(string tmp, string full)
    {
        try { File.Copy(tmp, full, overwrite: true); return true; }
        catch { return false; }
    }
}
