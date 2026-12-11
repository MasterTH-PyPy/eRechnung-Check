using MailKit;
using MailKit.Net.Imap;
using MailKit.Security;
using MimeKit;

namespace ERechnungCheck.Gui.Postfach;

/// <summary>IMAP-Postfach (MailKit). Markiert verarbeitete Mails per Keyword, fehlerhafte zusaetzlich mit \Flagged (rot).</summary>
public sealed class ImapMailStore : IMailStore
{
    private readonly MailAccount _a;
    private ImapClient? _client;
    private IMailFolder? _inbox;

    public ImapMailStore(MailAccount a) => _a = a;

    public void Connect(Action<string> log)
    {
        _client = new ImapClient();
        log($"IMAP verbinde {_a.Host}:{_a.Port} …");
        _client.Connect(_a.Host, _a.Port,
            _a.UseSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable);
        _client.Authenticate(_a.Username, _a.Password);

        _inbox = string.IsNullOrWhiteSpace(_a.InboxFolder) ||
                 _a.InboxFolder.Equals("INBOX", StringComparison.OrdinalIgnoreCase)
            ? _client.Inbox
            : _client.GetFolder(_a.InboxFolder);
        _inbox.Open(FolderAccess.ReadWrite);
        log($"IMAP verbunden – {_inbox.Count} Nachrichten im Ordner „{_inbox.Name}“.");
    }

    public IReadOnlyList<MailRef> ListInbox(Func<string, bool> already, int max, Action<string> log)
    {
        var refs = new List<MailRef>();
        if (_inbox is null) return refs;

        var items = _inbox.Fetch(0, -1, MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope);
        foreach (var it in items.OrderByDescending(i => i.UniqueId.Id))
        {
            string dedup = !string.IsNullOrEmpty(it.Envelope?.MessageId)
                ? it.Envelope!.MessageId!
                : "imap-uid:" + it.UniqueId.Id;
            if (already(dedup)) continue;

            var from = it.Envelope?.From?.Mailboxes?.FirstOrDefault();
            refs.Add(new MailRef
            {
                BackendId = it.UniqueId.Id.ToString(),
                DedupKey = dedup,
                Subject = it.Envelope?.Subject,
                FromAddress = from?.Address,
                FromName = from?.Name,
                Date = it.Envelope?.Date
            });
            if (refs.Count >= max) break;
        }
        log($"IMAP: {refs.Count} neue Nachricht(en).");
        return refs;
    }

    public MimeMessage Fetch(MailRef r) => _inbox!.GetMessage(new UniqueId(uint.Parse(r.BackendId)));

    public void MarkProcessed(MailRef r, bool valid, Action<string> log)
    {
        try
        {
            var uid = new UniqueId(uint.Parse(r.BackendId));
            var keywords = new HashSet<string> { valid ? _a.ProcessedKeyword : _a.InvalidKeyword };
            _inbox!.AddFlags(uid, valid ? MessageFlags.None : MessageFlags.Flagged, keywords, silent: true);
        }
        catch (Exception ex) { log("IMAP-Markierung nicht gesetzt: " + ex.Message); }
    }

    public void Dispose()
    {
        try { _inbox?.Close(false); } catch { }
        try { _client?.Disconnect(true); } catch { }
        _client?.Dispose();
    }
}
