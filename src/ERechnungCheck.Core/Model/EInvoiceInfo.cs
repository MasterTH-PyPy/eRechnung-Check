using System.Xml.Linq;

namespace ERechnungCheck.Core.Model;

/// <summary>Kurzinfos zur E-Rechnung fuer die Anzeige (keine Validierung).</summary>
public sealed record EInvoiceInfo(
    string Syntax,          // CII / UBL / unbekannt
    string? Profile,        // Lesbarer Profilname (z. B. "XRechnung 3.0")
    string? ProfileId,      // Vollstaendige CustomizationID / GuidelineSpecifiedDocumentContextParameter
    string? InvoiceNumber,  // BT-1
    string? Currency)       // BT-5
{
    public static EInvoiceInfo? Inspect(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;
        XDocument doc;
        try { doc = XDocument.Parse(xml, LoadOptions.PreserveWhitespace); }
        catch { return null; }

        var root = doc.Root;
        if (root is null) return null;
        string rootName = root.Name.LocalName;

        IEnumerable<XElement> ByLocal(string n) =>
            doc.Descendants().Where(e => e.Name.LocalName.Equals(n, StringComparison.Ordinal));

        string? profileId = null;
        string? invoiceNo = null;
        string? currency = null;
        string syntax;

        if (rootName is "CrossIndustryInvoice" or "CrossIndustryDocument")
        {
            syntax = "CII";
            // Profil: ...ExchangedDocumentContext/GuidelineSpecifiedDocumentContextParameter/ID
            profileId = ByLocal("GuidelineSpecifiedDocumentContextParameter")
                .Elements().FirstOrDefault(e => e.Name.LocalName == "ID")?.Value.Trim();
            // Rechnungsnummer: ExchangedDocument/ID
            invoiceNo = ByLocal("ExchangedDocument")
                .Elements().FirstOrDefault(e => e.Name.LocalName == "ID")?.Value.Trim();
            currency = ByLocal("InvoiceCurrencyCode").FirstOrDefault()?.Value.Trim();
        }
        else if (rootName is "Invoice" or "CreditNote")
        {
            syntax = "UBL";
            profileId = ByLocal("CustomizationID").FirstOrDefault()?.Value.Trim();
            // Erstes direktes cbc:ID-Kind der Wurzel ist die Rechnungsnummer.
            invoiceNo = root.Elements().FirstOrDefault(e => e.Name.LocalName == "ID")?.Value.Trim();
            currency = ByLocal("DocumentCurrencyCode").FirstOrDefault()?.Value.Trim();
        }
        else
        {
            syntax = "unbekannt";
        }

        return new EInvoiceInfo(syntax, ProfileLabel(profileId), profileId,
            string.IsNullOrWhiteSpace(invoiceNo) ? null : invoiceNo,
            string.IsNullOrWhiteSpace(currency) ? null : currency);
    }

    private static string? ProfileLabel(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        string low = id.ToLowerInvariant();
        if (low.Contains("xrechnung_3")) return "XRechnung 3.x";
        if (low.Contains("xrechnung_2")) return "XRechnung 2.x";
        if (low.Contains("xrechnung")) return "XRechnung";
        if (low.Contains("factur-x.eu") || low.Contains("facturx")) return "Factur-X / ZUGFeRD";
        if (low.Contains("zugferd")) return "ZUGFeRD";
        if (low.Contains("peppol")) return "Peppol BIS 3.0";
        if (low.Contains("en16931") || low.Contains("16931")) return "EN 16931 (Comfort/Basic)";
        return null;
    }
}
