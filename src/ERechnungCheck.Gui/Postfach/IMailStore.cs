using MimeKit;

namespace ERechnungCheck.Gui.Postfach;

/// <summary>Referenz auf eine Nachricht im Posteingang (backend-spezifischer Zugriff + Metadaten).</summary>
public sealed class MailRef
{
    /// <summary>Backend-Handle: IMAP = UID, POP3 = Index, EWS = ItemId, Graph = Message-Id.</summary>
    public required string BackendId { get; init; }

    /// <summary>Stabiler Schluessel fuer die DB (RFC-Message-ID bzw. UIDL/UID als Ersatz).</summary>
    public required string DedupKey { get; init; }

    public string? Subject { get; init; }
    public string? FromAddress { get; init; }
    public string? FromName { get; init; }
    public DateTimeOffset? Date { get; init; }
}

/// <summary>Ausgehende Mail (Kunden-Benachrichtigung).</summary>
public sealed class OutgoingMail
{
    public required string ToAddress { get; init; }
    public string? ToName { get; init; }
    public required string Subject { get; init; }
    public required string BodyText { get; init; }
    public bool IsHtml { get; init; }
}

/// <summary>Lesezugriff auf ein Postfach, normalisiert auf MimeMessage.</summary>
public interface IMailStore : IDisposable
{
    void Connect(Action<string> log);

    /// <summary>Neue (noch nicht verarbeitete) Nachrichten des Posteingangs. <paramref name="alreadyProcessed"/>
    /// prueft anhand des DedupKey, ob eine Nachricht schon in der DB steht.</summary>
    IReadOnlyList<MailRef> ListInbox(Func<string, bool> alreadyProcessed, int max, Action<string> log);

    /// <summary>Volle Nachricht (MIME) laden.</summary>
    MimeMessage Fetch(MailRef r);

    /// <summary>Serverseitige Markierung setzen (sofern das Protokoll es erlaubt).
    /// <paramref name="valid"/>=false => rot markieren (Pruefung fehlgeschlagen).</summary>
    void MarkProcessed(MailRef r, bool valid, Action<string> log);

    /// <summary>Vorhandene Ordner des Postfachs (fuer die Ordnerauswahl). POP3: leer.</summary>
    IReadOnlyList<string> ListFolders(Action<string> log);

    /// <summary>Nachricht in den angegebenen Postfach-Ordner verschieben (wird bei Bedarf angelegt).
    /// POP3 unterstuetzt kein Verschieben.</summary>
    void MoveTo(MailRef r, string folderName, Action<string> log);
}

/// <summary>Versand ausgehender Mails (Kunden-Benachrichtigung).</summary>
public interface IMailSender
{
    void Send(OutgoingMail mail, Action<string> log);
}
