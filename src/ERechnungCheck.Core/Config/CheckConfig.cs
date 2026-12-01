using System.Text.Json;
using System.Text.Json.Serialization;

namespace ERechnungCheck.Core.Config;

/// <summary>Einstellungen fuer die Pruefung mit dem offiziellen KoSIT-Validator (Java).</summary>
public sealed class ValidationConfig
{
    /// <summary>Pfad zur Java-Laufzeit (java.exe). Standard: aus PATH bzw. aus dem Download.</summary>
    public string JavaPath { get; set; } = "java";

    /// <summary>Pfad zur validationtool-*-standalone.jar.</summary>
    public string? ValidatorJar { get; set; }

    /// <summary>Pfad zur scenarios.xml der XRechnung-Validator-Konfiguration.</summary>
    public string? Scenarios { get; set; }

    /// <summary>Optionales Repository-Verzeichnis der Validator-Konfiguration (-r).</summary>
    public string? Repository { get; set; }
}

/// <summary>Persistente Einstellungen des eRechnung-Checkers (im Benutzerprofil).</summary>
public sealed class CheckConfig
{
    public ValidationConfig Validation { get; set; } = new();

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>Basisverzeichnis fuer Konfiguration und heruntergeladene Werkzeuge.</summary>
    public static string AppDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ERechnungCheck");

    /// <summary>Standardpfad der config.json im Benutzerprofil.</summary>
    public static string DefaultPath => Path.Combine(AppDir, "config.json");

    public static CheckConfig Load(string? path = null)
    {
        path ??= DefaultPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new CheckConfig();
        try { return JsonSerializer.Deserialize<CheckConfig>(File.ReadAllText(path), JsonOpts) ?? new CheckConfig(); }
        catch { return new CheckConfig(); }
    }

    public void Save(string? path = null)
        => AtomicFile.WriteAllText(path ?? DefaultPath, JsonSerializer.Serialize(this, JsonOpts));
}
