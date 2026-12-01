using System.Diagnostics;
using ERechnungCheck.Core.Config;
using ERechnungCheck.Core.Model;
using ERechnungCheck.Core.Pdf;
using ERechnungCheck.Core.Validation;
using Microsoft.Web.WebView2.Core;

namespace ERechnungCheck.Gui;

public partial class MainForm : Form
{
    private readonly GuiSettings _settings = GuiSettings.Load();
    private readonly string _tempDir =
        Path.Combine(Path.GetTempPath(), "erechnung-check", Guid.NewGuid().ToString("N"));

    private string? _currentFilePath;   // aktuell geladene Datei (PDF oder XML)
    private string? _xmlToValidate;     // zu pruefende XML (bei PDF: extrahierte Temp-Datei)
    private bool _webReady;
    private string? _pendingPreview;    // Vorschau, die auf die WebView2-Initialisierung wartet

    private enum FileKind { Pdf, Xml, Unknown }

    public MainForm(string? startFile = null)
    {
        InitializeComponent();
        Directory.CreateDirectory(_tempDir);
        WireTooltips();
        ApplySettings();
        RefreshValidatorStatus();

        Shown += async (_, _) =>
        {
            RestoreSplitter();
            await InitWebViewAsync();
            Log("Bereit. PDF oder XRechnung-XML per Drag & Drop ablegen oder „Datei öffnen…“.");

            var state = KositValidator.CheckReadiness(CheckConfig.Load().Validation, out string detail);
            if (state == KositValidator.Readiness.Ready)
            {
                Log("KoSIT-Validator ist eingerichtet.");
            }
            else
            {
                // Selbstständig einrichten: Download-Dialog automatisch starten.
                Log("KoSIT-Validator noch nicht bereit (" + detail + ") – Einrichtung wird gestartet …");
                BtnSetup_Click(this, EventArgs.Empty);
            }

            if (!string.IsNullOrWhiteSpace(startFile) && File.Exists(startFile))
                LoadFile(startFile!);
        };

        FormClosing += (_, _) =>
        {
            SaveWindowState();
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); } catch { }
        };

        EnableDrop(this);
        EnableDrop(leftLayout);
        EnableDrop(lblDropHint);
        EnableDrop(lblResult);
        EnableDrop(txtMessages);
        EnableDrop(split.Panel1);
        EnableDrop(previewBar);
    }

    // ------------------------------------------------------------- Einstellungen / Fenster

    private void ApplySettings()
    {
        if (_settings.Width >= MinimumSize.Width && _settings.Height >= MinimumSize.Height)
        {
            Size = new Size(_settings.Width, _settings.Height);
            if (_settings.HasLocation &&
                Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(
                    new Rectangle(_settings.X, _settings.Y, _settings.Width, _settings.Height))))
            {
                StartPosition = FormStartPosition.Manual;
                Location = new Point(_settings.X, _settings.Y);
            }
            else StartPosition = FormStartPosition.CenterScreen;

            if (_settings.Maximized) WindowState = FormWindowState.Maximized;
        }
        else StartPosition = FormStartPosition.CenterScreen;
    }

    private const int Panel1Min = 280;
    private const int Panel2Min = 360;

    private void RestoreSplitter()
    {
        try
        {
            int width = split.Width;
            if (width < Panel1Min + Panel2Min + 40) return; // zu schmal – Default behalten
            int desired = _settings.SplitterDistance > 0 ? _settings.SplitterDistance : 420;
            // Erst die Distanz setzen (MinSizes sind noch Default 25/25) …
            split.SplitterDistance = Math.Clamp(desired, Panel1Min, width - Panel2Min);
            // … dann die MinSizes anheben (Distanz liegt bereits im gueltigen Bereich).
            split.Panel1MinSize = Panel1Min;
            split.Panel2MinSize = Panel2Min;
        }
        catch { /* Default behalten */ }
    }

    private void SaveWindowState()
    {
        _settings.Maximized = WindowState == FormWindowState.Maximized;
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        _settings.Width = b.Width;
        _settings.Height = b.Height;
        _settings.X = b.X;
        _settings.Y = b.Y;
        try { _settings.SplitterDistance = split.SplitterDistance; } catch { }
        _settings.Save();
    }

    private void WireTooltips()
    {
        tip.SetToolTip(btnOpen, "PDF (ZUGFeRD/Factur-X) oder XRechnung-XML auswählen.");
        tip.SetToolTip(btnCheck, "Die geladene Rechnung mit dem KoSIT-Validator prüfen.");
        tip.SetToolTip(btnSetup,
            "Lädt den offiziellen KoSIT-Validator und – falls nötig – eine portable\r\n" +
            "Java-Laufzeit sowie die XRechnung-Konfiguration herunter. Einmalig nötig.");
        tip.SetToolTip(btnExternal, "Die aktuelle Datei im Standardprogramm öffnen.");
    }

    // ------------------------------------------------------------- Laden

    private void BtnOpen_Click(object? sender, EventArgs e)
    {
        using var dlg = new OpenFileDialog
        {
            Title = "E-Rechnung wählen",
            Filter = "E-Rechnung (*.pdf;*.xml)|*.pdf;*.xml|PDF (*.pdf)|*.pdf|XML (*.xml)|*.xml|Alle Dateien (*.*)|*.*"
        };
        if (!string.IsNullOrWhiteSpace(_settings.LastDir) && Directory.Exists(_settings.LastDir))
            dlg.InitialDirectory = _settings.LastDir;
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _settings.LastDir = Path.GetDirectoryName(dlg.FileName);
            LoadFile(dlg.FileName);
        }
    }

    private void LoadFile(string path)
    {
        _currentFilePath = path;
        _xmlToValidate = null;
        ResetResult();
        lblFile.Text = Path.GetFileName(path);
        NavigatePreview(path);
        SetStatus("Geladen: " + Path.GetFileName(path));
        Log("► Geladen: " + Path.GetFileName(path));

        try
        {
            var kind = DetermineKind(path);
            if (kind == FileKind.Pdf)
            {
                var res = EmbeddedXml.Extract(path);
                if (!res.Found)
                {
                    lblInfo.Text = "PDF ohne eingebettetes XML";
                    Log("   " + (res.Note ?? "Kein eingebettetes XML gefunden."));
                    Log("   Diese PDF ist keine ZUGFeRD-/Factur-X-Rechnung – nichts zu prüfen.");
                }
                else
                {
                    _xmlToValidate = WriteTemp(res.Xml!, "invoice.xml");
                    ShowInfo(EInvoiceInfo.Inspect(res.Xml), res.FileName);
                    Log("   Eingebettetes XML extrahiert" +
                        (res.FileName is null ? "." : $": {res.FileName}."));
                    if (res.Note is not null) Log("   ⚠ " + res.Note);
                }
            }
            else if (kind == FileKind.Xml)
            {
                string xml = File.ReadAllText(path);
                _xmlToValidate = path;
                ShowInfo(EInvoiceInfo.Inspect(xml), null);
                if (!EmbeddedXml.LooksLikeInvoice(xml))
                    Log("   ⚠ Kein bekanntes Rechnungs-Wurzelelement erkannt.");
            }
            else
            {
                lblInfo.Text = "Unbekannter Dateityp";
                Log("   ⚠ Weder PDF noch XML erkannt.");
            }

            if (_xmlToValidate is not null)
                AutoCheck();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Datei konnte nicht gelesen werden:\r\n" + ex.Message,
                "Fehler", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static FileKind DetermineKind(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> head = stackalloc byte[5];
            int n = fs.Read(head);
            if (n >= 4 && head[0] == '%' && head[1] == 'P' && head[2] == 'D' && head[3] == 'F')
                return FileKind.Pdf;
        }
        catch { /* unten per Endung entscheiden */ }

        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".pdf") return FileKind.Pdf;
        if (ext is ".xml") return FileKind.Xml;

        // Fallback: Inhalt beginnt mit '<' -> XML.
        try
        {
            string start = File.ReadAllText(path).TrimStart();
            if (start.StartsWith("<")) return FileKind.Xml;
        }
        catch { }
        return FileKind.Unknown;
    }

    private string WriteTemp(string xml, string name)
    {
        string p = Path.Combine(_tempDir, name);
        File.WriteAllText(p, xml, new System.Text.UTF8Encoding(false));
        return p;
    }

    // ------------------------------------------------------------- Prüfung

    private void AutoCheck()
    {
        var cfg = CheckConfig.Load();
        if (KositValidator.CheckReadiness(cfg.Validation, out _) == KositValidator.Readiness.Ready)
            RunCheck();
        else
            Log("   (Prüfung übersprungen – KoSIT-Validator nicht eingerichtet.)");
    }

    private void BtnCheck_Click(object? sender, EventArgs e)
    {
        if (_xmlToValidate is null || !File.Exists(_xmlToValidate))
        {
            MessageBox.Show(this, "Keine prüfbare XML vorhanden. Bitte eine XRechnung-XML oder eine ZUGFeRD-/Factur-X-PDF laden.",
                "Nichts zu prüfen", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var cfg = CheckConfig.Load();
        if (KositValidator.CheckReadiness(cfg.Validation, out string detail) != KositValidator.Readiness.Ready)
        {
            var ask = MessageBox.Show(this, detail + "\r\n\r\nJetzt herunterladen/einrichten?",
                "Validator nicht bereit", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (ask == DialogResult.Yes) BtnSetup_Click(sender, e);
            return;
        }
        RunCheck();
    }

    private async void RunCheck()
    {
        if (_xmlToValidate is null) return;
        var cfg = CheckConfig.Load();
        string reportDir = Path.Combine(_tempDir, "report");
        try { if (Directory.Exists(reportDir)) Directory.Delete(reportDir, true); } catch { }
        Directory.CreateDirectory(reportDir);

        SetBusy(true);
        SetStatus("Prüfung läuft …");
        Log("   … KoSIT-Validierung läuft …");
        try
        {
            string xml = _xmlToValidate;
            var result = await Task.Run(() => KositValidator.Validate(xml, cfg.Validation, reportDir));
            DisplayResult(result);
        }
        catch (Exception ex)
        {
            Log("   ✗ Prüfung fehlgeschlagen: " + ex.Message);
            SetStatus("Prüfung fehlgeschlagen.");
        }
        finally { SetBusy(false); }
    }

    private void DisplayResult(ValidationResult r)
    {
        txtMessages.Clear();

        if (!r.Ran)
        {
            SetBanner("⚠ Prüfung nicht möglich", Color.FromArgb(120, 90, 0), Color.FromArgb(255, 248, 225));
            if (r.Error is not null) { txtMessages.Text = r.Error; Log("   ✗ " + r.Error); }
            SetStatus("Prüfung nicht möglich.");
            return;
        }

        if (r.Accepted == true)
        {
            SetBanner("✓ Konform – angenommen", Color.FromArgb(20, 110, 30), Color.FromArgb(232, 245, 233));
            SetStatus("Ergebnis: angenommen (konform).");
        }
        else if (r.Accepted == false)
        {
            SetBanner("✗ Nicht konform – abgelehnt", Color.FromArgb(150, 20, 20), Color.FromArgb(253, 236, 234));
            SetStatus("Ergebnis: abgelehnt.");
        }
        else
        {
            SetBanner("⚠ Ergebnis unklar", Color.FromArgb(120, 90, 0), Color.FromArgb(255, 248, 225));
            SetStatus("Ergebnis unklar – Bericht prüfen.");
        }

        lblInfo.Text = AppendCounts(lblInfo.Text, r.Errors, r.Warnings);

        if (r.Messages.Count == 0)
            txtMessages.Text = r.Accepted == true ? "Keine Beanstandungen." : "Keine Detailmeldungen im Bericht.";
        else
            txtMessages.Text = string.Join(Environment.NewLine, r.Messages);

        Log($"   Ergebnis: {(r.Accepted == true ? "angenommen" : r.Accepted == false ? "abgelehnt" : "unklar")} " +
            $"({r.Errors} Fehler, {r.Warnings} Hinweise).");
        if (r.ReportPath is not null) Log("   Bericht: " + r.ReportPath);
    }

    private static string AppendCounts(string info, int errors, int warnings)
    {
        string counts = $"{errors} Fehler · {warnings} Hinweise";
        if (string.IsNullOrWhiteSpace(info)) return counts;
        // vorhandene Zählung am Ende ersetzen
        int sep = info.IndexOf("   |   ", StringComparison.Ordinal);
        string head = sep >= 0 ? info[..sep] : info;
        return head + "   |   " + counts;
    }

    private void ShowInfo(EInvoiceInfo? info, string? embeddedName)
    {
        if (info is null)
        {
            lblInfo.Text = embeddedName is null ? "" : $"Datei: {embeddedName}";
            return;
        }
        var parts = new List<string>();
        if (info.Profile is not null) parts.Add(info.Profile);
        parts.Add("Syntax " + info.Syntax);
        if (info.InvoiceNumber is not null) parts.Add("Rg-Nr. " + info.InvoiceNumber);
        if (info.Currency is not null) parts.Add(info.Currency);
        lblInfo.Text = string.Join("  ·  ", parts);
        if (info.ProfileId is not null) tip.SetToolTip(lblInfo, info.ProfileId);
    }

    private void SetBanner(string text, Color fore, Color back)
    {
        lblResult.Text = text;
        lblResult.ForeColor = fore;
        lblResult.BackColor = back;
    }

    private void ResetResult()
    {
        lblResult.Text = "";
        lblResult.BackColor = SystemColors.Control;
        lblInfo.Text = "";
        txtMessages.Clear();
        tip.SetToolTip(lblInfo, "");
    }

    // ------------------------------------------------------------- KoSIT-Download

    private void BtnSetup_Click(object? sender, EventArgs e)
    {
        using var dlg = new SetupForm();
        var result = dlg.ShowDialog(this);
        RefreshValidatorStatus();
        if (result == DialogResult.OK)
        {
            Log("✓ KoSIT-Validator eingerichtet.");
            if (_xmlToValidate is not null) RunCheck();
        }
    }

    private void RefreshValidatorStatus()
    {
        var state = KositValidator.CheckReadiness(CheckConfig.Load().Validation, out string detail);
        switch (state)
        {
            case KositValidator.Readiness.Ready:
                lblValidatorStatus.Text = "✓ Validator bereit";
                lblValidatorStatus.ForeColor = Color.ForestGreen;
                break;
            case KositValidator.Readiness.JavaMissing:
                lblValidatorStatus.Text = "⚠ Java fehlt";
                lblValidatorStatus.ForeColor = Color.DarkOrange;
                break;
            default:
                lblValidatorStatus.Text = "✗ nicht eingerichtet";
                lblValidatorStatus.ForeColor = Color.Gray;
                break;
        }
        tip.SetToolTip(lblValidatorStatus, detail);
    }

    // ------------------------------------------------------------- Vorschau (WebView2)

    private async Task InitWebViewAsync()
    {
        try
        {
            string udf = Path.Combine(CheckConfig.AppDir, "WebView2");
            Directory.CreateDirectory(udf);
            var env = await CoreWebView2Environment.CreateAsync(null, udf);
            await preview.EnsureCoreWebView2Async(env);
            _webReady = true;
            if (_pendingPreview is not null)
            {
                NavigatePreview(_pendingPreview);
                _pendingPreview = null;
            }
        }
        catch (Exception ex)
        {
            Log("Vorschau (WebView2) nicht verfügbar: " + ex.Message +
                " – ggf. „WebView2 Runtime“ (Microsoft Edge) nachinstallieren.");
        }
    }

    private void NavigatePreview(string path)
    {
        if (!_webReady || preview.CoreWebView2 is null)
        {
            _pendingPreview = path;
            return;
        }
        try { preview.CoreWebView2.Navigate(new Uri(Path.GetFullPath(path)).AbsoluteUri); }
        catch (Exception ex) { Log("Vorschau fehlgeschlagen: " + ex.Message); }
    }

    private void BtnExternal_Click(object? sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_currentFilePath) || !File.Exists(_currentFilePath)) return;
        try { Process.Start(new ProcessStartInfo(_currentFilePath) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Fehler", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    // ------------------------------------------------------------- Drag & Drop

    private void EnableDrop(Control c)
    {
        c.AllowDrop = true;
        c.DragEnter += OnDragEnter;
        c.DragDrop += OnDragDrop;
    }

    private static void OnDragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            e.Effect = DragDropEffects.Copy;
        else
            e.Effect = DragDropEffects.None;
    }

    private void OnDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            string file = files[0];
            if (File.Exists(file)) LoadFile(file);
        }
    }

    // ------------------------------------------------------------- Hilfen

    private void SetBusy(bool busy)
    {
        UseWaitCursor = busy;
        btnOpen.Enabled = btnCheck.Enabled = btnSetup.Enabled = !busy;
        btnLocalSource.Enabled = !busy;
    }

    // ------------------------------------------------------------- Lokale Quelle (Admin)

    private void MiLocalZip_Click(object? sender, EventArgs e)
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Lokale Validator-Quelle (ZIP)",
            Filter = "ZIP-Dateien (*.zip)|*.zip|Alle Dateien (*.*)|*.*"
        };
        if (!string.IsNullOrWhiteSpace(_settings.LastDir) && Directory.Exists(_settings.LastDir))
            dlg.InitialDirectory = _settings.LastDir;
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _settings.LastDir = Path.GetDirectoryName(dlg.FileName);
            RunLocalSetup(dlg.FileName);
        }
    }

    private void MiLocalFolder_Click(object? sender, EventArgs e)
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Ordner mit Validator + Konfiguration (und optional Java) wählen"
        };
        if (!string.IsNullOrWhiteSpace(_settings.LastDir) && Directory.Exists(_settings.LastDir))
            dlg.SelectedPath = _settings.LastDir;
        if (dlg.ShowDialog(this) == DialogResult.OK)
            RunLocalSetup(dlg.SelectedPath);
    }

    private async void RunLocalSetup(string source)
    {
        SetBusy(true);
        SetStatus("Richte aus lokaler Quelle ein …");
        Log("► Lokale Quelle: " + source);
        try
        {
            string target = Path.Combine(CheckConfig.AppDir, "kosit");
            var res = await Task.Run(() => ValidatorSetup.SetupFromLocal(source, target, LogSafe));

            var cfg = CheckConfig.Load();
            cfg.Validation.JavaPath = res.JavaPath;
            cfg.Validation.ValidatorJar = res.ValidatorJar;
            cfg.Validation.Scenarios = res.Scenarios;
            cfg.Validation.Repository = res.Repository;
            cfg.Save();

            RefreshValidatorStatus();
            Log("✓ Validator aus lokaler Quelle eingerichtet.");
            SetStatus("Lokale Quelle eingerichtet.");
            if (_xmlToValidate is not null) RunCheck();
        }
        catch (Exception ex)
        {
            Log("✗ Lokale Einrichtung fehlgeschlagen: " + ex.Message);
            SetStatus("Lokale Einrichtung fehlgeschlagen.");
            MessageBox.Show(this, ex.Message, "Lokale Quelle", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { SetBusy(false); }
    }

    private void LogSafe(string line)
    {
        if (InvokeRequired) { BeginInvoke(new Action<string>(LogSafe), line); return; }
        Log(line);
    }

    private void SetStatus(string text) => lblStatus.Text = text;

    private void Log(string line)
    {
        if (txtLog.TextLength > 0) txtLog.AppendText(Environment.NewLine);
        txtLog.AppendText(line);
    }
}
