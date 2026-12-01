using System.IO.Compression;
using System.Text.Json;

namespace ERechnungCheck.Core.Validation;

/// <summary>
/// Laedt und entpackt die Bestandteile fuer die KoSIT-Validierung auf dem Zielrechner:
/// eine portable Temurin-JRE (OpenJDK, nur falls kein Java vorhanden), die aktuelle
/// validationtool-Jar sowie die XRechnung-Validator-Konfiguration. Alles zur Laufzeit –
/// es muss kein Binary im Repository liegen.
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

        string java = "java";
        if (ensureJre && !JavaWorks("java"))
        {
            log("Lade portable Java-Laufzeit (OpenJDK / Temurin JRE 17) …");
            java = await DownloadJreAsync(http, Path.Combine(targetDir, "jre"), log, ct);
            log("Java bereit: " + java);
        }
        else
        {
            log("Java ist bereits vorhanden – kein Download noetig.");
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

    private static bool JavaWorks(string javaPath)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = javaPath,
                Arguments = "-version",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            using var p = System.Diagnostics.Process.Start(psi);
            if (p is null) return false;
            p.WaitForExit(8000);
            return p.HasExited && p.ExitCode == 0;
        }
        catch { return false; }
    }

    private static string? FindFile(string root, string fileName)
        => Directory.EnumerateFiles(root, fileName, SearchOption.AllDirectories).FirstOrDefault();
}
