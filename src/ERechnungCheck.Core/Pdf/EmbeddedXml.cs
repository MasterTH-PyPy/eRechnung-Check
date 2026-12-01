using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace ERechnungCheck.Core.Pdf;

/// <summary>Ergebnis der XML-Extraktion aus einer PDF.</summary>
public sealed record EmbeddedXmlResult(bool Found, string? Xml, string? FileName, string? Note);

/// <summary>
/// Extrahiert das eingebettete E-Rechnungs-XML (ZUGFeRD / Factur-X / Order-X / XRechnung-CII)
/// direkt aus den PDF-Bytes. Bewusst ohne PDF-Bibliothek, damit stets das <em>unveraenderte</em>
/// Original-XML geprueft wird – nicht ein neu serialisiertes.
///
/// Hintergrund: Eingebettete Dateien liegen in PDF/A-3 als eigenstaendige Stream-Objekte
/// (/Type /EmbeddedFile). Stream-Objekte duerfen laut PDF-Spezifikation nicht in
/// Objekt-Streams (/ObjStm) verschachtelt werden, stehen also immer direkt in der Datei.
/// Dadurch ist das Auffinden ueber eine Byte-Suche zuverlaessig moeglich.
/// </summary>
public static class EmbeddedXml
{
    // Gaengige Dateinamen der eingebetteten E-Rechnung – nur fuer die Anzeige.
    private static readonly string[] KnownNames =
    {
        "factur-x.xml", "zugferd-invoice.xml", "ZUGFeRD-invoice.xml",
        "xrechnung.xml", "order-x.xml", "cii.xml"
    };

    // Lokale Wurzelelemente gueltiger E-Rechnungen (EN 16931 / Vorlaeufer).
    private static readonly string[] InvoiceRoots =
    {
        "CrossIndustryInvoice",            // CII (ZUGFeRD 2.x / Factur-X / XRechnung-CII)
        "CrossIndustryDocument",           // ZUGFeRD 1.0
        "Invoice",                         // UBL Invoice
        "CreditNote",                      // UBL CreditNote
        "SCRDMCCBDACIOMessageStructure"    // Order-X
    };

    private static readonly Regex StreamStart =
        new(@"(?<!end)stream(\r\n|\r|\n)", RegexOptions.Compiled);

    public static EmbeddedXmlResult Extract(string pdfPath)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(pdfPath); }
        catch (Exception ex) { return new EmbeddedXmlResult(false, null, null, "PDF nicht lesbar: " + ex.Message); }

        // Latin1 bildet jedes Byte 1:1 auf ein Zeichen ab -> Zeichen-Indizes == Byte-Indizes.
        string s = Encoding.Latin1.GetString(bytes);

        var candidates = new List<(string name, string xml)>();
        int from = 0;
        while (true)
        {
            int ef = s.IndexOf("/EmbeddedFile", from, StringComparison.Ordinal);
            if (ef < 0) break;
            from = ef + "/EmbeddedFile".Length;

            var m = StreamStart.Match(s, ef);
            if (!m.Success) continue;

            string dictPart = s.Substring(ef, m.Index - ef);
            bool flate = dictPart.Contains("/FlateDecode", StringComparison.Ordinal);

            int contentStart = m.Index + m.Length;
            int end = s.IndexOf("endstream", contentStart, StringComparison.Ordinal);
            if (end < 0) continue;

            // EOL unmittelbar vor "endstream" gehoert nicht zum Stream-Inhalt.
            int contentEnd = end;
            if (contentEnd > contentStart && s[contentEnd - 1] == '\n') contentEnd--;
            if (contentEnd > contentStart && s[contentEnd - 1] == '\r') contentEnd--;

            byte[] raw = new byte[contentEnd - contentStart];
            Array.Copy(bytes, contentStart, raw, 0, raw.Length);

            byte[] data;
            try { data = flate ? Inflate(raw) : raw; }
            catch { continue; }

            string xml = DecodeXml(data);
            if (!string.IsNullOrWhiteSpace(xml))
                candidates.Add((GuessName(dictPart), xml));
        }

        if (candidates.Count == 0)
            return new EmbeddedXmlResult(false, null, null,
                "Kein eingebettetes XML gefunden – reine PDF ohne ZUGFeRD/Factur-X.");

        // Bevorzugt den Kandidaten, der wie eine E-Rechnung aussieht.
        var invoice = candidates.FirstOrDefault(c => LooksLikeInvoice(c.xml));
        var chosen = invoice.xml is not null ? invoice : candidates[0];
        string? name = chosen.name ?? KnownNames.FirstOrDefault(n => s.Contains(n, StringComparison.OrdinalIgnoreCase));

        string? note = LooksLikeInvoice(chosen.xml)
            ? null
            : "Eingebettetes XML gefunden, aber kein bekanntes Rechnungs-Wurzelelement erkannt.";
        return new EmbeddedXmlResult(true, chosen.xml, name, note);
    }

    /// <summary>Prueft, ob der XML-Text ein bekanntes E-Rechnungs-Wurzelelement enthaelt.</summary>
    public static bool LooksLikeInvoice(string? xml)
        => xml is not null && InvoiceRoots.Any(r => xml.Contains(r, StringComparison.Ordinal));

    private static byte[] Inflate(byte[] input)
    {
        // PDF-FlateDecode ist zlib (RFC 1950). Fallback auf rohes Deflate, falls der Header fehlt.
        try
        {
            using var inMs = new MemoryStream(input);
            using var z = new ZLibStream(inMs, CompressionMode.Decompress);
            using var outMs = new MemoryStream();
            z.CopyTo(outMs);
            return outMs.ToArray();
        }
        catch
        {
            int skip = input.Length >= 2 ? 2 : 0; // zlib-Header ueberspringen
            using var inMs = new MemoryStream(input, skip, input.Length - skip);
            using var d = new DeflateStream(inMs, CompressionMode.Decompress);
            using var outMs = new MemoryStream();
            d.CopyTo(outMs);
            return outMs.ToArray();
        }
    }

    private static string DecodeXml(byte[] data)
    {
        // BOM beruecksichtigen; E-Rechnungen sind praktisch immer UTF-8.
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            return Encoding.UTF8.GetString(data, 3, data.Length - 3);
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
            return Encoding.Unicode.GetString(data, 2, data.Length - 2);
        if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);
        return Encoding.UTF8.GetString(data);
    }

    private static string? GuessName(string dictPart)
        => KnownNames.FirstOrDefault(n => dictPart.Contains(n, StringComparison.OrdinalIgnoreCase));
}
