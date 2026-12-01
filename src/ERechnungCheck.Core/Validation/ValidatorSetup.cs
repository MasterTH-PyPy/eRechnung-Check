using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ERechnungCheck.Core.Validation;

/// <summary>
/// Richtet die KoSIT-Validierung auf dem Zielrechner ein. Zwei Wege:
/// <list type="bullet">
///   <item><see cref="RunAsync"/> – laedt validationtool-Jar, XRechnung-Konfiguration und
///   (falls kein Java 11+ vorhanden) eine portable Temurin-JRE aus dem Internet.</item>
///   <item><see cref="SetupFromLocal"/> – richtet alles aus einer lokalen ZIP/einem Ordner ein
///   (fuer Umgebungen ohne Internetzugang).</item>
/// </list>
/// In beiden Faellen muss kein Binary im Repository liegen.
/// </summary>
public static class ValidatorSetup
{
    public sealed record SetupResult(string JavaPath, string ValidatorJar, string Scenarios, string Repository);

    // Portable OpenJDK (Eclipse Temurin) JRE 17, Windows x64, direkt von der Adoptium-API.
    private const string TemurinJreUrl =
        "https://api.adoptium.net/v3/binary/latest/17/ga/windows/x64/jre/hotspot/normal/eclipse";

    private static HttpClient NewClient()
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true })
        {
            Timeout = TimeSpan.FromMinutes(15)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("erechnung-check-setup/1.0");
        return client;
    }

    /// <summary>
    /// Richtet den Validator in <paramref name="targetDir"/> ein. <paramref name="log"/> erhaelt
    /// Fortschrittsmeldungen. Mit <paramref name="ensureJre"/>=false wird keine JRE geladen
    /// (nur sinnvoll, wenn bereits ein funktionierendes Java im PATH liegt).
    /// </summary>
    public static async Task<SetupResult> RunAsync(string targetDir, Action<string> log, bool ensureJre = true,
                                                   CancellationToken ct = default)
    {
        Directory.CreateDirectory(targetDir);
        using var http = NewClient();

        // Der KoSIT-Validator ist fuer Java 11+ kompiliert. Ein aelteres System-Java
        // (z. B. Java 8) wuerde mit "UnsupportedClassVersionError" scheitern – daher
        // die Version pruefen und bei Bedarf eine passende portable JRE mitliefern.
        string java = "java";
        int sysMajor = JavaMajor("java");
        if (ensureJre && sysMajor < 11)
        {
            log(sysMajor > 0
                ? $"Gefundenes System-Java {sysMajor} ist zu alt (benoetigt 11+). Lade portable OpenJDK 17 …"
                : "Kein passendes Java gefunden. Lade portable Java-Laufzeit (OpenJDK / Temurin JRE 17) …");
            java = await DownloadJreAsync(http, Path.Combine(targetDir, "jre"), log, ct);
            log("Java bereit: " + java);
        }
        else
        {
            log($"Passendes System-Java gefunden (Version {sysMajor}) – kein Download noetig.");
        }

        log("Ermittle neuesten KoSIT-Validator …");
        string jar = await DownloadLatestAssetAsync(http, "itplr-kosit/validator",
            n => n.EndsWith("-standalone.jar", StringComparison.OrdinalIgnoreCase),
            Path.Combine(targetDir, "validator"), log, ct);
        log("Validator: " + jar);

        log("Lade XRechnung-Validator-Konfiguration …");
        string cfgZip = await DownloadLatestAssetAsync(http, "itplr-kosit/validator-configuration-xrechnung",
            n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                 && n.Contains("xrechnung", StringComparison.OrdinalIgnoreCase)
                 && !n.Contains("source", StringComparison.OrdinalIgnoreCase),
            Path.Combine(targetDir, "_dl"), log, ct);

        string cfgDir = Path.Combine(targetDir, "xrechnung");
        if (Directory.Exists(cfgDir)) Directory.Delete(cfgDir, recursive: true);
        Directory.CreateDirectory(cfgDir);
        log("Entpacke Konfiguration …");
        ZipFile.ExtractToDirectory(cfgZip, cfgDir, overwriteFiles: true);

        string scenarios = FindFile(cfgDir, "scenarios.xml")
            ?? throw new FileNotFoundException("scenarios.xml in der Konfiguration nicht gefunden.");
        string repo = Path.GetDirectoryName(scenarios)!;
        log("Konfiguration bereit: " + scenarios);

        return new SetupResult(java, jar, scenarios, repo);
    }

    /// <summary>
    /// Richtet den Validator aus einer lokalen Quelle ein (fuer Umgebungen ohne Internet):
    /// entweder einer ZIP-Datei oder einem Ordner, der die validationtool-Jar, die
    /// XRechnung-Konfiguration (scenarios.xml) und optional eine Java-Laufzeit (java.exe) enthaelt.
    /// Eine ZIP wird nach <paramref name="targetDir"/> entpackt; ein Ordner wird direkt verwendet.
    /// </summary>
    public static SetupResult SetupFromLocal(string source, string targetDir, Action<string> log)
    {
        if (string.IsNullOrWhiteSpace(source))
            throw new ArgumentException("Keine Quelle angegeben.", nameof(source));

        string root;
        if (Directory.Exists(source))
        {
            log("Lokale Quelle (Ordner): " + source);
            root = source;
        }
        else if (File.Exists(source) && source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            root = Path.Combine(targetDir, "local");
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            Directory.CreateDirectory(root);
            log("Entpacke lokale ZIP …");
            ZipFile.ExtractToDirectory(source, root, overwriteFiles: true);
        }
        else
        {
            throw new FileNotFoundException("Quelle ist weder ein Ordner noch eine ZIP-Datei: " + source);
        }

        string? jar =
            FindFirst(root, f => f.EndsWith("-standalone.jar", StringComparison.OrdinalIgnoreCase))
            ?? FindFirst(root, f => f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)
                                    && Path.GetFileName(f).Contains("validationtool", StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException("Keine validationtool-*-standalone.jar in der Quelle gefunden.");
        log("Validator: " + jar);

        string scenarios = FindFile(root, "scenarios.xml")
            ?? throw new FileNotFoundException("scenarios.xml in der Quelle nicht gefunden.");
        string repo = Path.GetDirectoryName(scenarios)!;
        log("Konfiguration: " + scenarios);

        string java = FindFile(root, "java.exe") ?? "java";
        log(java == "java" ? "Kein Java in der Quelle – System-Java wird verwendet." : "Java: " + java);

        return new SetupResult(java, jar, scenarios, repo);
    }

    private static string? FindFirst(string root, Func<string, bool> match)
        => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).FirstOrDefault(match);

    private static async Task<string> DownloadJreAsync(HttpClient http, string dir, Action<string> log, CancellationToken ct)
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        Directory.CreateDirectory(dir);
        string zip = Path.Combine(dir, "jre.zip");
        await DownloadToFileAsync(http, TemurinJreUrl, zip, ct);
        log("Entpacke Java-Laufzeit …");
        ZipFile.ExtractToDirectory(zip, dir, overwriteFiles: true);
        File.Delete(zip);
        string? java = FindFile(dir, "java.exe");
        if (java is null) throw new FileNotFoundException("java.exe in der heruntergeladenen JRE nicht gefunden.");
        return java;
    }

    private static async Task<string> DownloadLatestAssetAsync(HttpClient http, string repo,
        Func<string, bool> assetMatch, string dir, Action<string> log, CancellationToken ct)
    {
        Directory.CreateDirectory(dir);
        string api = $"https://api.github.com/repos/{repo}/releases/latest";
        string json = await http.GetStringAsync(api, ct);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("assets", out var assets))
            throw new InvalidOperationException($"Keine Release-Assets fuer {repo} gefunden.");

        foreach (var a in assets.EnumerateArray())
        {
            string name = a.GetProperty("name").GetString() ?? "";
            if (!assetMatch(name)) continue;
            string url = a.GetProperty("browser_download_url").GetString()!;
            string dest = Path.Combine(dir, name);
            await DownloadToFileAsync(http, url, dest, ct);
            return dest;
        }
        throw new FileNotFoundException($"Passendes Asset in {repo} (latest) nicht gefunden.");
    }

    private static async Task DownloadToFileAsync(HttpClient http, string url, string dest, CancellationToken ct)
    {
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        await using var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None);
        await resp.Content.CopyToAsync(fs, ct);
    }

    /// <summary>
    /// Liefert die Major-Version des angegebenen Java (z. B. 8, 11, 17) oder -1, wenn
    /// kein Java gefunden bzw. die Version nicht erkannt wird. Beruecksichtigt die alte
    /// Schreibweise "1.8.0" (= Java 8) ebenso wie "17.0.9".
    /// </summary>
    private static int JavaMajor(string javaPath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = javaPath,
                Arguments = "-version",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            using var p = Process.Start(psi);
            if (p is null) return -1;
            // "java -version" schreibt die Versionszeile auf stderr.
            string text = p.StandardError.ReadToEnd() + "\n" + p.StandardOutput.ReadToEnd();
            p.WaitForExit(8000);

            var m = Regex.Match(text, "version \"(\\d+)(?:\\.(\\d+))?");
            if (!m.Success) return -1;
            int first = int.Parse(m.Groups[1].Value);
            if (first == 1 && m.Groups[2].Success) return int.Parse(m.Groups[2].Value); // 1.8 -> 8
            return first;
        }
        catch { return -1; }
    }

    private static string? FindFile(string root, string fileName)
        => Directory.EnumerateFiles(root, fileName, SearchOption.AllDirectories).FirstOrDefault();
}
