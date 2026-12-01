using System.Diagnostics;
using System.Xml.Linq;
using ERechnungCheck.Core.Config;

namespace ERechnungCheck.Core.Validation;

/// <summary>Ergebnis einer KoSIT-Validierung.</summary>
public sealed record ValidationResult(
    bool Ran, bool? Accepted, int Errors, int Warnings, string? ReportPath,
    IReadOnlyList<string> Messages, string? Error);

/// <summary>
/// Prueft eine XRechnung-/ZUGFeRD-XML mit dem offiziellen KoSIT-Validator (validationtool, Java).
/// Benoetigt eine installierte bzw. mitgelieferte Java-Laufzeit, die validationtool-*-standalone.jar
/// sowie die XRechnung-Validator-Konfiguration (scenarios.xml + Repository). Siehe "KoSIT herunterladen".
/// </summary>
public static class KositValidator
{
    public static bool IsConfigured(ValidationConfig v)
        => !string.IsNullOrWhiteSpace(v.ValidatorJar) && File.Exists(v.ValidatorJar)
           && !string.IsNullOrWhiteSpace(v.Scenarios) && File.Exists(v.Scenarios);

    /// <summary>Betriebsbereitschaft des Validators (Jar, Konfig, Java) fuer die Anzeige.</summary>
    public enum Readiness { NotConfigured, JavaMissing, Ready }

    public static Readiness CheckReadiness(ValidationConfig v, out string detail)
    {
        if (!IsConfigured(v))
        {
            detail = "Validator noch nicht eingerichtet – bitte \"KoSIT herunterladen\".";
            return Readiness.NotConfigured;
        }
        if (!JavaRuns(string.IsNullOrWhiteSpace(v.JavaPath) ? "java" : v.JavaPath))
        {
            detail = "Java nicht gefunden – bitte \"KoSIT herunterladen\" erneut ausfuehren.";
            return Readiness.JavaMissing;
        }
        detail = "Validator bereit.";
        return Readiness.Ready;
    }

    private static bool JavaRuns(string javaPath)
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
            if (p is null) return false;
            p.WaitForExit(8000);
            return p.HasExited && p.ExitCode == 0;
        }
        catch { return false; }
    }

    /// <summary>Prueft die uebergebene XML mit dem KoSIT-Validator und wertet den Bericht aus.</summary>
    public static ValidationResult Validate(string xmlPath, ValidationConfig v, string? outputDir = null)
    {
        if (!IsConfigured(v))
            return new ValidationResult(false, null, 0, 0, null, Array.Empty<string>(),
                "KoSIT-Validator nicht eingerichtet (bitte \"KoSIT herunterladen\").");

        outputDir ??= Path.GetDirectoryName(Path.GetFullPath(xmlPath))!;
        Directory.CreateDirectory(outputDir);

        var psi = new ProcessStartInfo
        {
            FileName = string.IsNullOrWhiteSpace(v.JavaPath) ? "java" : v.JavaPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-jar");
        psi.ArgumentList.Add(v.ValidatorJar!);
        psi.ArgumentList.Add("-s");
        psi.ArgumentList.Add(v.Scenarios!);
        if (!string.IsNullOrWhiteSpace(v.Repository))
        {
            psi.ArgumentList.Add("-r");
            psi.ArgumentList.Add(v.Repository!);
        }
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add(outputDir);
        psi.ArgumentList.Add(xmlPath);

        string stdout, stderr;
        try
        {
            using var p = Process.Start(psi)!;
            stdout = p.StandardOutput.ReadToEnd();
            stderr = p.StandardError.ReadToEnd();
            if (!p.WaitForExit(120_000))
            {
                try { p.Kill(true); } catch { /* ignore */ }
                return new ValidationResult(false, null, 0, 0, null, Array.Empty<string>(),
                    "Zeitueberschreitung bei der Validierung.");
            }
        }
        catch (Exception ex)
        {
            return new ValidationResult(false, null, 0, 0, null, Array.Empty<string>(),
                "Java/Validator konnte nicht gestartet werden: " + ex.Message +
                " (Ist Java vorhanden und der Validator eingerichtet?)");
        }

        string? report = FindReport(outputDir, xmlPath);
        if (report is null)
            return new ValidationResult(true, null, 0, 0, null,
                SplitLines(stdout + "\n" + stderr).Take(20).ToList(), "Kein Validierungsbericht gefunden.");

        return ParseReport(report);
    }

    private static string? FindReport(string dir, string xmlPath)
    {
        string baseName = Path.GetFileNameWithoutExtension(xmlPath);
        return Directory.EnumerateFiles(dir, "*.xml")
            .Where(f => Path.GetFileName(f).Contains("report", StringComparison.OrdinalIgnoreCase)
                        && Path.GetFileName(f).Contains(baseName, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault()
            ?? Directory.EnumerateFiles(dir, "*report*.xml")
               .OrderByDescending(File.GetLastWriteTimeUtc)
               .FirstOrDefault();
    }

    private static ValidationResult ParseReport(string reportPath)
    {
        XDocument doc;
        try { doc = XDocument.Load(reportPath); }
        catch (Exception ex)
        {
            return new ValidationResult(true, null, 0, 0, reportPath, Array.Empty<string>(),
                "Bericht nicht lesbar: " + ex.Message);
        }

        bool Loc(XElement e, string n) => e.Name.LocalName.Equals(n, StringComparison.OrdinalIgnoreCase);

        bool hasAccept = doc.Descendants().Any(e => Loc(e, "accept"));
        bool hasReject = doc.Descendants().Any(e => Loc(e, "reject"));
        bool? accepted = hasReject ? false : hasAccept ? true : null;

        var failed = doc.Descendants().Where(e => Loc(e, "failed-assert")).ToList();
        int warnings = 0;
        var msgs = new List<string>();
        foreach (var f in failed)
        {
            string txt = f.Descendants().FirstOrDefault(c => Loc(c, "text"))?.Value.Trim() ?? f.Value.Trim();
            string id = (string?)f.Attribute("id") ?? "";
            string flag = ((string?)f.Attribute("flag") ?? (string?)f.Attribute("role") ?? "").ToLowerInvariant();
            bool isWarn = flag is "warning" or "warn" or "info";
            if (isWarn) warnings++;
            string prefix = isWarn ? "⚠ " : "✗ ";
            if (!string.IsNullOrWhiteSpace(txt))
                msgs.Add(prefix + (string.IsNullOrEmpty(id) ? "" : $"[{id}] ") + Collapse(txt));
        }
        if (msgs.Count == 0)
            foreach (var m in doc.Descendants().Where(e => Loc(e, "message")))
            {
                string lvl = (string?)m.Attribute("level") ?? "";
                if (lvl.Length == 0 || lvl.Equals("error", StringComparison.OrdinalIgnoreCase))
                {
                    string t = Collapse(m.Value.Trim());
                    if (t.Length > 0) msgs.Add("✗ " + t);
                }
            }

        int errors = failed.Count - warnings;
        return new ValidationResult(true, accepted, errors < 0 ? 0 : errors, warnings, reportPath,
            msgs.Take(100).ToList(), null);
    }

    private static string Collapse(string s)
        => string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static IEnumerable<string> SplitLines(string s)
        => s.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0);
}
