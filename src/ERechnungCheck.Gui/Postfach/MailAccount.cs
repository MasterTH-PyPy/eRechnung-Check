using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ERechnungCheck.Core.Config;

namespace ERechnungCheck.Gui.Postfach;

public enum MailProtocol
{
    Imap,
    Pop3,
    Exchange, // On-Prem / EWS
    Graph     // Microsoft 365 / Graph
}

/// <summary>
/// Postfach-Konfiguration (kundenspezifisch, Stadt Pfungstadt). Secrets werden per DPAPI
/// (Benutzerkontext) verschluesselt im Benutzerprofil abgelegt – nie im Klartext.
/// </summary>
public sealed class MailAccount
{
    public MailProtocol Protocol { get; set; } = MailProtocol.Imap;

    // IMAP/POP3
    public string Host { get; set; } = "";
    public int Port { get; set; } = 993;
    public bool UseSsl { get; set; } = true;

    /// <summary>Anmelde-Benutzername (kann sich von der E-Mail-Adresse unterscheiden, z. B. DOMAIN\user).</summary>
    public string Username { get; set; } = "";

    /// <summary>Windows-/NTLM-Domäne (EWS: eigenes Credential-Feld; IMAP/POP: wird als DOMÄNE\Benutzer verwendet).</summary>
    public string Domain { get; set; } = "";

    /// <summary>E-Mail-/Postfachadresse (fuer EWS-Autodiscover und als Absender), falls abweichend vom Login.</summary>
    public string MailboxEmail { get; set; } = "";

    /// <summary>Posteingangs-Ordner (IMAP/EWS/Graph). Leer = Standard-Inbox.</summary>
    public string InboxFolder { get; set; } = "INBOX";

    // SMTP (Versand bei IMAP/POP3)
    public string SmtpHost { get; set; } = "";
    public int SmtpPort { get; set; } = 587;
    public bool SmtpStartTls { get; set; } = true;

    /// <summary>Absenderadresse fuer ausgehende Mails.</summary>
    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "";

    // Exchange (EWS)
    /// <summary>EWS-Endpunkt, z. B. https://mail.firma.de/EWS/Exchange.asmx. Leer = Autodiscover ueber Username.</summary>
    public string EwsUrl { get; set; } = "";

    // Graph (M365)
    public string TenantId { get; set; } = "";
    public string ClientId { get; set; } = "";
    /// <summary>UPN/Adresse des zu lesenden Postfachs (Application-Permission).</summary>
    public string Mailbox { get; set; } = "";

    // Markierungen
    public string ProcessedKeyword { get; set; } = "Verarbeitet";
    public string InvalidKeyword { get; set; } = "Pruefung-Fehler";

    /// <summary>Zielordner im Postfach fuer erledigte Mails (KoSIT ok + abgelegt). Leer = nicht verschieben.
    /// Von POP3 nicht unterstuetzt.</summary>
    public string MovedFolder { get; set; } = "";

    // --- verschluesselte Secrets (DPAPI, base64) ---
    public string? PasswordEnc { get; set; }
    public string? ClientSecretEnc { get; set; }

    /// <summary>Login-Name fuer IMAP/POP: bei gesetzter Domäne als DOMÄNE\Benutzer (sofern nicht schon \ oder @ enthalten).</summary>
    [JsonIgnore]
    public string LoginUser =>
        (!string.IsNullOrWhiteSpace(Domain) && !Username.Contains('\\') && !Username.Contains('@'))
            ? $"{Domain}\\{Username}" : Username;

    [JsonIgnore] public string Password { get => Unprotect(PasswordEnc); set => PasswordEnc = Protect(value); }
    [JsonIgnore] public string ClientSecret { get => Unprotect(ClientSecretEnc); set => ClientSecretEnc = Protect(value); }

    // ------------------------------------------------------------------ Persistenz

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string DefaultPath => Path.Combine(CheckConfig.AppDir, "mailaccount.json");

    public static MailAccount Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<MailAccount>(File.ReadAllText(path), JsonOpts) ?? new MailAccount();
        }
        catch { /* beschaedigt -> Standard */ }
        return new MailAccount();
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(this, JsonOpts));
    }

    // ------------------------------------------------------------------ DPAPI

    private static string? Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return null;
        try
        {
            byte[] enc = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(enc);
        }
        catch { return null; }
    }

    private static string Unprotect(string? enc)
    {
        if (string.IsNullOrEmpty(enc)) return "";
        try
        {
            byte[] dec = ProtectedData.Unprotect(Convert.FromBase64String(enc), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(dec);
        }
        catch { return ""; }
    }
}
