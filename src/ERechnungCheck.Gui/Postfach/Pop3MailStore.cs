using MailKit.Net.Pop3;
using MailKit.Security;
using MimeKit;

namespace ERechnungCheck.Gui.Postfach;

/// <summary>
/// POP3-Postfach (MailKit). POP3 kennt KEINE serverseitigen Flags – „verarbeitet/rot" wird
/// ausschliesslich in der DB gefuehrt. Dedup erfolgt ueber die stabile UIDL.
/// </summary>
public sealed class Pop3MailStore : IMailStore
{
    private readonly MailAccount _a;
    private Pop3Client? _client;

    public Pop3MailStore(MailAccount a) => _a = a;

    public void Connect(Action<string> log)
    {
        _client = new Pop3Client();
        log($"POP3 verbinde {_a.Host}:{_a.Port} …");
        _client.Connect(_a.Host, _a.Port,
            _a.UseSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable);
        _client.Authenticate(_a.LoginUser, _a.Password);
        log($"POP3 verbunden – {_client.Count} Nachrichten.");
    }

    public IReadOnlyList<MailRef> ListInbox(Func<string, bool> already, int max, Action<string> log)
    {
        var refs = new List<MailRef>();
        if (_client is null) return refs;

        int count = _client.Count;
        for (int i = count - 1; i >= 0 && refs.Count < max; i--)
        {
            string uidl;
            try { uidl = _client.GetMessageUid(i); }
            catch { uidl = "idx:" + i; }
            string dedup = "pop-uidl:" + uidl;
            if (already(dedup)) continue;

            string? subject = null, fromAddr = null, fromName = null;
            DateTimeOffset? date = null;
            try
            {
                var h = _client.GetMessageHeaders(i);
                subject = h[HeaderId.Subject];
                if (MailboxAddress.TryParse(h[HeaderId.From] ?? "", out var mb))
                {
                    fromAddr = mb.Address;
                    fromName = mb.Name;
                }
                if (MimeKit.Utils.DateUtils.TryParse(h[HeaderId.Date] ?? "", out var d)) date = d;
            }
            catch { /* Header optional */ }

            refs.Add(new MailRef
            {
                BackendId = i.ToString(),
                DedupKey = dedup,
                Subject = subject,
                FromAddress = fromAddr,
                FromName = fromName,
                Date = date
            });
        }
        log($"POP3: {refs.Count} neue Nachricht(en).");
        return refs;
    }

    public MimeMessage Fetch(MailRef r) => _client!.GetMessage(int.Parse(r.BackendId));

    public void MarkProcessed(MailRef r, bool valid, Action<string> log)
        => log("POP3: keine serverseitigen Flags – Status wird nur in der DB geführt.");

    public IReadOnlyList<string> ListFolders(Action<string> log) => Array.Empty<string>();

    public void MoveTo(MailRef r, string folderName, Action<string> log)
        => log("POP3: Verschieben nicht möglich (keine Ordner).");

    public void Dispose()
    {
        try { _client?.Disconnect(true); } catch { }
        _client?.Dispose();
    }
}
