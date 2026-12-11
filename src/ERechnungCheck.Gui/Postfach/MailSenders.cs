using System.Text;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using Microsoft.Exchange.WebServices.Data;

namespace ERechnungCheck.Gui.Postfach;

/// <summary>Versand ueber SMTP (fuer IMAP/POP3-Konten).</summary>
public sealed class SmtpMailSender : IMailSender
{
    private readonly MailAccount _a;
    public SmtpMailSender(MailAccount a) => _a = a;

    public void Send(OutgoingMail m, Action<string> log)
    {
        string from = !string.IsNullOrWhiteSpace(_a.FromAddress) ? _a.FromAddress
                    : !string.IsNullOrWhiteSpace(_a.MailboxEmail) ? _a.MailboxEmail : _a.Username;
        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress(string.IsNullOrWhiteSpace(_a.FromName) ? from : _a.FromName, from));
        msg.To.Add(new MailboxAddress(m.ToName ?? m.ToAddress, m.ToAddress));
        msg.Subject = m.Subject;

        var body = new BodyBuilder();
        if (m.IsHtml) body.HtmlBody = m.BodyText; else body.TextBody = m.BodyText;
        msg.Body = body.ToMessageBody();

        using var client = new SmtpClient();
        client.Connect(_a.SmtpHost, _a.SmtpPort,
            _a.SmtpStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.SslOnConnect);
        client.Authenticate(_a.LoginUser, _a.Password);
        client.Send(msg);
        client.Disconnect(true);
        log("SMTP: Mail gesendet an " + m.ToAddress);
    }
}

/// <summary>Versand ueber EWS (On-Prem-Exchange).</summary>
public sealed class EwsMailSender : IMailSender
{
    private readonly MailAccount _a;
    public EwsMailSender(MailAccount a) => _a = a;

    public void Send(OutgoingMail m, Action<string> log)
    {
        var svc = new ExchangeService(ExchangeVersion.Exchange2013_SP1)
        {
            Credentials = string.IsNullOrWhiteSpace(_a.Domain)
                ? new WebCredentials(_a.Username, _a.Password)
                : new WebCredentials(_a.Username, _a.Password, _a.Domain)
        };
        if (!string.IsNullOrWhiteSpace(_a.EwsUrl)) svc.Url = new Uri(_a.EwsUrl);
        else
        {
            string disco = string.IsNullOrWhiteSpace(_a.MailboxEmail) ? _a.Username : _a.MailboxEmail;
            svc.AutodiscoverUrl(disco, u => u.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        }

        var email = new EmailMessage(svc)
        {
            Subject = m.Subject,
            Body = new MessageBody(m.IsHtml ? BodyType.HTML : BodyType.Text, m.BodyText)
        };
        email.ToRecipients.Add(m.ToAddress);
        email.SendAndSaveCopy().GetAwaiter().GetResult();
        log("EWS: Mail gesendet an " + m.ToAddress);
    }
}

/// <summary>Versand ueber Microsoft Graph (M365, sendMail).</summary>
public sealed class GraphMailSender : IMailSender
{
    private readonly MailAccount _a;
    public GraphMailSender(MailAccount a) => _a = a;

    public void Send(OutgoingMail m, Action<string> log)
    {
        var cred = new ClientSecretCredential(_a.TenantId, _a.ClientId, _a.ClientSecret);
        var token = cred.GetToken(new TokenRequestContext(new[] { "https://graph.microsoft.com/.default" }));
        using var http = new HttpClient { BaseAddress = new Uri("https://graph.microsoft.com/v1.0/") };
        http.DefaultRequestHeaders.Authorization = new("Bearer", token.Token);

        var payload = new
        {
            message = new
            {
                subject = m.Subject,
                body = new { contentType = m.IsHtml ? "HTML" : "Text", content = m.BodyText },
                toRecipients = new[] { new { emailAddress = new { address = m.ToAddress, name = m.ToName ?? m.ToAddress } } }
            },
            saveToSentItems = true
        };
        string json = JsonSerializer.Serialize(payload);
        using var resp = http.PostAsync($"users/{Uri.EscapeDataString(_a.Mailbox)}/sendMail",
            new StringContent(json, Encoding.UTF8, "application/json")).GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode)
        {
            string e = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            throw new InvalidOperationException($"Graph sendMail {(int)resp.StatusCode}: {e}");
        }
        log("Graph: Mail gesendet an " + m.ToAddress);
    }
}

/// <summary>Erzeugt Lese-Store und Sender passend zum Protokoll des Kontos.</summary>
public static class MailBackendFactory
{
    public static IMailStore CreateStore(MailAccount a) => a.Protocol switch
    {
        MailProtocol.Imap => new ImapMailStore(a),
        MailProtocol.Pop3 => new Pop3MailStore(a),
        MailProtocol.Exchange => new EwsMailStore(a),
        MailProtocol.Graph => new GraphMailStore(a),
        _ => throw new NotSupportedException(a.Protocol.ToString())
    };

    public static IMailSender CreateSender(MailAccount a) => a.Protocol switch
    {
        MailProtocol.Imap or MailProtocol.Pop3 => new SmtpMailSender(a),
        MailProtocol.Exchange => new EwsMailSender(a),
        MailProtocol.Graph => new GraphMailSender(a),
        _ => throw new NotSupportedException(a.Protocol.ToString())
    };
}
