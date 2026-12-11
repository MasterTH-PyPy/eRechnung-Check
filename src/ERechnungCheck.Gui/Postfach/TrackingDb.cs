using ERechnungCheck.Core.Config;
using Microsoft.Data.Sqlite;

namespace ERechnungCheck.Gui.Postfach;

public enum MailStatus
{
    New,          // erkannt, noch nicht verarbeitet
    Valid,        // KoSIT ok, abgelegt
    Invalid,      // KoSIT fehlgeschlagen -> rot, manuelle Bearbeitung
    NoEInvoice,   // keine ZUGFeRD/XRechnung -> Kunde benachrichtigen
    Notified,     // Kunde wurde informiert
    Manual,       // manuell erledigt / Fehler bei der Verarbeitung
    NotInvoice    // keine Rechnung erkannt (nur zur Dedup, damit nicht erneut verarbeitet)
}

public sealed record ProcessedMail(
    string MessageId, string Account, string? Subject, string? From, string? Received,
    MailStatus Status, string? InvoiceNo, string? FiledPath, string? ProcessedAt);

public sealed record CustomerInfo(
    string Email, string? Name, string? InformedAt, string? ResponseAt,
    bool AcceptsSimple, string? AcceptsUntil);

/// <summary>
/// SQLite-Tracking: protokolluebergreifende Wahrheitsquelle fuer „verarbeitet/Status" (Schluessel =
/// Message-ID) sowie Kunden-Benachrichtigung (informiert / Rueckmeldung / Einwilligung einfache Rechnung).
/// </summary>
public sealed class TrackingDb
{
    // Standardfrist, bis zu der der Empfang einfacher Rechnungen akzeptiert wird.
    // Gesetzlicher Default 01.01.2028; zur Laufzeit konfigurierbar (siehe Lieferanten-Tab).
    public static string DefaultAcceptsUntil { get; set; } = "2028-01-01";

    private readonly string _connStr;

    public TrackingDb(string? dbPath = null)
    {
        dbPath ??= AppPaths.File("tracking.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        _connStr = new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString();
        EnsureCreated();
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connStr);
        c.Open();
        return c;
    }

    private void EnsureCreated()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS processed_mails (
                message_id   TEXT PRIMARY KEY,
                account      TEXT,
                subject      TEXT,
                from_addr    TEXT,
                received     TEXT,
                status       TEXT,
                invoice_no   TEXT,
                filed_path   TEXT,
                processed_at TEXT
            );
            CREATE TABLE IF NOT EXISTS customers (
                email         TEXT PRIMARY KEY,
                name          TEXT,
                informed_at   TEXT,
                response_at   TEXT,
                accepts_simple INTEGER DEFAULT 0,
                accepts_until TEXT
            );
            CREATE TABLE IF NOT EXISTS notifications (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                customer_email TEXT,
                message_id    TEXT,
                sent_at       TEXT,
                template_name TEXT
            );
            """;
        cmd.ExecuteNonQuery();
    }

    // ------------------------------------------------------------- processed_mails

    public bool IsProcessed(string messageId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM processed_mails WHERE message_id=$id";
        cmd.Parameters.AddWithValue("$id", messageId);
        return cmd.ExecuteScalar() is not null;
    }

    public void UpsertProcessed(ProcessedMail m)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO processed_mails (message_id, account, subject, from_addr, received, status, invoice_no, filed_path, processed_at)
            VALUES ($id,$acc,$sub,$from,$rec,$st,$inv,$path,$pa)
            ON CONFLICT(message_id) DO UPDATE SET
                account=$acc, subject=$sub, from_addr=$from, received=$rec,
                status=$st, invoice_no=$inv, filed_path=$path, processed_at=$pa;
            """;
        cmd.Parameters.AddWithValue("$id", m.MessageId);
        cmd.Parameters.AddWithValue("$acc", (object?)m.Account ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sub", (object?)m.Subject ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$from", (object?)m.From ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$rec", (object?)m.Received ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$st", m.Status.ToString());
        cmd.Parameters.AddWithValue("$inv", (object?)m.InvoiceNo ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$path", (object?)m.FiledPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pa", (object?)m.ProcessedAt ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public List<ProcessedMail> ListProcessed(MailStatus? status = null)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT message_id,account,subject,from_addr,received,status,invoice_no,filed_path,processed_at FROM processed_mails"
            + (status is null ? "" : " WHERE status=$st") + " ORDER BY processed_at DESC";
        if (status is not null) cmd.Parameters.AddWithValue("$st", status.Value.ToString());
        var list = new List<ProcessedMail>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new ProcessedMail(
                r.GetString(0), S(r, 1), S(r, 2), S(r, 3), S(r, 4),
                Enum.TryParse<MailStatus>(S(r, 5), out var ms) ? ms : MailStatus.New,
                S(r, 6), S(r, 7), S(r, 8)));
        return list;
    }

    // ------------------------------------------------------------- customers

    public CustomerInfo? GetCustomer(string email)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT email,name,informed_at,response_at,accepts_simple,accepts_until FROM customers WHERE email=$e";
        cmd.Parameters.AddWithValue("$e", email);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new CustomerInfo(r.GetString(0), S(r, 1), S(r, 2), S(r, 3), r.GetInt32(4) != 0, S(r, 5));
    }

    public void MarkInformed(string email, string? name)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO customers (email, name, informed_at, accepts_simple, accepts_until)
            VALUES ($e,$n,$now,0,$until)
            ON CONFLICT(email) DO UPDATE SET informed_at=$now, name=COALESCE($n, name);
            """;
        cmd.Parameters.AddWithValue("$e", email);
        cmd.Parameters.AddWithValue("$n", (object?)name ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$now", DateTime.Now.ToString("s"));
        cmd.Parameters.AddWithValue("$until", DefaultAcceptsUntil);
        cmd.ExecuteNonQuery();
    }

    public void MarkResponse(string email, bool acceptsSimple)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO customers (email, response_at, accepts_simple, accepts_until)
            VALUES ($e,$now,$acc,$until)
            ON CONFLICT(email) DO UPDATE SET response_at=$now, accepts_simple=$acc;
            """;
        cmd.Parameters.AddWithValue("$e", email);
        cmd.Parameters.AddWithValue("$now", DateTime.Now.ToString("s"));
        cmd.Parameters.AddWithValue("$acc", acceptsSimple ? 1 : 0);
        cmd.Parameters.AddWithValue("$until", DefaultAcceptsUntil);
        cmd.ExecuteNonQuery();
    }

    public List<CustomerInfo> ListCustomers()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT email,name,informed_at,response_at,accepts_simple,accepts_until FROM customers ORDER BY email";
        var list = new List<CustomerInfo>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new CustomerInfo(r.GetString(0), S(r, 1), S(r, 2), S(r, 3), r.GetInt32(4) != 0, S(r, 5)));
        return list;
    }

    public void AddNotification(string email, string messageId, string templateName)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO notifications (customer_email, message_id, sent_at, template_name) VALUES ($e,$m,$now,$t)";
        cmd.Parameters.AddWithValue("$e", email);
        cmd.Parameters.AddWithValue("$m", (object?)messageId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$now", DateTime.Now.ToString("s"));
        cmd.Parameters.AddWithValue("$t", templateName);
        cmd.ExecuteNonQuery();
    }

    private static string? S(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
