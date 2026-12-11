using Microsoft.Exchange.WebServices.Data;
using MimeKit;

namespace ERechnungCheck.Gui.Postfach;

/// <summary>
/// Natives Exchange (On-Prem) ueber EWS. Markiert verarbeitete Mails per Kategorie,
/// fehlerhafte zusaetzlich mit rotem Follow-up-Flag. MIME wird direkt geladen,
/// damit die vorhandene Rechnungserkennung greift.
/// </summary>
public sealed class EwsMailStore : IMailStore
{
    private readonly MailAccount _a;
    private ExchangeService? _svc;

    public EwsMailStore(MailAccount a) => _a = a;

    public void Connect(Action<string> log)
    {
        _svc = new ExchangeService(ExchangeVersion.Exchange2013_SP1)
        {
            Credentials = string.IsNullOrWhiteSpace(_a.Domain)
                ? new WebCredentials(_a.Username, _a.Password)
                : new WebCredentials(_a.Username, _a.Password, _a.Domain)
        };
        if (!string.IsNullOrWhiteSpace(_a.EwsUrl))
        {
            _svc.Url = new Uri(_a.EwsUrl);
            log("EWS-URL: " + _a.EwsUrl);
        }
        else
        {
            string disco = string.IsNullOrWhiteSpace(_a.MailboxEmail) ? _a.Username : _a.MailboxEmail;
            log("EWS: Autodiscover (" + disco + ") …");
            _svc.AutodiscoverUrl(disco, u => u.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        }
        log("EWS verbunden.");
    }

    private FolderId ResolveInbox(Action<string> log)
    {
        if (string.IsNullOrWhiteSpace(_a.InboxFolder) ||
            _a.InboxFolder.Equals("INBOX", StringComparison.OrdinalIgnoreCase))
            return WellKnownFolderName.Inbox;

        try
        {
            var res = _svc!.FindFolders(WellKnownFolderName.Inbox,
                new SearchFilter.IsEqualTo(FolderSchema.DisplayName, _a.InboxFolder), new FolderView(10))
                .GetAwaiter().GetResult();
            if (res.Folders.Count > 0) return res.Folders[0].Id;
        }
        catch (Exception ex) { log("EWS: Ordnersuche fehlgeschlagen: " + ex.Message); }
        log("EWS: Ordner „" + _a.InboxFolder + "“ nicht gefunden – nutze Posteingang.");
        return WellKnownFolderName.Inbox;
    }

    public IReadOnlyList<MailRef> ListInbox(Func<string, bool> already, int max, Action<string> log)
    {
        var refs = new List<MailRef>();
        if (_svc is null) return refs;

        var view = new ItemView(max)
        {
            PropertySet = new PropertySet(BasePropertySet.IdOnly, ItemSchema.Subject,
                ItemSchema.DateTimeReceived, EmailMessageSchema.From, EmailMessageSchema.InternetMessageId)
        };
        view.OrderBy.Add(ItemSchema.DateTimeReceived, SortDirection.Descending);

        var find = _svc.FindItems(ResolveInbox(log), view).GetAwaiter().GetResult();
        foreach (var item in find)
        {
            item.TryGetProperty(EmailMessageSchema.InternetMessageId, out string? msgId);
            string dedup = !string.IsNullOrEmpty(msgId) ? msgId! : "ews:" + item.Id.UniqueId;
            if (already(dedup)) continue;

            item.TryGetProperty(EmailMessageSchema.From, out EmailAddress? from);
            refs.Add(new MailRef
            {
                BackendId = item.Id.UniqueId,
                DedupKey = dedup,
                Subject = item.Subject,
                FromAddress = from?.Address,
                FromName = from?.Name,
                Date = item.DateTimeReceived
            });
            if (refs.Count >= max) break;
        }
        log($"EWS: {refs.Count} neue Nachricht(en).");
        return refs;
    }

    public MimeMessage Fetch(MailRef r)
    {
        var email = EmailMessage.Bind(_svc!, new ItemId(r.BackendId), new PropertySet(ItemSchema.MimeContent))
            .GetAwaiter().GetResult();
        return MimeMessage.Load(new MemoryStream(email.MimeContent.Content));
    }

    public void MarkProcessed(MailRef r, bool valid, Action<string> log)
    {
        try
        {
            var item = Item.Bind(_svc!, new ItemId(r.BackendId),
                new PropertySet(BasePropertySet.IdOnly, ItemSchema.Categories))
                .GetAwaiter().GetResult();
            item.Categories.Add(valid ? _a.ProcessedKeyword : _a.InvalidKeyword);
            if (!valid) item.Flag = new Flag { FlagStatus = ItemFlagStatus.Flagged };
            item.Update(ConflictResolutionMode.AutoResolve).GetAwaiter().GetResult();
        }
        catch (Exception ex) { log("EWS-Markierung nicht gesetzt: " + ex.Message); }
    }

    public IReadOnlyList<string> ListFolders(Action<string> log)
    {
        var names = new List<string>();
        if (_svc is null) return names;
        try
        {
            var view = new FolderView(1000)
            {
                Traversal = FolderTraversal.Deep,
                PropertySet = new PropertySet(BasePropertySet.IdOnly, FolderSchema.DisplayName, FolderSchema.ParentFolderId)
            };
            var res = _svc.FindFolders(WellKnownFolderName.MsgFolderRoot, view).GetAwaiter().GetResult();

            var root = Folder.Bind(_svc, WellKnownFolderName.MsgFolderRoot, new PropertySet(BasePropertySet.IdOnly))
                .GetAwaiter().GetResult();
            string rootId = root.Id.UniqueId;

            var map = new Dictionary<string, (string name, string? parent)>();
            foreach (var f in res.Folders)
                map[f.Id.UniqueId] = (f.DisplayName, f.ParentFolderId?.UniqueId);

            foreach (var id in map.Keys) names.Add(BuildPath(id, map, rootId));
            names.Sort(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) { log("EWS-Ordnerliste: " + ex.Message); }
        return names;
    }

    private static string BuildPath(string id, Dictionary<string, (string name, string? parent)> map, string rootId)
    {
        var parts = new List<string>();
        string? cur = id;
        int guard = 0;
        while (cur is not null && cur != rootId && map.TryGetValue(cur, out var v) && guard++ < 64)
        {
            parts.Add(v.name);
            cur = v.parent;
        }
        parts.Reverse();
        return string.Join("/", parts);
    }

    public void MoveTo(MailRef r, string folderName, Action<string> log)
    {
        try
        {
            var folderId = ResolveOrCreateFolder(folderName);
            var item = Item.Bind(_svc!, new ItemId(r.BackendId), new PropertySet(BasePropertySet.IdOnly))
                .GetAwaiter().GetResult();
            item.Move(folderId).GetAwaiter().GetResult();
        }
        catch (Exception ex) { log("EWS-Verschieben fehlgeschlagen: " + ex.Message); }
    }

    private FolderId ResolveOrCreateFolder(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        FolderId parent = WellKnownFolderName.MsgFolderRoot;
        foreach (var seg in segments)
        {
            var res = _svc!.FindFolders(parent,
                new SearchFilter.IsEqualTo(FolderSchema.DisplayName, seg),
                new FolderView(10)).GetAwaiter().GetResult();
            if (res.Folders.Count > 0) { parent = res.Folders[0].Id; continue; }

            var folder = new Folder(_svc) { DisplayName = seg };
            folder.Save(parent).GetAwaiter().GetResult();
            parent = folder.Id;
        }
        return parent;
    }

    public void Dispose() => _svc = null;
}
