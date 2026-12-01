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

    /// <summary>Listet alle Teile/Anhaenge (Name + MIME/Groesse) – zur Diagnose, wenn nichts erkannt wird.</summary>
    public static List<string> DescribeParts(string mailPath)
    {
        var list = new List<string>();
        try
        {
            if (Path.GetExtension(mailPath).Equals(".msg", StringComparison.OrdinalIgnoreCase))
            {
                using var msg = new Storage.Message(mailPath);
                foreach (var o in msg.Attachments)
                    list.Add(o is Storage.Attachment a
                        ? $"{a.FileName ?? "(ohne Name)"} ({a.Data?.Length ?? 0} B)"
                        : "[eingebettete Mail]");
            }
            else
            {
                var message = MimeMessage.Load(mailPath);
                using var iter = new MimeIterator(message);
                while (iter.MoveNext())
                    if (iter.Current is MimePart p)
                        list.Add($"{p.FileName ?? "(ohne Name)"} [{p.ContentType?.MimeType}]");
            }
        }
        catch (Exception ex) { list.Add("Fehler beim Lesen: " + ex.Message); }
        return list;
    }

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

        // Alle Teile rekursiv durchlaufen (Attachments liegen oft NICHT in BodyParts).
        using var iter = new MimeIterator(message);
        while (iter.MoveNext())
        {
            if (iter.Current is not MimePart part || part.Content is null) continue;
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
