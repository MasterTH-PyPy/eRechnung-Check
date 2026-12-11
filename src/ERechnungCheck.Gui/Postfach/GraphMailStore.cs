using System.Text;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using MimeKit;

namespace ERechnungCheck.Gui.Postfach;

/// <summary>
/// Microsoft 365 ueber Microsoft Graph (Application-Permissions). Token via Azure.Identity,
/// Zugriff ueber die stabile Graph-REST-API (statt des versionssensiblen SDK).
/// Benoetigte App-Rechte: Mail.ReadWrite, Mail.Send. MIME wird ueber $value geladen.
/// </summary>
public sealed class GraphMailStore : IMailStore
{
    private readonly MailAccount _a;
    private HttpClient? _http;

    public GraphMailStore(MailAccount a) => _a = a;

    public void Connect(Action<string> log)
    {
        var cred = new ClientSecretCredential(_a.TenantId, _a.ClientId, _a.ClientSecret);
        var token = cred.GetToken(new TokenRequestContext(new[] { "https://graph.microsoft.com/.default" }));
        _http = new HttpClient { BaseAddress = new Uri("https://graph.microsoft.com/v1.0/") };
        _http.DefaultRequestHeaders.Authorization = new("Bearer", token.Token);
        log("Graph: Token erhalten, Postfach " + _a.Mailbox + ".");
    }

    private string Mbx => Uri.EscapeDataString(_a.Mailbox);

    public IReadOnlyList<MailRef> ListInbox(Func<string, bool> already, int max, Action<string> log)
    {
        var refs = new List<MailRef>();
        if (_http is null) return refs;

        string folder = string.IsNullOrWhiteSpace(_a.InboxFolder) ||
                        _a.InboxFolder.Equals("INBOX", StringComparison.OrdinalIgnoreCase)
            ? "inbox" : Uri.EscapeDataString(_a.InboxFolder);
        string url = $"users/{Mbx}/mailFolders/{folder}/messages" +
                     $"?$top={max}&$select=id,subject,from,receivedDateTime,internetMessageId&$orderby=receivedDateTime desc";

        using var resp = _http.GetAsync(url).GetAwaiter().GetResult();
        string json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode)
        {
            log($"Graph-Fehler {(int)resp.StatusCode}: {json}");
            return refs;
        }

        using var doc = JsonDocument.Parse(json);
        foreach (var m in doc.RootElement.GetProperty("value").EnumerateArray())
        {
            string id = m.GetProperty("id").GetString()!;
            string? msgId = m.TryGetProperty("internetMessageId", out var im) ? im.GetString() : null;
            string dedup = !string.IsNullOrEmpty(msgId) ? msgId! : "graph:" + id;
            if (already(dedup)) continue;

            string? subject = m.TryGetProperty("subject", out var s) ? s.GetString() : null;
            string? fromAddr = null, fromName = null;
            if (m.TryGetProperty("from", out var fr) && fr.ValueKind == JsonValueKind.Object &&
                fr.TryGetProperty("emailAddress", out var ea))
            {
                fromAddr = ea.TryGetProperty("address", out var a) ? a.GetString() : null;
                fromName = ea.TryGetProperty("name", out var n) ? n.GetString() : null;
            }
            DateTimeOffset? date = m.TryGetProperty("receivedDateTime", out var rd) &&
                                   rd.TryGetDateTimeOffset(out var dto) ? dto : null;

            refs.Add(new MailRef
            {
                BackendId = id,
                DedupKey = dedup,
                Subject = subject,
                FromAddress = fromAddr,
                FromName = fromName,
                Date = date
            });
            if (refs.Count >= max) break;
        }
        log($"Graph: {refs.Count} neue Nachricht(en).");
        return refs;
    }

    public MimeMessage Fetch(MailRef r)
    {
        string url = $"users/{Mbx}/messages/{Uri.EscapeDataString(r.BackendId)}/$value";
        using var resp = _http!.GetAsync(url).GetAwaiter().GetResult();
        resp.EnsureSuccessStatusCode();
        using var s = resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
        return MimeMessage.Load(s);
    }

    public void MarkProcessed(MailRef r, bool valid, Action<string> log)
    {
        try
        {
            string url = $"users/{Mbx}/messages/{Uri.EscapeDataString(r.BackendId)}";
            string cat = JsonSerializer.Serialize(valid ? _a.ProcessedKeyword : _a.InvalidKeyword);
            string body = valid
                ? $"{{\"categories\":[{cat}]}}"
                : $"{{\"categories\":[{cat}],\"flag\":{{\"flagStatus\":\"flagged\"}}}}";
            using var req = new HttpRequestMessage(HttpMethod.Patch, url)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            using var resp = _http!.SendAsync(req).GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode) log($"Graph-Markierung fehlgeschlagen: {(int)resp.StatusCode}");
        }
        catch (Exception ex) { log("Graph-Markierung nicht gesetzt: " + ex.Message); }
    }

    public IReadOnlyList<string> ListFolders(Action<string> log)
    {
        var names = new List<string>();
        if (_http is null) return names;
        try
        {
            using var resp = _http.GetAsync($"users/{Mbx}/mailFolders?$top=200&$select=id,displayName")
                .GetAwaiter().GetResult();
            string json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode) { log($"Graph-Ordnerliste {(int)resp.StatusCode}"); return names; }
            using var doc = JsonDocument.Parse(json);
            foreach (var f in doc.RootElement.GetProperty("value").EnumerateArray())
                if (f.TryGetProperty("displayName", out var dn) && dn.GetString() is { } s) names.Add(s);
        }
        catch (Exception ex) { log("Graph-Ordnerliste: " + ex.Message); }
        return names;
    }

    public void MoveTo(MailRef r, string folderName, Action<string> log)
    {
        try
        {
            string? folderId = ResolveFolderId(folderName) ?? CreateFolder(folderName);
            if (folderId is null) { log("Graph: Zielordner konnte nicht ermittelt/angelegt werden."); return; }

            string body = $"{{\"destinationId\":{JsonSerializer.Serialize(folderId)}}}";
            using var resp = _http!.PostAsync($"users/{Mbx}/messages/{Uri.EscapeDataString(r.BackendId)}/move",
                new StringContent(body, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
            if (!resp.IsSuccessStatusCode) log($"Graph-Verschieben fehlgeschlagen: {(int)resp.StatusCode}");
        }
        catch (Exception ex) { log("Graph-Verschieben fehlgeschlagen: " + ex.Message); }
    }

    private string? ResolveFolderId(string name)
    {
        using var resp = _http!.GetAsync($"users/{Mbx}/mailFolders?$top=200&$select=id,displayName")
            .GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode) return null;
        string json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        using var doc = JsonDocument.Parse(json);
        foreach (var f in doc.RootElement.GetProperty("value").EnumerateArray())
            if (f.TryGetProperty("displayName", out var dn) &&
                string.Equals(dn.GetString(), name, StringComparison.OrdinalIgnoreCase))
                return f.GetProperty("id").GetString();
        return null;
    }

    private string? CreateFolder(string name)
    {
        string body = $"{{\"displayName\":{JsonSerializer.Serialize(name)}}}";
        using var resp = _http!.PostAsync($"users/{Mbx}/mailFolders",
            new StringContent(body, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode) return null;
        string json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("id", out var id) ? id.GetString() : null;
    }

    public void Dispose() => _http?.Dispose();
}
