using ERechnungCheck.Core.Pdf;
using MimeKit;

namespace ERechnungCheck.Gui.Postfach;

/// <summary>Ein Rechnungs-Anhang einer Mail.</summary>
public sealed record InvoiceCandidate(string FilePath, string FileName, bool IsPdf, string? InvoiceXml);

/// <summary>
/// Findet Rechnungs-Anhaenge (PDF/XML) in einer Mail und ermittelt – wo vorhanden – das
/// eingebettete bzw. eigenstaendige E-Rechnungs-XML (ZUGFeRD/Factur-X/XRechnung) fuer die KoSIT-Pruefung.
/// </summary>
public sealed class InvoiceScanner
{
    public List<InvoiceCandidate> Scan(MimeMessage msg, string tempDir)
    {
        Directory.CreateDirectory(tempDir);
        var result = new List<InvoiceCandidate>();

        using var iter = new MimeIterator(msg);
        while (iter.MoveNext())
        {
            if (iter.Current is not MimePart part || part.Content is null) continue;

            string? name = part.FileName;
            string mime = part.ContentType?.MimeType ?? "";
            bool isPdf = (name?.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ?? false)
                         || mime.Equals("application/pdf", StringComparison.OrdinalIgnoreCase);
            bool isXml = (name?.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ?? false)
                         || mime.Equals("application/xml", StringComparison.OrdinalIgnoreCase)
                         || mime.Equals("text/xml", StringComparison.OrdinalIgnoreCase);
            if (!isPdf && !isXml) continue;

            string dest = UniquePath(tempDir, name ?? (isPdf ? "anhang.pdf" : "anhang.xml"));
            using (var fs = File.Create(dest)) part.Content.DecodeTo(fs);

            string? xml = null;
            if (isXml)
            {
                try { xml = File.ReadAllText(dest); } catch { }
                if (!EmbeddedXml.LooksLikeInvoice(xml)) xml = null;
            }
            else // PDF
            {
                var r = EmbeddedXml.Extract(dest);
                if (r.Found && EmbeddedXml.LooksLikeInvoice(r.Xml)) xml = r.Xml;
            }

            result.Add(new InvoiceCandidate(dest, Path.GetFileName(dest), isPdf, xml));
        }
        return result;
    }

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
