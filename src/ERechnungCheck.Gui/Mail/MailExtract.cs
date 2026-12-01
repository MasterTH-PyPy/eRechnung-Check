using MimeKit;
using MsgReader.Outlook;

namespace ERechnungCheck.Gui.Mail;

/// <summary>
/// Extrahiert die pruefbaren Rechnungs-Anhaenge (PDF / XML) aus einer E-Mail-Datei.
/// Unterstuetzt EML (MIME, via MimeKit) und Outlook-MSG (via MsgReader).
/// </summary>
internal static class MailExtract
{
    private static bool IsInvoiceName(string? name)
        => name is not null &&
           (name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));

    private static bool IsInvoiceMime(string mime) =>
        mime.Equals("application/pdf", StringComparison.OrdinalIgnoreCase) ||
        mime.Equals("application/xml", StringComparison.OrdinalIgnoreCase) ||
        mime.Equals("text/xml", StringComparison.OrdinalIgnoreCase);

    /// <summary>Speichert alle PDF/XML-Anhaenge nach <paramref name="tempDir"/> und liefert deren Pfade.</summary>
    public static List<string> ExtractAttachments(string mailPath, string tempDir)
    {
        Directory.CreateDirectory(tempDir);
        string ext = Path.GetExtension(mailPath).ToLowerInvariant();
        return ext == ".msg" ? FromMsg(mailPath, tempDir) : FromEml(mailPath, tempDir);
    }

    private static List<string> FromEml(string path, string tempDir)
    {
        var result = new List<string>();
        var message = MimeMessage.Load(path);
        foreach (var part in message.BodyParts.OfType<MimePart>())
        {
            string? name = part.FileName;
            string mime = part.ContentType?.MimeType ?? "";
            if (!IsInvoiceName(name) && !IsInvoiceMime(mime)) continue;

            string dest = UniquePath(tempDir, name ?? ("anhang" + GuessExt(mime)));
            using var fs = File.Create(dest);
            part.Content.DecodeTo(fs);
            result.Add(dest);
        }
        return result;
    }

    private static List<string> FromMsg(string path, string tempDir)
    {
        var result = new List<string>();
        using var msg = new Storage.Message(path);
        foreach (var obj in msg.Attachments)
        {
            if (obj is Storage.Attachment a && a.Data is { Length: > 0 })
            {
                string? name = a.FileName;
                if (!IsInvoiceName(name)) continue;
                string dest = UniquePath(tempDir, name ?? "anhang.bin");
                File.WriteAllBytes(dest, a.Data);
                result.Add(dest);
            }
            // Eingebettete Mails (Storage.Message) werden hier bewusst uebersprungen.
        }
        return result;
    }

    private static string GuessExt(string mime)
        => mime.Contains("pdf", StringComparison.OrdinalIgnoreCase) ? ".pdf" : ".xml";

    private static string UniquePath(string dir, string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        string dest = Path.Combine(dir, name);
        int i = 1;
        while (File.Exists(dest))
        {
            string stem = Path.GetFileNameWithoutExtension(name);
            string ext = Path.GetExtension(name);
            dest = Path.Combine(dir, $"{stem}_{i++}{ext}");
        }
        return dest;
    }
}
