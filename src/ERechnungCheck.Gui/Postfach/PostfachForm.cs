using ERechnungCheck.Core.Config;
using ERechnungCheck.Gui.Filing;
using Microsoft.Web.WebView2.Core;

namespace ERechnungCheck.Gui.Postfach;

/// <summary>
/// Postfach-Verarbeitung (Stadt Pfungstadt): Konto einrichten, Posteingang abrufen (markierbare
/// Liste), ausgewählte Rechnungen per KoSIT prüfen, ablegen, rot markieren, in einen Postfach-Ordner
/// verschieben; Lieferanten ohne E-Rechnung benachrichtigen und Rückmeldungen in der DB führen.
/// </summary>
public sealed class PostfachForm : Form
{
    private MailAccount _acct = MailAccount.Load();
    private readonly TrackingDb _db = new();
    private readonly ValidationConfig _val = CheckConfig.Load().Validation;
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "erc-postfach", Guid.NewGuid().ToString("N"));
    private readonly PostfachSettings _settings = PostfachSettings.Load();

    private const string NoMove = "(nicht verschieben)";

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

    // Batch
    private NumericUpDown _maxCount = null!;
    private TextBox _batchTarget = null!;
    private ComboBox _moveFolder = null!;
    private bool _populatingFolders;
    private TextBox _log = null!;
    private DataGridView _grid = null!;
    private Button _btnFetch = null!, _btnProcess = null!;
    private SplitContainer _batchSplit = null!;
    private Microsoft.Web.WebView2.WinForms.WebView2 _preview = null!;
    private bool _previewReady;
    private string? _pendingPreview;

    // Lieferanten
    private DataGridView _supGrid = null!;
    private TextBox _fristBox = null!;

    // Vorlage
    private TextBox _tplSubject = null!, _tplBody = null!;

    private TabControl _tabs = null!;

    public PostfachForm()
    {
        Text = "Postfach-Verarbeitung";
        MinimumSize = new Size(860, 580);
        ClientSize = new Size(1040, 700);
        StartPosition = FormStartPosition.CenterParent;
        TrackingDb.DefaultAcceptsUntil = _settings.AcceptsUntil;

        _tabs = new TabControl { Dock = DockStyle.Fill };
        _tabs.TabPages.Add(BuildKontoTab());
        _tabs.TabPages.Add(BuildBatchTab());
        _tabs.TabPages.Add(BuildLieferantenTab());
        _tabs.TabPages.Add(BuildVorlageTab());
        Controls.Add(_tabs);

        Directory.CreateDirectory(_tempDir);
        FormClosing += (_, _) =>
        {
            SaveWindowState();
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
        };

        LoadAccountIntoFields();
        UpdateFieldEnablement();
        ApplySettings();
        _tabs.SelectedIndex = AccountLooksReady() ? 1 : 0; // Batch zuerst, wenn Konto eingerichtet

        Shown += async (_, _) =>
        {
            SetBatchSplitter();
            await InitPreviewAsync();
            if (AccountLooksReady()) LoadMoveFolders(); // Postfach-Ordner automatisch laden
        };
    }

    private bool AccountLooksReady() => _acct.Protocol switch
    {
        MailProtocol.Imap or MailProtocol.Pop3 => !string.IsNullOrWhiteSpace(_acct.Host) && !string.IsNullOrWhiteSpace(_acct.Username),
        MailProtocol.Exchange => !string.IsNullOrWhiteSpace(_acct.Username) && (!string.IsNullOrWhiteSpace(_acct.EwsUrl) || !string.IsNullOrWhiteSpace(_acct.MailboxEmail)),
        MailProtocol.Graph => !string.IsNullOrWhiteSpace(_acct.TenantId) && !string.IsNullOrWhiteSpace(_acct.ClientId) && !string.IsNullOrWhiteSpace(_acct.Mailbox),
        _ => false
    };

    private void ApplySettings()
    {
        if (_settings.Width < MinimumSize.Width || _settings.Height < MinimumSize.Height) return;
        Size = new Size(_settings.Width, _settings.Height);
        if (_settings.HasLocation && Screen.AllScreens.Any(s =>
                s.WorkingArea.IntersectsWith(new Rectangle(_settings.X, _settings.Y, _settings.Width, _settings.Height))))
        {
            StartPosition = FormStartPosition.Manual;
            Location = new Point(_settings.X, _settings.Y);
        }
        if (_settings.Maximized) WindowState = FormWindowState.Maximized;
    }

    private void SaveWindowState()
    {
        _settings.Maximized = WindowState == FormWindowState.Maximized;
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        _settings.Width = b.Width; _settings.Height = b.Height; _settings.X = b.X; _settings.Y = b.Y;
        try { _settings.SplitterDistance = _batchSplit.SplitterDistance; } catch { }
        _settings.Save();
    }

    // ----------------------------------------------------------------- Konto-Tab

    private TabPage BuildKontoTab()
    {
        var page = new TabPage("Konto");
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(12) };
        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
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
        var l = new Label { Text = title, Font = new Font(Font, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 12, 0, 4) };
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
        _batchTarget.Text = FilingStore.LoadBatchRoot() ?? "";

        _moveFolder.Items.Clear();
        _moveFolder.Items.Add(NoMove);
        if (!string.IsNullOrWhiteSpace(_acct.MovedFolder)) { _moveFolder.Items.Add(_acct.MovedFolder); _moveFolder.SelectedItem = _acct.MovedFolder; }
        else _moveFolder.SelectedIndex = 0;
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
    }

    private void OnProtocolChanged()
    {
        UpdateFieldEnablement();
        ApplyDefaultPort();
    }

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
        _host.Enabled = _port.Enabled = _ssl.Enabled = imapPop;
        foreach (var c in new[] { _user, _pass, _domain, _email, _inbox }) c.Enabled = imapPop || p == MailProtocol.Exchange;
        foreach (var c in new[] { _smtpHost, _smtpPort, _fromAddr }) c.Enabled = imapPop;
        _smtpTls.Enabled = imapPop;
        _ewsUrl.Enabled = p == MailProtocol.Exchange;
        foreach (var c in new[] { _tenant, _clientId, _clientSecret, _mailbox }) c.Enabled = p == MailProtocol.Graph;
        if (_moveFolder is not null) _moveFolder.Enabled = p != MailProtocol.Pop3; // POP3 kann nicht verschieben
    }

    private void SaveAccount()
    {
        ReadFieldsIntoAccount();
        _acct.Save();
        if (!string.IsNullOrWhiteSpace(_batchTarget.Text)) FilingStore.SaveBatchRoot(_batchTarget.Text.Trim());
        MessageBox.Show(this,
            "Konto gespeichert unter:\r\n" + MailAccount.DefaultPath +
            "\r\n\r\n(Passwörter DPAPI-verschlüsselt, Windows-Benutzerkontext.)",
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
                {
                    _acct.Save(); // erfolgreich getestetes Konto sichern
                    MessageBox.Show(this, "Verbindung erfolgreich.\r\n\r\n" + detail, "Verbindungstest",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    _tabs.SelectedIndex = 1; // direkt zum Batch-Tab
                }
                else
                    MessageBox.Show(this, "Verbindung fehlgeschlagen:\r\n" + err + "\r\n\r\n" + detail, "Verbindungstest",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
            });
        });
    }

    // ----------------------------------------------------------------- Batch-Tab

    private TabPage BuildBatchTab()
    {
        var page = new TabPage("Batch");

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 84, Padding = new Padding(8), WrapContents = true };
        top.Controls.Add(new Label { Text = "Max. Mails:", AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
        _maxCount = new NumericUpDown { Minimum = 1, Maximum = 1000, Value = 50, Width = 70 };
        top.Controls.Add(_maxCount);
        _btnFetch = new Button { Text = "Abrufen", Width = 110, Height = 28, Margin = new Padding(12, 3, 3, 3) };
        _btnFetch.Click += (_, _) => DoFetch();
        top.Controls.Add(_btnFetch);
        _btnProcess = new Button { Text = "Verarbeiten", Width = 120, Height = 28, Margin = new Padding(3, 3, 3, 3) };
        _btnProcess.Click += (_, _) => DoProcess();
        top.Controls.Add(_btnProcess);

        top.Controls.Add(new Label { Text = "Datei-Zielordner:", AutoSize = true, Margin = new Padding(16, 8, 3, 3) });
        _batchTarget = new TextBox { Width = 300 };
        top.Controls.Add(_batchTarget);
        var browse = new Button { Text = "…", Width = 32 };
        browse.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { Description = "Zielordner für abgelegte Rechnungen" };
            if (!string.IsNullOrWhiteSpace(_batchTarget.Text) && Directory.Exists(_batchTarget.Text)) d.SelectedPath = _batchTarget.Text;
            if (d.ShowDialog(this) == DialogResult.OK) { _batchTarget.Text = d.SelectedPath; FilingStore.SaveBatchRoot(d.SelectedPath); }
        };
        top.Controls.Add(browse);

        top.Controls.Add(new Label { Text = "Verschieben nach:", AutoSize = true, Margin = new Padding(16, 8, 3, 3) });
        _moveFolder = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 360, DropDownWidth = 520 };
        _moveFolder.Items.Add(NoMove);
        _moveFolder.SelectedIndex = 0;
        _moveFolder.SelectedIndexChanged += (_, _) =>
        {
            if (_loading || _populatingFolders) return;
            string sel = _moveFolder.SelectedItem?.ToString() ?? NoMove;
            _acct.MovedFolder = sel == NoMove ? "" : sel;
            _acct.Save(); // Auswahl sofort speichern
        };
        top.Controls.Add(_moveFolder);
        var btnFolders = new Button { Text = "↻", Width = 30, Height = 24, Margin = new Padding(2, 3, 3, 3) };
        btnFolders.Click += (_, _) => LoadMoveFolders();
        top.Controls.Add(btnFolders);

        _grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false
        };
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "sel", HeaderText = "✓", Width = 40, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, FillWeight = 1 });
        _grid.Columns.Add("status", "Status");
        _grid.Columns.Add("subject", "Betreff");
        _grid.Columns.Add("from", "Von");
        _grid.Columns.Add("invno", "Rg-Nr.");
        _grid.Columns.Add("filed", "Abgelegt");
        _grid.Columns.Add("note", "Hinweis");
        foreach (DataGridViewColumn c in _grid.Columns) if (c.Name != "sel") c.ReadOnly = true;
        _grid.CurrentCellDirtyStateChanged += (_, _) => { if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        _grid.SelectionChanged += (_, _) => PreviewCurrent();

        _batchSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterWidth = 6 };
        var previewBar = new Label { Dock = DockStyle.Top, Height = 24, Text = "Vorschau (Anhang)", Padding = new Padding(6, 4, 0, 0), ForeColor = Color.Gray };
        _preview = new Microsoft.Web.WebView2.WinForms.WebView2 { Dock = DockStyle.Fill };
        _batchSplit.Panel1.Controls.Add(_grid);
        _batchSplit.Panel2.Controls.Add(_preview);
        _batchSplit.Panel2.Controls.Add(previewBar);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(8) };
        var btnAll = new Button { Text = "Alle prüfbaren markieren", Width = 180, Height = 28 };
        btnAll.Click += (_, _) => SetAllChecks(true);
        var btnNone = new Button { Text = "Keine", Width = 70, Height = 28 };
        btnNone.Click += (_, _) => SetAllChecks(false);
        var btnManual = new Button { Text = "Als manuell erledigt", Width = 150, Height = 28 };
        btnManual.Click += (_, _) => MarkCurrent(MailStatus.Manual);
        var btnNotify = new Button { Text = "Lieferant benachrichtigen", Width = 180, Height = 28 };
        btnNotify.Click += (_, _) => NotifySupplier();
        actions.Controls.Add(btnAll);
        actions.Controls.Add(btnNone);
        actions.Controls.Add(btnManual);
        actions.Controls.Add(btnNotify);

        _log = new TextBox
        {
            Dock = DockStyle.Bottom,
            Height = 140,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 8.5f),
            BackColor = Color.FromArgb(248, 248, 248)
        };

        page.Controls.Add(_batchSplit);
        page.Controls.Add(actions);
        page.Controls.Add(_log);
        page.Controls.Add(top);
        return page;
    }

    private void DoFetch()
    {
        ReadFieldsIntoAccount();
        if (!string.IsNullOrWhiteSpace(_batchTarget.Text)) FilingStore.SaveBatchRoot(_batchTarget.Text.Trim());
        _grid.Rows.Clear();
        _btnFetch.Enabled = _btnProcess.Enabled = false;
        int max = (int)_maxCount.Value;

        Task.Run(() =>
        {
            try
            {
                var proc = new BatchProcessor(_acct, _db, _val, _tempDir);
                var items = proc.Fetch(max, out var folders, Log);
                BeginInvoke(() => { PopulateMoveFolders(folders); FillGridFromScan(items); });
            }
            catch (Exception ex)
            {
                Log("✗ " + ex.Message);
                BeginInvoke(() => MessageBox.Show(this, ex.Message, "Abrufen", MessageBoxButtons.OK, MessageBoxIcon.Error));
            }
            finally { BeginInvoke(() => { _btnFetch.Enabled = _btnProcess.Enabled = true; }); }
        });
    }

    private void PopulateMoveFolders(IEnumerable<string> folders)
    {
        _populatingFolders = true;
        try
        {
            string? cur = _moveFolder.SelectedItem?.ToString();
            if (string.IsNullOrEmpty(cur) || cur == NoMove)
                cur = string.IsNullOrWhiteSpace(_acct.MovedFolder) ? NoMove : _acct.MovedFolder;

            _moveFolder.Items.Clear();
            _moveFolder.Items.Add(NoMove);
            foreach (var f in folders) _moveFolder.Items.Add(f);
            _moveFolder.SelectedItem = _moveFolder.Items.Contains(cur) ? cur : NoMove;
        }
        finally { _populatingFolders = false; }
    }

    /// <summary>Liest die Ordnerstruktur des Postfachs aus und befüllt das Verschieben-Dropdown.</summary>
    private void LoadMoveFolders()
    {
        ReadFieldsIntoAccount();
        if (_acct.Protocol == MailProtocol.Pop3) return; // POP3: keine Ordner
        Task.Run(() =>
        {
            try
            {
                using var store = MailBackendFactory.CreateStore(_acct);
                store.Connect(_ => { });
                var folders = store.ListFolders(_ => { });
                BeginInvoke(() => PopulateMoveFolders(folders));
            }
            catch (Exception ex) { Log("Ordnerliste: " + ex.Message); }
        });
    }

    private void FillGridFromScan(List<BatchProcessor.ScanItem> items)
    {
        _grid.Rows.Clear();
        foreach (var it in items)
        {
            int idx = _grid.Rows.Add(it.HasEInvoice, StatusText(it.Status), it.Ref.Subject ?? "",
                it.Ref.FromAddress ?? "", it.InvoiceNo ?? "", "", it.Note ?? "");
            var row = _grid.Rows[idx];
            row.Tag = it;
            row.Cells["sel"].ReadOnly = !it.HasEInvoice;           // keine E-Rechnung -> Haken gesperrt (inaktiv)
            row.DefaultCellStyle.BackColor = StatusColor(it.Status);
        }
        Log($"{items.Count} Mail(s) gelistet. Prüfbare sind markiert – Verarbeiten arbeitet die Markierten ab.");
    }

    private void SetAllChecks(bool on)
    {
        foreach (DataGridViewRow row in _grid.Rows)
            if (row.Tag is BatchProcessor.ScanItem it && it.HasEInvoice)
                row.Cells["sel"].Value = on;
    }

    private void DoProcess()
    {
        ReadFieldsIntoAccount();
        string moveSel = _moveFolder.SelectedItem?.ToString() ?? NoMove;
        _acct.MovedFolder = moveSel == NoMove ? "" : moveSel;
        _acct.Save();
        if (!string.IsNullOrWhiteSpace(_batchTarget.Text)) FilingStore.SaveBatchRoot(_batchTarget.Text.Trim());

        _grid.EndEdit();
        var selected = new List<BatchProcessor.ScanItem>();
        foreach (DataGridViewRow row in _grid.Rows)
            if (row.Tag is BatchProcessor.ScanItem it && it.HasEInvoice && row.Cells["sel"].Value is true)
                selected.Add(it);

        if (selected.Count == 0)
        {
            MessageBox.Show(this, "Keine prüfbaren Mails markiert.", "Verarbeiten",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string? fileTarget = string.IsNullOrWhiteSpace(_batchTarget.Text) ? null : _batchTarget.Text.Trim();
        string? move = string.IsNullOrWhiteSpace(_acct.MovedFolder) ? null : _acct.MovedFolder;
        _btnFetch.Enabled = _btnProcess.Enabled = false;

        Task.Run(() =>
        {
            try { new BatchProcessor(_acct, _db, _val, _tempDir).Process(selected, fileTarget, move, Log); }
            catch (Exception ex) { Log("✗ " + ex.Message); }
            finally
            {
                BeginInvoke(() =>
                {
                    UpdateGridAfterProcess();
                    _btnFetch.Enabled = _btnProcess.Enabled = true;
                    RefreshSuppliers();
                });
            }
        });
    }

    private void UpdateGridAfterProcess()
    {
        foreach (DataGridViewRow row in _grid.Rows)
            if (row.Tag is BatchProcessor.ScanItem it)
            {
                row.Cells["status"].Value = StatusText(it.Status);
                row.Cells["filed"].Value = it.FiledPath ?? "";
                row.Cells["note"].Value = it.Note ?? "";
                row.DefaultCellStyle.BackColor = StatusColor(it.Status);
            }
    }

    private static string StatusText(MailStatus s) => s switch
    {
        MailStatus.New => "bereit",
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

    private BatchProcessor.ScanItem? CurrentItem()
        => _grid.CurrentRow?.Tag as BatchProcessor.ScanItem;

    private void MarkCurrent(MailStatus status)
    {
        var it = CurrentItem();
        if (it is null || _grid.CurrentRow is null) return;
        it.Status = status;
        _db.UpsertProcessed(new ProcessedMail(it.Ref.DedupKey, _acct.Username, it.Ref.Subject, it.Ref.FromAddress,
            it.Ref.Date?.ToString("s"), status, it.InvoiceNo, it.FiledPath, DateTime.Now.ToString("s")));
        _grid.CurrentRow.Cells["status"].Value = StatusText(status);
        _grid.CurrentRow.DefaultCellStyle.BackColor = StatusColor(status);
    }

    private void NotifySupplier()
    {
        var it = CurrentItem();
        if (it is null) return;
        if (string.IsNullOrWhiteSpace(it.Ref.FromAddress))
        {
            MessageBox.Show(this, "Keine Absenderadresse bekannt.", "Lieferant benachrichtigen",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var sup = _db.GetCustomer(it.Ref.FromAddress);
        string frist = sup?.AcceptsUntil ?? TrackingDb.DefaultAcceptsUntil;
        var tpl = NotificationTemplate.Load();
        var (subject, body) = tpl.Render(
            string.IsNullOrWhiteSpace(_acct.FromName) ? _acct.FromAddress : _acct.FromName, it.Ref.Subject, frist);

        var ask = MessageBox.Show(this,
            $"Benachrichtigung an {it.Ref.FromAddress} senden?\r\n\r\nBetreff: {subject}",
            "Lieferant benachrichtigen", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (ask != DialogResult.OK) return;

        ReadFieldsIntoAccount();
        var row = _grid.CurrentRow;
        Task.Run(() =>
        {
            try
            {
                var sender = MailBackendFactory.CreateSender(_acct);
                sender.Send(new OutgoingMail
                {
                    ToAddress = it.Ref.FromAddress!,
                    ToName = it.Ref.FromName,
                    Subject = subject,
                    BodyText = body,
                    IsHtml = false
                }, Log);
                _db.MarkInformed(it.Ref.FromAddress!, it.Ref.FromName);
                _db.AddNotification(it.Ref.FromAddress!, it.Ref.DedupKey, NotificationTemplate.Name);
                _db.UpsertProcessed(new ProcessedMail(it.Ref.DedupKey, _acct.Username, it.Ref.Subject, it.Ref.FromAddress,
                    it.Ref.Date?.ToString("s"), MailStatus.Notified, it.InvoiceNo, it.FiledPath, DateTime.Now.ToString("s")));
                it.Status = MailStatus.Notified;
                BeginInvoke(() =>
                {
                    if (row is not null) { row.Cells["status"].Value = StatusText(MailStatus.Notified); row.DefaultCellStyle.BackColor = StatusColor(MailStatus.Notified); }
                    RefreshSuppliers();
                });
            }
            catch (Exception ex)
            {
                Log("✗ " + ex.Message);
                BeginInvoke(() => MessageBox.Show(this, ex.Message, "Lieferant benachrichtigen", MessageBoxButtons.OK, MessageBoxIcon.Error));
            }
        });
    }

    // ----------------------------------------------------------------- Lieferanten-Tab

    private TabPage BuildLieferantenTab()
    {
        var page = new TabPage("Lieferanten");
        _supGrid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false
        };
        _supGrid.Columns.Add("email", "E-Mail");
        _supGrid.Columns.Add("name", "Name");
        _supGrid.Columns.Add("informed", "Informiert");
        _supGrid.Columns.Add("response", "Rückmeldung");
        _supGrid.Columns.Add("accepts", "Einfache Rg. akzeptiert");
        _supGrid.Columns.Add("until", "Frist");

        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(8) };
        var btnRefresh = new Button { Text = "Aktualisieren", Width = 120, Height = 28 };
        btnRefresh.Click += (_, _) => RefreshSuppliers();
        var btnAccept = new Button { Text = "Rückmeldung: akzeptiert einfache Rg.", Width = 240, Height = 28 };
        btnAccept.Click += (_, _) => SetResponse(true);
        var btnReject = new Button { Text = "Rückmeldung: liefert E-Rechnung", Width = 220, Height = 28 };
        btnReject.Click += (_, _) => SetResponse(false);
        bar.Controls.Add(btnRefresh);
        bar.Controls.Add(btnAccept);
        bar.Controls.Add(btnReject);

        var fristBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(8, 6, 8, 2) };
        fristBar.Controls.Add(new Label { Text = "Standard-Frist (einfache Rg. bis, JJJJ-MM-TT):", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
        _fristBox = new TextBox { Width = 120, Text = _settings.AcceptsUntil };
        fristBar.Controls.Add(_fristBox);
        var fristSave = new Button { Text = "Übernehmen", Width = 110, Height = 26 };
        fristSave.Click += (_, _) =>
        {
            _settings.AcceptsUntil = _fristBox.Text.Trim();
            _settings.Save();
            TrackingDb.DefaultAcceptsUntil = _settings.AcceptsUntil;
            MessageBox.Show(this, "Frist übernommen (gilt für neue Einträge und die Vorlage).", "Frist",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        fristBar.Controls.Add(fristSave);

        page.Controls.Add(_supGrid);
        page.Controls.Add(bar);
        page.Controls.Add(fristBar);
        page.Enter += (_, _) => RefreshSuppliers();
        return page;
    }

    private void RefreshSuppliers()
    {
        _supGrid.Rows.Clear();
        foreach (var c in _db.ListCustomers())
            _supGrid.Rows.Add(c.Email, c.Name ?? "", c.InformedAt ?? "", c.ResponseAt ?? "",
                c.AcceptsSimple ? "ja" : "nein", c.AcceptsUntil ?? "");
    }

    private void SetResponse(bool acceptsSimple)
    {
        if (_supGrid.CurrentRow?.Cells["email"].Value is not string email || string.IsNullOrWhiteSpace(email)) return;
        _db.MarkResponse(email, acceptsSimple);
        RefreshSuppliers();
    }

    // ----------------------------------------------------------------- Vorlage-Tab

    private TabPage BuildVorlageTab()
    {
        var page = new TabPage("Vorlage");
        var tpl = NotificationTemplate.Load();

        var top = new Panel { Dock = DockStyle.Top, Height = 70, Padding = new Padding(8) };
        top.Controls.Add(new Label { Text = "Betreff:", AutoSize = true, Location = new Point(8, 10) });
        _tplSubject = new TextBox { Location = new Point(8, 30), Width = 940, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right, Text = tpl.Subject };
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
            new NotificationTemplate { Subject = _tplSubject.Text, Body = _tplBody.Text }.Save();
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

    // ----------------------------------------------------------------- Vorschau

    private void SetBatchSplitter()
    {
        try
        {
            int w = _batchSplit.Width;
            if (w < 640) return; // zu schmal – Standard behalten
            // Erst Distanz setzen (Panel2MinSize noch Default), dann MinSize anheben.
            int desired = _settings.SplitterDistance > 0 ? _settings.SplitterDistance : w - 440;
            _batchSplit.SplitterDistance = Math.Clamp(desired, 240, w - 260);
            _batchSplit.Panel2MinSize = 260;
        }
        catch { /* Standard behalten */ }
    }

    private async Task InitPreviewAsync()
    {
        try
        {
            string udf = Path.Combine(CheckConfig.AppDir, "WebView2");
            Directory.CreateDirectory(udf);
            var env = await CoreWebView2Environment.CreateAsync(null, udf);
            await _preview.EnsureCoreWebView2Async(env);
            _previewReady = true;
            if (_pendingPreview is not null) { NavigatePreview(_pendingPreview); _pendingPreview = null; }
        }
        catch (Exception ex) { Log("Vorschau (WebView2) nicht verfügbar: " + ex.Message); }
    }

    private void PreviewCurrent()
    {
        var it = CurrentItem();
        if (it?.FileToStore is { } f && File.Exists(f)) NavigatePreview(f);
    }

    private void NavigatePreview(string path)
    {
        if (!_previewReady || _preview.CoreWebView2 is null) { _pendingPreview = path; return; }
        try { _preview.CoreWebView2.Navigate(new Uri(Path.GetFullPath(path)).AbsoluteUri); }
        catch (Exception ex) { Log("Vorschau fehlgeschlagen: " + ex.Message); }
    }

    // ----------------------------------------------------------------- Log

    private void Log(string line)
    {
        if (_log.InvokeRequired) { _log.BeginInvoke(new Action<string>(Log), line); return; }
        if (_log.TextLength > 0) _log.AppendText(Environment.NewLine);
        _log.AppendText(line);
    }
}
