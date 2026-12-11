using ERechnungCheck.Core.Config;
using ERechnungCheck.Gui.Filing;

namespace ERechnungCheck.Gui.Postfach;

/// <summary>
/// Postfach-Verarbeitung (Stadt Pfungstadt): Konto einrichten, Posteingang im Batch abrufen,
/// Rechnungen per KoSIT pruefen, ablegen, rot markieren; Kunden ohne E-Rechnung benachrichtigen
/// und Rueckmeldungen/Einwilligungen in der DB fuehren.
/// </summary>
public sealed class PostfachForm : Form
{
    private MailAccount _acct = MailAccount.Load();
    private readonly TrackingDb _db = new();
    private readonly ValidationConfig _val = CheckConfig.Load().Validation;
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "erc-postfach", Guid.NewGuid().ToString("N"));

    private List<BatchProcessor.BatchItem> _results = new();

    // Konto-Felder
    private ComboBox _cboProtocol = null!;
    private TextBox _host = null!, _port = null!, _user = null!, _pass = null!, _inbox = null!, _email = null!, _domain = null!;
    private bool _loading;
    private CheckBox _ssl = null!;
    private TextBox _smtpHost = null!, _smtpPort = null!, _fromAddr = null!, _fromName = null!;
    private CheckBox _smtpTls = null!;
    private TextBox _ewsUrl = null!;
    private TextBox _tenant = null!, _clientId = null!, _clientSecret = null!, _mailbox = null!;
    private TextBox _kwProcessed = null!, _kwInvalid = null!;
    private ComboBox _moveFolder = null!;

    // Batch
    private NumericUpDown _maxCount = null!;
    private TextBox _batchTarget = null!;
    private TextBox _log = null!;
    private DataGridView _grid = null!;
    private Button _btnRun = null!;

    // Kunden
    private DataGridView _custGrid = null!;

    // Vorlage
    private TextBox _tplSubject = null!, _tplBody = null!;

    public PostfachForm()
    {
        Text = "Postfach-Verarbeitung";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(1000, 680);
        MinimumSize = new Size(820, 560);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(BuildKontoTab());
        tabs.TabPages.Add(BuildBatchTab());
        tabs.TabPages.Add(BuildKundenTab());
        tabs.TabPages.Add(BuildVorlageTab());
        Controls.Add(tabs);

        Directory.CreateDirectory(_tempDir);
        FormClosing += (_, _) => { try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { } };

        LoadAccountIntoFields();
        UpdateFieldEnablement();
    }

    // ----------------------------------------------------------------- Konto-Tab

    private TabPage BuildKontoTab()
    {
        var page = new TabPage("Konto");
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(12) };
        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 420));

        Section(t, "Protokoll");
        _cboProtocol = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
        _cboProtocol.Items.AddRange(new object[] { "IMAP", "POP3", "Exchange (EWS, On-Prem)", "Microsoft 365 (Graph)" });
        _cboProtocol.SelectedIndexChanged += (_, _) => OnProtocolChanged();
        AddRow(t, "Protokoll", _cboProtocol);

        Section(t, "Server (IMAP/POP3)");
        _host = AddText(t, "Host", "");
        _port = AddText(t, "Port", "993");
        _ssl = AddCheck(t, "SSL/TLS", true);
        _ssl.CheckedChanged += (_, _) => ApplyDefaultPort();
        _user = AddText(t, "Benutzer (Login)", "");
        _pass = AddText(t, "Passwort", "", pwd: true);
        _domain = AddText(t, "Domäne (optional, EWS/NTLM)", "");
        _email = AddText(t, "E-Mail-Adresse (Postfach)", "");
        _inbox = AddText(t, "Ordner (Inbox)", "INBOX");

        Section(t, "Versand (SMTP – nur bei IMAP/POP3)");
        _smtpHost = AddText(t, "SMTP-Host", "");
        _smtpPort = AddText(t, "SMTP-Port", "587");
        _smtpTls = AddCheck(t, "STARTTLS", true);
        _fromAddr = AddText(t, "Absenderadresse", "");
        _fromName = AddText(t, "Absendername", "");

        Section(t, "Exchange (EWS, On-Prem)");
        _ewsUrl = AddText(t, "EWS-URL (leer = Autodiscover)", "");

        Section(t, "Microsoft 365 (Graph)");
        _tenant = AddText(t, "Tenant-ID", "");
        _clientId = AddText(t, "Client-ID (App)", "");
        _clientSecret = AddText(t, "Client-Secret", "", pwd: true);
        _mailbox = AddText(t, "Postfach (UPN)", "");

        Section(t, "Markierungen (Kategorie/Keyword)");
        _kwProcessed = AddText(t, "Verarbeitet", "Verarbeitet");
        _kwInvalid = AddText(t, "Prüfung fehlgeschlagen", "Pruefung-Fehler");

        Section(t, "Erledigte Mails verschieben (KoSIT ok + abgelegt; nicht bei POP3)");
        _moveFolder = new ComboBox { Width = 380, DropDownStyle = ComboBoxStyle.DropDown };
        AddRow(t, "Zielordner im Postfach (leer = nicht verschieben)", _moveFolder);
        var btnLoadFolders = new Button { Text = "Ordner aus Postfach laden", Width = 220, Height = 26 };
        btnLoadFolders.Click += (_, _) => LoadMailFolders();
        AddRow(t, "", btnLoadFolders);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(8) };
        var save = new Button { Text = "Speichern", Width = 120, Height = 30 };
        save.Click += (_, _) => SaveAccount();
        var test = new Button { Text = "Verbindung testen", Width = 150, Height = 30 };
        test.Click += (_, _) => TestConnection(test);
        buttons.Controls.Add(save);
        buttons.Controls.Add(test);

        scroll.Controls.Add(t);
        page.Controls.Add(scroll);
        page.Controls.Add(buttons);
        return page;
    }

    private void Section(TableLayoutPanel t, string title)
    {
        int r = t.RowCount++;
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var l = new Label
        {
            Text = title,
            Font = new Font(Font, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 12, 0, 4)
        };
        t.Controls.Add(l, 0, r);
        t.SetColumnSpan(l, 2);
    }

    private void AddRow(TableLayoutPanel t, string label, Control c)
    {
        int r = t.RowCount++;
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3) }, 0, r);
        c.Margin = new Padding(3, 3, 3, 3);
        t.Controls.Add(c, 1, r);
    }

    private TextBox AddText(TableLayoutPanel t, string label, string val, bool pwd = false)
    {
        var tb = new TextBox { Text = val, Width = 380, UseSystemPasswordChar = pwd };
        AddRow(t, label, tb);
        return tb;
    }

    private CheckBox AddCheck(TableLayoutPanel t, string label, bool val)
    {
        var cb = new CheckBox { Checked = val, AutoSize = true, Text = "" };
        AddRow(t, label, cb);
        return cb;
    }

    private void LoadAccountIntoFields()
    {
        _loading = true;
        _cboProtocol.SelectedIndex = (int)_acct.Protocol;
        _ssl.Checked = _acct.UseSsl;
        _host.Text = _acct.Host; _port.Text = _acct.Port.ToString();
        _user.Text = _acct.Username; _pass.Text = _acct.Password; _inbox.Text = _acct.InboxFolder;
        _domain.Text = _acct.Domain;
        _email.Text = _acct.MailboxEmail;
        _smtpHost.Text = _acct.SmtpHost; _smtpPort.Text = _acct.SmtpPort.ToString(); _smtpTls.Checked = _acct.SmtpStartTls;
        _fromAddr.Text = _acct.FromAddress; _fromName.Text = _acct.FromName;
        _ewsUrl.Text = _acct.EwsUrl;
        _tenant.Text = _acct.TenantId; _clientId.Text = _acct.ClientId; _clientSecret.Text = _acct.ClientSecret; _mailbox.Text = _acct.Mailbox;
        _kwProcessed.Text = _acct.ProcessedKeyword; _kwInvalid.Text = _acct.InvalidKeyword;
        if (!string.IsNullOrWhiteSpace(_acct.MovedFolder)) _moveFolder.Items.Add(_acct.MovedFolder);
        _moveFolder.Text = _acct.MovedFolder;
        _batchTarget.Text = FilingStore.LoadBatchRoot() ?? "";
        _loading = false;
    }

    private void ReadFieldsIntoAccount()
    {
        _acct.Protocol = (MailProtocol)_cboProtocol.SelectedIndex;
        _acct.Host = _host.Text.Trim();
        _acct.Port = int.TryParse(_port.Text, out var p) ? p : _acct.Port;
        _acct.UseSsl = _ssl.Checked;
        _acct.Username = _user.Text.Trim();
        _acct.Password = _pass.Text;
        _acct.Domain = _domain.Text.Trim();
        _acct.MailboxEmail = _email.Text.Trim();
        _acct.InboxFolder = _inbox.Text.Trim();
        _acct.SmtpHost = _smtpHost.Text.Trim();
        _acct.SmtpPort = int.TryParse(_smtpPort.Text, out var sp) ? sp : _acct.SmtpPort;
        _acct.SmtpStartTls = _smtpTls.Checked;
        _acct.FromAddress = _fromAddr.Text.Trim();
        _acct.FromName = _fromName.Text.Trim();
        _acct.EwsUrl = _ewsUrl.Text.Trim();
        _acct.TenantId = _tenant.Text.Trim();
        _acct.ClientId = _clientId.Text.Trim();
        _acct.ClientSecret = _clientSecret.Text;
        _acct.Mailbox = _mailbox.Text.Trim();
        _acct.ProcessedKeyword = _kwProcessed.Text.Trim();
        _acct.InvalidKeyword = _kwInvalid.Text.Trim();
        _acct.MovedFolder = _moveFolder.Text.Trim();
    }

    private void OnProtocolChanged()
    {
        UpdateFieldEnablement();
        ApplyDefaultPort();
    }

    /// <summary>Setzt beim Umschalten den Standard-Port (IMAP/POP3); bei Exchange/Graph ist der Port irrelevant.</summary>
    private void ApplyDefaultPort()
    {
        if (_loading) return;
        var p = (MailProtocol)Math.Max(0, _cboProtocol.SelectedIndex);
        if (p == MailProtocol.Imap) _port.Text = _ssl.Checked ? "993" : "143";
        else if (p == MailProtocol.Pop3) _port.Text = _ssl.Checked ? "995" : "110";
        // Exchange/Graph: kein IMAP/POP-Port – Feld ist deaktiviert, Wert wird ignoriert.
    }

    private void UpdateFieldEnablement()
    {
        var p = (MailProtocol)Math.Max(0, _cboProtocol.SelectedIndex);
        bool imapPop = p is MailProtocol.Imap or MailProtocol.Pop3;
        foreach (var c in new[] { _host, _port, _user, _inbox }) c.Enabled = imapPop || p == MailProtocol.Exchange;
        _host.Enabled = _port.Enabled = imapPop;
        _email.Enabled = imapPop || p == MailProtocol.Exchange;
        _ssl.Enabled = imapPop;
        _pass.Enabled = imapPop || p == MailProtocol.Exchange;
        _domain.Enabled = imapPop || p == MailProtocol.Exchange;
        foreach (var c in new[] { _smtpHost, _smtpPort, _fromAddr }) c.Enabled = imapPop;
        _smtpTls.Enabled = imapPop;
        _ewsUrl.Enabled = p == MailProtocol.Exchange;
        foreach (var c in new[] { _tenant, _clientId, _clientSecret, _mailbox }) c.Enabled = p == MailProtocol.Graph;
        _moveFolder.Enabled = p != MailProtocol.Pop3; // POP3 kann nicht verschieben
    }

    private void LoadMailFolders()
    {
        ReadFieldsIntoAccount();
        if (_acct.Protocol == MailProtocol.Pop3)
        {
            MessageBox.Show(this, "POP3 unterstützt keine Ordner.", "Ordner laden",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Task.Run(() =>
        {
            try
            {
                using var store = MailBackendFactory.CreateStore(_acct);
                store.Connect(_ => { });
                var folders = store.ListFolders(_ => { });
                BeginInvoke(() =>
                {
                    string cur = _moveFolder.Text;
                    _moveFolder.Items.Clear();
                    foreach (var f in folders) _moveFolder.Items.Add(f);
                    _moveFolder.Text = cur;
                    MessageBox.Show(this, folders.Count + " Ordner geladen.", "Ordner laden",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                });
            }
            catch (Exception ex)
            {
                BeginInvoke(() => MessageBox.Show(this, ex.Message, "Ordner laden",
                    MessageBoxButtons.OK, MessageBoxIcon.Error));
            }
        });
    }

    private void SaveAccount()
    {
        ReadFieldsIntoAccount();
        _acct.Save();
        if (!string.IsNullOrWhiteSpace(_batchTarget.Text)) FilingStore.SaveBatchRoot(_batchTarget.Text.Trim());
        MessageBox.Show(this, "Konto gespeichert (Passwörter verschlüsselt im Benutzerprofil).",
            "Gespeichert", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void TestConnection(Button? btn = null)
    {
        ReadFieldsIntoAccount();
        if (btn is not null) { btn.Enabled = false; btn.Text = "Test läuft …"; }
        var lines = new List<string>();
        void Cap(string s) { lock (lines) lines.Add(s); Log(s); }

        Task.Run(() =>
        {
            string? err = null;
            try
            {
                using var store = MailBackendFactory.CreateStore(_acct);
                store.Connect(Cap);
                var refs = store.ListInbox(_ => false, 1, Cap);
                Cap($"✓ Verbindung ok ({refs.Count} Testnachricht gelesen).");
            }
            catch (Exception ex) { err = ex.Message; Cap("✗ " + ex.Message); }

            BeginInvoke(() =>
            {
                if (btn is not null) { btn.Enabled = true; btn.Text = "Verbindung testen"; }
                string detail;
                lock (lines) detail = string.Join(Environment.NewLine, lines);
                if (err is null)
                    MessageBox.Show(this, "Verbindung erfolgreich.\r\n\r\n" + detail,
                        "Verbindungstest", MessageBoxButtons.OK, MessageBoxIcon.Information);
                else
                    MessageBox.Show(this, "Verbindung fehlgeschlagen:\r\n" + err + "\r\n\r\n" + detail,
                        "Verbindungstest", MessageBoxButtons.OK, MessageBoxIcon.Error);
            });
        });
    }

    // ----------------------------------------------------------------- Batch-Tab

    private TabPage BuildBatchTab()
    {
        var page = new TabPage("Batch");

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 80, Padding = new Padding(8), WrapContents = true };
        top.Controls.Add(new Label { Text = "Max. Mails:", AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
        _maxCount = new NumericUpDown { Minimum = 1, Maximum = 1000, Value = 50, Width = 70 };
        top.Controls.Add(_maxCount);
        top.Controls.Add(new Label { Text = "Zielordner (valide Rechnungen):", AutoSize = true, Margin = new Padding(12, 8, 3, 3) });
        _batchTarget = new TextBox { Width = 320 };
        top.Controls.Add(_batchTarget);
        var browse = new Button { Text = "…", Width = 32 };
        browse.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { Description = "Zielordner für abgelegte Rechnungen" };
            if (!string.IsNullOrWhiteSpace(_batchTarget.Text) && Directory.Exists(_batchTarget.Text)) d.SelectedPath = _batchTarget.Text;
            if (d.ShowDialog(this) == DialogResult.OK) { _batchTarget.Text = d.SelectedPath; FilingStore.SaveBatchRoot(d.SelectedPath); }
        };
        top.Controls.Add(browse);
        _btnRun = new Button { Text = "Abrufen & verarbeiten", Width = 180, Height = 28, Margin = new Padding(12, 3, 3, 3) };
        _btnRun.Click += (_, _) => RunBatch();
        top.Controls.Add(_btnRun);

        _grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false
        };
        _grid.Columns.Add("status", "Status");
        _grid.Columns.Add("subject", "Betreff");
        _grid.Columns.Add("from", "Von");
        _grid.Columns.Add("invno", "Rg-Nr.");
        _grid.Columns.Add("filed", "Abgelegt");
        _grid.Columns.Add("note", "Hinweis");

        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(8) };
        var btnManual = new Button { Text = "Als manuell erledigt", Width = 150, Height = 28 };
        btnManual.Click += (_, _) => MarkSelected(MailStatus.Manual);
        var btnNotify = new Button { Text = "Kunde benachrichtigen", Width = 170, Height = 28 };
        btnNotify.Click += (_, _) => NotifySelected();
        actions.Controls.Add(btnManual);
        actions.Controls.Add(btnNotify);

        _log = new TextBox
        {
            Dock = DockStyle.Bottom,
            Height = 150,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 8.5f),
            BackColor = Color.FromArgb(248, 248, 248)
        };

        page.Controls.Add(_grid);
        page.Controls.Add(actions);
        page.Controls.Add(_log);
        page.Controls.Add(top);
        return page;
    }

    private void RunBatch()
    {
        ReadFieldsIntoAccount();
        if (!string.IsNullOrWhiteSpace(_batchTarget.Text)) FilingStore.SaveBatchRoot(_batchTarget.Text.Trim());
        string? target = string.IsNullOrWhiteSpace(_batchTarget.Text) ? null : _batchTarget.Text.Trim();
        int max = (int)_maxCount.Value;

        _grid.Rows.Clear();
        _results = new();
        _btnRun.Enabled = false;
        RunBackground("Batch läuft …", log =>
        {
            var proc = new BatchProcessor(_acct, _db, _val, _tempDir);
            var items = proc.Run(max, target, log);
            BeginInvoke(() => FillGrid(items));
        }, onDone: () => _btnRun.Enabled = true);
    }

    private void FillGrid(List<BatchProcessor.BatchItem> items)
    {
        _results = items;
        _grid.Rows.Clear();
        foreach (var it in items)
        {
            int idx = _grid.Rows.Add(
                StatusText(it.Status), it.Ref.Subject ?? "", it.Ref.FromAddress ?? "",
                it.InvoiceNo ?? "", it.FiledPath ?? "", it.Note ?? "");
            var row = _grid.Rows[idx];
            row.Tag = it;
            row.DefaultCellStyle.BackColor = StatusColor(it.Status);
        }
        Log($"Fertig – {items.Count} Nachricht(en) verarbeitet.");
    }

    private static string StatusText(MailStatus s) => s switch
    {
        MailStatus.Valid => "✓ konform",
        MailStatus.Invalid => "✗ nicht konform",
        MailStatus.NoEInvoice => "⚠ keine E-Rechnung",
        MailStatus.Notified => "✉ benachrichtigt",
        MailStatus.Manual => "manuell",
        MailStatus.NotInvoice => "keine Rechnung",
        _ => s.ToString()
    };

    private static Color StatusColor(MailStatus s) => s switch
    {
        MailStatus.Valid => Color.FromArgb(232, 245, 233),
        MailStatus.Invalid => Color.FromArgb(253, 236, 234),
        MailStatus.NoEInvoice => Color.FromArgb(255, 243, 224),
        MailStatus.Notified => Color.FromArgb(227, 242, 253),
        MailStatus.Manual => Color.FromArgb(238, 238, 238),
        _ => Color.White
    };

    private BatchProcessor.BatchItem? SelectedItem()
        => _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Tag as BatchProcessor.BatchItem : null;

    private void MarkSelected(MailStatus status)
    {
        var it = SelectedItem();
        if (it is null) return;
        _db.UpsertProcessed(new ProcessedMail(it.Ref.DedupKey, _acct.Username, it.Ref.Subject, it.Ref.FromAddress,
            it.Ref.Date?.ToString("s"), status, it.InvoiceNo, it.FiledPath, DateTime.Now.ToString("s")));
        _grid.SelectedRows[0].Cells["status"].Value = StatusText(status);
        _grid.SelectedRows[0].DefaultCellStyle.BackColor = StatusColor(status);
    }

    private void NotifySelected()
    {
        var it = SelectedItem();
        if (it is null) return;
        if (string.IsNullOrWhiteSpace(it.Ref.FromAddress))
        {
            MessageBox.Show(this, "Keine Absenderadresse bekannt.", "Kunde benachrichtigen",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var cust = _db.GetCustomer(it.Ref.FromAddress);
        string frist = cust?.AcceptsUntil ?? TrackingDb.DefaultAcceptsUntil;
        var tpl = NotificationTemplate.Load();
        var (subject, body) = tpl.Render(
            string.IsNullOrWhiteSpace(_acct.FromName) ? _acct.FromAddress : _acct.FromName,
            it.Ref.Subject, frist);

        var ask = MessageBox.Show(this,
            $"Benachrichtigung an {it.Ref.FromAddress} senden?\r\n\r\nBetreff: {subject}",
            "Kunde benachrichtigen", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (ask != DialogResult.OK) return;

        ReadFieldsIntoAccount();
        RunBackground("Sende Benachrichtigung …", log =>
        {
            var sender = MailBackendFactory.CreateSender(_acct);
            sender.Send(new OutgoingMail
            {
                ToAddress = it.Ref.FromAddress!,
                ToName = it.Ref.FromName,
                Subject = subject,
                BodyText = body,
                IsHtml = false
            }, log);
            _db.MarkInformed(it.Ref.FromAddress!, it.Ref.FromName);
            _db.AddNotification(it.Ref.FromAddress!, it.Ref.DedupKey, NotificationTemplate.Name);
            _db.UpsertProcessed(new ProcessedMail(it.Ref.DedupKey, _acct.Username, it.Ref.Subject, it.Ref.FromAddress,
                it.Ref.Date?.ToString("s"), MailStatus.Notified, it.InvoiceNo, it.FiledPath, DateTime.Now.ToString("s")));
            BeginInvoke(() =>
            {
                if (_grid.SelectedRows.Count > 0)
                {
                    _grid.SelectedRows[0].Cells["status"].Value = StatusText(MailStatus.Notified);
                    _grid.SelectedRows[0].DefaultCellStyle.BackColor = StatusColor(MailStatus.Notified);
                }
                RefreshCustomers();
            });
        });
    }

    // ----------------------------------------------------------------- Kunden-Tab

    private TabPage BuildKundenTab()
    {
        var page = new TabPage("Kunden");
        _custGrid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false
        };
        _custGrid.Columns.Add("email", "E-Mail");
        _custGrid.Columns.Add("name", "Name");
        _custGrid.Columns.Add("informed", "Informiert");
        _custGrid.Columns.Add("response", "Rückmeldung");
        _custGrid.Columns.Add("accepts", "Einfache Rg. akzeptiert");
        _custGrid.Columns.Add("until", "Frist");

        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(8) };
        var btnRefresh = new Button { Text = "Aktualisieren", Width = 120, Height = 28 };
        btnRefresh.Click += (_, _) => RefreshCustomers();
        var btnAccept = new Button { Text = "Rückmeldung: akzeptiert einfache Rg.", Width = 240, Height = 28 };
        btnAccept.Click += (_, _) => SetResponse(true);
        var btnReject = new Button { Text = "Rückmeldung: liefert E-Rechnung", Width = 220, Height = 28 };
        btnReject.Click += (_, _) => SetResponse(false);
        bar.Controls.Add(btnRefresh);
        bar.Controls.Add(btnAccept);
        bar.Controls.Add(btnReject);

        page.Controls.Add(_custGrid);
        page.Controls.Add(bar);
        page.Enter += (_, _) => RefreshCustomers();
        return page;
    }

    private void RefreshCustomers()
    {
        _custGrid.Rows.Clear();
        foreach (var c in _db.ListCustomers())
            _custGrid.Rows.Add(c.Email, c.Name ?? "", c.InformedAt ?? "", c.ResponseAt ?? "",
                c.AcceptsSimple ? "ja" : "nein", c.AcceptsUntil ?? "");
    }

    private void SetResponse(bool acceptsSimple)
    {
        if (_custGrid.SelectedRows.Count == 0) return;
        string email = (string)_custGrid.SelectedRows[0].Cells["email"].Value;
        _db.MarkResponse(email, acceptsSimple);
        RefreshCustomers();
    }

    // ----------------------------------------------------------------- Vorlage-Tab

    private TabPage BuildVorlageTab()
    {
        var page = new TabPage("Vorlage");
        var tpl = NotificationTemplate.Load();

        var top = new Panel { Dock = DockStyle.Top, Height = 70, Padding = new Padding(8) };
        top.Controls.Add(new Label { Text = "Betreff:", AutoSize = true, Location = new Point(8, 10) });
        _tplSubject = new TextBox { Location = new Point(8, 30), Width = 900, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right, Text = tpl.Subject };
        top.Controls.Add(_tplSubject);

        _tplBody = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
            Font = new Font("Segoe UI", 10f),
            Text = tpl.Body
        };

        var hint = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 24,
            Text = "Platzhalter: {Absender}  {Betreff}  {Datum}  {Frist}",
            ForeColor = Color.Gray,
            Padding = new Padding(8, 2, 0, 0)
        };

        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(8) };
        var save = new Button { Text = "Vorlage speichern", Width = 150, Height = 28 };
        save.Click += (_, _) =>
        {
            var t = new NotificationTemplate { Subject = _tplSubject.Text, Body = _tplBody.Text };
            t.Save();
            MessageBox.Show(this, "Vorlage gespeichert.", "Vorlage", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        var reset = new Button { Text = "Standard wiederherstellen", Width = 190, Height = 28 };
        reset.Click += (_, _) => { _tplSubject.Text = NotificationTemplate.DefaultSubject; _tplBody.Text = NotificationTemplate.DefaultBody; };
        bar.Controls.Add(save);
        bar.Controls.Add(reset);

        page.Controls.Add(_tplBody);
        page.Controls.Add(hint);
        page.Controls.Add(bar);
        page.Controls.Add(top);
        return page;
    }

    // ----------------------------------------------------------------- Hintergrund-Helfer

    private void RunBackground(string status, Action<Action<string>> work, Action? onDone = null)
    {
        Log("► " + status);
        Task.Run(() =>
        {
            try { work(Log); }
            catch (Exception ex) { Log("✗ " + ex.Message); }
            finally { if (onDone is not null) BeginInvoke(onDone); }
        });
    }

    private void Log(string line)
    {
        if (_log.InvokeRequired) { _log.BeginInvoke(new Action<string>(Log), line); return; }
        if (_log.TextLength > 0) _log.AppendText(Environment.NewLine);
        _log.AppendText(line);
    }
}
