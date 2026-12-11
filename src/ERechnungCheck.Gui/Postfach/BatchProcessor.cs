using System.Text;
using ERechnungCheck.Core.Config;
using ERechnungCheck.Core.Model;
using ERechnungCheck.Core.Validation;

namespace ERechnungCheck.Gui.Postfach;

/// <summary>
/// Zweistufig: <see cref="Fetch"/> ruft neue Mails mit PDF/XML-Anhang ab und klassifiziert sie
/// (KoSIT-prüfbar = E-Rechnung erkannt, sonst inaktiv). <see cref="Process"/> prüft die
/// ausgewählten Mails per KoSIT, legt valide ab, markiert, verschiebt und schreibt die DB.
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

    /// <summary>Eine abgerufene Mail mit Rechnungsanhang (Zustand wird bei der Verarbeitung aktualisiert).</summary>
    public sealed class ScanItem
    {
        public required MailRef Ref { get; init; }
        public bool HasEInvoice { get; init; }         // KoSIT-prüfbar (ZUGFeRD/XRechnung erkannt)
        public string? EInvoiceXml { get; init; }      // zu prüfendes XML
        public string? FileToStore { get; init; }      // abzulegender Anhang (PDF bevorzugt)
        public string? InvoiceNo { get; init; }
        public MailStatus Status { get; set; } = MailStatus.New;
        public string? Note { get; set; }
        public string? FiledPath { get; set; }
    }

    /// <summary>Abruf: neue Mails (nicht in DB) mit PDF/XML-Anhang scannen und klassifizieren.</summary>
    public List<ScanItem> Fetch(int max, out List<string> folders, Action<string> log)
    {
        var items = new List<ScanItem>();
        using var store = MailBackendFactory.CreateStore(_a);
        store.Connect(log);
        folders = store.ListFolders(log).ToList();

        var refs = store.ListInbox(_db.IsProcessed, max, log);
        int i = 0;
        foreach (var r in refs)
        {
            i++;
            try
            {
                var msg = store.Fetch(r);
                string workDir = Path.Combine(_tempDir, "mail_" + Guid.NewGuid().ToString("N"));
                var candidates = new InvoiceScanner().Scan(msg, workDir);
                if (candidates.Count == 0) continue; // kein PDF/XML -> nicht listen

                var einvoice = candidates.FirstOrDefault(c => c.InvoiceXml is not null);
                if (einvoice is not null)
                {
                    items.Add(new ScanItem
                    {
                        Ref = r,
                        HasEInvoice = true,
                        EInvoiceXml = einvoice.InvoiceXml,
                        FileToStore = einvoice.FilePath,
                        InvoiceNo = EInvoiceInfo.Inspect(einvoice.InvoiceXml)?.InvoiceNumber,
                        Status = MailStatus.New,
                        Note = "E-Rechnung erkannt – bereit zur Prüfung"
                    });
                    log($"[{i}] {Trunc(r.Subject)} – E-Rechnung");
                }
                else
                {
                    items.Add(new ScanItem
                    {
                        Ref = r,
                        HasEInvoice = false,
                        FileToStore = candidates[0].FilePath,
                        Status = MailStatus.NoEInvoice,
                        Note = "PDF/XML ohne ZUGFeRD/XRechnung"
                    });
                    log($"[{i}] {Trunc(r.Subject)} – keine E-Rechnung");
                }
            }
            catch (Exception ex) { log($"[{i}] {Trunc(r.Subject)} – Fehler: {ex.Message}"); }
        }
        log($"Abruf fertig – {items.Count} Mail(s) mit Rechnungsanhang.");
        return items;
    }

    /// <summary>Verarbeitung der ausgewählten Items: KoSIT prüfen, ablegen, markieren, verschieben, DB schreiben.</summary>
    public void Process(IReadOnlyList<ScanItem> selected, string? fileTarget, string? moveFolder, Action<string> log)
    {
        if (selected.Count == 0) { log("Nichts markiert."); return; }
        using var store = MailBackendFactory.CreateStore(_a);
        store.Connect(log);

        int i = 0;
        foreach (var it in selected)
        {
            i++;
            log($"[{i}/{selected.Count}] {Trunc(it.Ref.Subject)}");
            try
            {
                if (it.EInvoiceXml is null) { it.Status = MailStatus.Manual; it.Note = "keine E-Rechnung"; continue; }

                string xmlPath = Path.Combine(_tempDir, "chk_" + Guid.NewGuid().ToString("N") + ".xml");
                File.WriteAllText(xmlPath, it.EInvoiceXml, new UTF8Encoding(false));
                string outDir = Path.Combine(_tempDir, "rep_" + Guid.NewGuid().ToString("N"));
                var vr = KositValidator.Validate(xmlPath, _val, outDir);

                bool valid = vr.Accepted == true;
                it.Status = valid ? MailStatus.Valid : MailStatus.Invalid;
                it.Note = vr.Ran ? $"{vr.Errors} Fehler, {vr.Warnings} Hinweise" : (vr.Error ?? "Prüfung nicht möglich");

                if (valid && !string.IsNullOrWhiteSpace(fileTarget) && it.FileToStore is not null)
                {
                    try { it.FiledPath = FileInto(it.FileToStore, fileTarget!, it.InvoiceNo); log("  ✓ abgelegt: " + it.FiledPath); }
                    catch (Exception ex) { it.Note += "; Ablage fehlgeschlagen: " + ex.Message; }
                }

                store.MarkProcessed(it.Ref, valid, log);
                if (valid && it.FiledPath is not null && !string.IsNullOrWhiteSpace(moveFolder))
                {
                    store.MoveTo(it.Ref, moveFolder!, log);
                    log("  → verschoben nach: " + moveFolder);
                }
                _db.UpsertProcessed(ToRecord(it.Ref, it.Status, it.InvoiceNo, it.FiledPath));
                log(valid ? "  ✓ KoSIT konform" : "  ✗ KoSIT nicht konform (rot)");
            }
            catch (Exception ex)
            {
                it.Status = MailStatus.Manual; it.Note = ex.Message;
                _db.UpsertProcessed(ToRecord(it.Ref, MailStatus.Manual, it.InvoiceNo, it.FiledPath));
                log("  ✗ Fehler: " + ex.Message);
            }
        }
        log("Verarbeitung fertig.");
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
