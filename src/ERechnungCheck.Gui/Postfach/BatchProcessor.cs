using System.Text;
using ERechnungCheck.Core.Config;
using ERechnungCheck.Core.Model;
using ERechnungCheck.Core.Validation;

namespace ERechnungCheck.Gui.Postfach;

/// <summary>
/// Holt neue Mails aus dem Postfach, erkennt Rechnungen, prueft sie per KoSIT, legt valide ab,
/// markiert fehlerhafte rot und schreibt den Status in die DB. Mails ohne E-Rechnung werden
/// fuer die Kunden-Benachrichtigung vorgemerkt.
/// </summary>
public sealed class BatchProcessor
{
    private readonly MailAccount _a;
    private readonly TrackingDb _db;
    private readonly ValidationConfig _val;
    private readonly string _tempDir;

    public BatchProcessor(MailAccount a, TrackingDb db, ValidationConfig val, string tempDir)
    {
        _a = a; _db = db; _val = val; _tempDir = tempDir;
    }

    public sealed record BatchItem(MailRef Ref, MailStatus Status, string? InvoiceNo, string? FiledPath, string? Note);

    public List<BatchItem> Run(int max, string? batchTargetFolder, Action<string> log, Func<bool>? cancelled = null)
    {
        var results = new List<BatchItem>();
        using var store = MailBackendFactory.CreateStore(_a);
        store.Connect(log);

        var refs = store.ListInbox(_db.IsProcessed, max, log);
        int i = 0;
        foreach (var r in refs)
        {
            if (cancelled?.Invoke() == true) { log("Abgebrochen."); break; }
            i++;
            log($"[{i}/{refs.Count}] {Trunc(r.Subject)} – {r.FromAddress}");
            try
            {
                results.Add(ProcessOne(store, r, batchTargetFolder, log));
            }
            catch (Exception ex)
            {
                log("  ✗ Fehler: " + ex.Message);
                _db.UpsertProcessed(ToRecord(r, MailStatus.Manual, null, null));
                results.Add(new BatchItem(r, MailStatus.Manual, null, null, ex.Message));
            }
        }
        return results;
    }

    private BatchItem ProcessOne(IMailStore store, MailRef r, string? target, Action<string> log)
    {
        var msg = store.Fetch(r);
        string workDir = Path.Combine(_tempDir, "mail_" + Guid.NewGuid().ToString("N"));
        var candidates = new InvoiceScanner().Scan(msg, workDir);

        var einvoice = candidates.FirstOrDefault(c => c.InvoiceXml is not null);
        MailStatus status;
        string? invoiceNo = null, filed = null, note = null;

        if (einvoice is not null)
        {
            invoiceNo = EInvoiceInfo.Inspect(einvoice.InvoiceXml)?.InvoiceNumber;

            string xmlPath = Path.Combine(workDir, "invoice.xml");
            File.WriteAllText(xmlPath, einvoice.InvoiceXml!, new UTF8Encoding(false));
            string outDir = Path.Combine(workDir, "report");
            var vr = KositValidator.Validate(xmlPath, _val, outDir);

            bool valid = vr.Accepted == true;
            status = valid ? MailStatus.Valid : MailStatus.Invalid;
            note = vr.Ran ? $"{vr.Errors} Fehler, {vr.Warnings} Hinweise" : (vr.Error ?? "Prüfung nicht möglich");

            if (valid && !string.IsNullOrWhiteSpace(target))
            {
                try { filed = FileInto(einvoice.FilePath, target!, invoiceNo); log("  ✓ abgelegt: " + filed); }
                catch (Exception ex) { note += "; Ablage fehlgeschlagen: " + ex.Message; }
            }
            store.MarkProcessed(r, valid, log);
            log(valid ? "  ✓ KoSIT konform" : "  ✗ KoSIT nicht konform (rot markiert)");

            // Erledigte Mails (KoSIT ok UND abgelegt) in den konfigurierten Postfach-Ordner verschieben.
            if (valid && filed is not null && !string.IsNullOrWhiteSpace(_a.MovedFolder))
            {
                store.MoveTo(r, _a.MovedFolder, log);
                log("  → verschoben nach: " + _a.MovedFolder);
            }
        }
        else if (candidates.Any(c => c.IsPdf))
        {
            status = MailStatus.NoEInvoice;
            note = "PDF ohne ZUGFeRD/XRechnung – Kunden-Benachrichtigung nötig";
            log("  ⚠ keine E-Rechnung – für Kunden-Benachrichtigung vorgemerkt");
        }
        else
        {
            status = MailStatus.NotInvoice;
            note = "keine Rechnung erkannt";
        }

        _db.UpsertProcessed(ToRecord(r, status, invoiceNo, filed));
        return new BatchItem(r, status, invoiceNo, filed, note);
    }

    private ProcessedMail ToRecord(MailRef r, MailStatus status, string? invoiceNo, string? filed)
        => new(r.DedupKey, _a.Username, r.Subject, r.FromAddress,
               r.Date?.ToString("s"), status, invoiceNo, filed, DateTime.Now.ToString("s"));

    private static string FileInto(string src, string targetDir, string? invoiceNo)
    {
        Directory.CreateDirectory(targetDir);
        string ext = Path.GetExtension(src);
        string baseName = string.IsNullOrWhiteSpace(invoiceNo)
            ? Path.GetFileNameWithoutExtension(src) : "Rechnung_" + invoiceNo;
        foreach (var c in Path.GetInvalidFileNameChars()) baseName = baseName.Replace(c, '_');

        string dest = Path.Combine(targetDir, baseName + ext);
        int i = 1;
        while (File.Exists(dest)) dest = Path.Combine(targetDir, $"{baseName}_{i++}{ext}");
        File.Copy(src, dest);
        return dest;
    }

    private static string Trunc(string? s, int n = 60)
        => string.IsNullOrEmpty(s) ? "(ohne Betreff)" : (s.Length <= n ? s : s[..n] + "…");
}
