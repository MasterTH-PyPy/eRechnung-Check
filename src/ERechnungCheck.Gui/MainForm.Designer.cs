namespace ERechnungCheck.Gui;

partial class MainForm
{
    private System.ComponentModel.IContainer components = null;

    private Panel topBar;
    private Button btnOpen;
    private Button btnCheck;
    private Button btnSetup;
    private Label lblValidatorStatus;

    private StatusStrip statusStrip;
    private ToolStripStatusLabel lblStatus;
    private ToolStripDropDownButton btnLocalSource;
    private ToolStripMenuItem miLocalZip;
    private ToolStripMenuItem miLocalFolder;

    private SplitContainer split;

    private TableLayoutPanel leftLayout;
    private Label lblDropHint;
    private Label lblResult;
    private Label lblInfo;
    private TextBox txtMessages;
    private TextBox txtLog;

    private Panel previewBar;
    private Label lblFile;
    private Button btnExternal;
    private Microsoft.Web.WebView2.WinForms.WebView2 preview;

    private ToolTip tip;

    protected override void Dispose(bool disposing)
    {
        if (disposing && components != null) components.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        tip = new ToolTip(components);

        topBar = new Panel();
        btnOpen = new Button();
        btnCheck = new Button();
        btnSetup = new Button();
        lblValidatorStatus = new Label();

        statusStrip = new StatusStrip();
        lblStatus = new ToolStripStatusLabel();
        btnLocalSource = new ToolStripDropDownButton();
        miLocalZip = new ToolStripMenuItem();
        miLocalFolder = new ToolStripMenuItem();

        split = new SplitContainer();
        leftLayout = new TableLayoutPanel();
        lblDropHint = new Label();
        lblResult = new Label();
        lblInfo = new Label();
        txtMessages = new TextBox();
        txtLog = new TextBox();

        previewBar = new Panel();
        lblFile = new Label();
        btnExternal = new Button();
        preview = new Microsoft.Web.WebView2.WinForms.WebView2();

        ((System.ComponentModel.ISupportInitialize)split).BeginInit();
        split.Panel1.SuspendLayout();
        split.Panel2.SuspendLayout();
        split.SuspendLayout();
        ((System.ComponentModel.ISupportInitialize)preview).BeginInit();
        topBar.SuspendLayout();
        leftLayout.SuspendLayout();
        previewBar.SuspendLayout();
        SuspendLayout();

        // --- topBar ---
        topBar.Dock = DockStyle.Top;
        topBar.Height = 48;
        topBar.Padding = new Padding(8, 8, 8, 8);
        topBar.Controls.Add(lblValidatorStatus);
        topBar.Controls.Add(btnSetup);
        topBar.Controls.Add(btnCheck);
        topBar.Controls.Add(btnOpen);

        btnOpen.Text = "Datei öffnen…";
        btnOpen.Location = new Point(8, 9);
        btnOpen.Size = new Size(120, 30);
        btnOpen.Click += BtnOpen_Click;

        btnCheck.Text = "Prüfen";
        btnCheck.Location = new Point(134, 9);
        btnCheck.Size = new Size(90, 30);
        btnCheck.Click += BtnCheck_Click;

        btnSetup.Text = "KoSIT herunterladen";
        btnSetup.Location = new Point(230, 9);
        btnSetup.Size = new Size(170, 30);
        btnSetup.Click += BtnSetup_Click;

        lblValidatorStatus.AutoSize = true;
        lblValidatorStatus.Location = new Point(412, 16);
        lblValidatorStatus.Text = "Validator-Status";

        // --- statusStrip ---
        lblStatus.Spring = true;
        lblStatus.TextAlign = ContentAlignment.MiddleLeft;
        lblStatus.Text = "Bereit.";
        statusStrip.Items.Add(lblStatus);
        statusStrip.Items.Add(btnLocalSource);

        btnLocalSource.Alignment = ToolStripItemAlignment.Right;
        btnLocalSource.DisplayStyle = ToolStripItemDisplayStyle.Text;
        btnLocalSource.Text = "Lokale Quelle…";
        btnLocalSource.ToolTipText =
            "Für Installationen ohne Internet: Validator + Konfiguration (und optional Java)\r\n" +
            "aus einer lokalen ZIP-Datei oder einem Ordner einrichten.";
        miLocalZip.Text = "ZIP-Datei wählen…";
        miLocalFolder.Text = "Ordner wählen…";
        miLocalZip.Click += MiLocalZip_Click;
        miLocalFolder.Click += MiLocalFolder_Click;
        btnLocalSource.DropDownItems.Add(miLocalZip);
        btnLocalSource.DropDownItems.Add(miLocalFolder);

        // --- split ---
        split.Dock = DockStyle.Fill;
        split.Orientation = Orientation.Vertical;
        split.SplitterWidth = 6;
        // Panel-MinSizes und SplitterDistance werden erst in MainForm.Shown gesetzt,
        // da der SplitContainer bei EndInit noch seine Default-Breite hat.

        // --- left (Panel1): Ergebnis ---
        split.Panel1.Controls.Add(leftLayout);

        leftLayout.Dock = DockStyle.Fill;
        leftLayout.Padding = new Padding(10);
        leftLayout.ColumnCount = 1;
        leftLayout.RowCount = 5;
        leftLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46f));     // Drop-Hinweis
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56f));     // Ergebnis-Banner
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46f));     // Info
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));     // Meldungen
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 140f));    // Log
        leftLayout.Controls.Add(lblDropHint, 0, 0);
        leftLayout.Controls.Add(lblResult, 0, 1);
        leftLayout.Controls.Add(lblInfo, 0, 2);
        leftLayout.Controls.Add(txtMessages, 0, 3);
        leftLayout.Controls.Add(txtLog, 0, 4);

        lblDropHint.AutoSize = false;
        lblDropHint.Dock = DockStyle.Fill;
        lblDropHint.Height = 46;
        lblDropHint.TextAlign = ContentAlignment.MiddleCenter;
        lblDropHint.BorderStyle = BorderStyle.FixedSingle;
        lblDropHint.ForeColor = Color.FromArgb(90, 90, 90);
        lblDropHint.Text = "⬇  PDF, XRechnung-XML, EML/MSG oder Outlook-Mail hierher ziehen";

        lblResult.AutoSize = false;
        lblResult.Dock = DockStyle.Fill;
        lblResult.Height = 54;
        lblResult.Font = new Font(Font.FontFamily, 15f, FontStyle.Bold);
        lblResult.TextAlign = ContentAlignment.MiddleLeft;
        lblResult.Text = "";

        lblInfo.AutoSize = false;
        lblInfo.Dock = DockStyle.Fill;
        lblInfo.Height = 44;
        lblInfo.TextAlign = ContentAlignment.MiddleLeft;
        lblInfo.ForeColor = Color.FromArgb(40, 40, 40);
        lblInfo.Text = "";

        txtMessages.Dock = DockStyle.Fill;
        txtMessages.Multiline = true;
        txtMessages.ReadOnly = true;
        txtMessages.WordWrap = true;
        txtMessages.ScrollBars = ScrollBars.Vertical;
        txtMessages.BackColor = Color.White;
        txtMessages.Font = new Font("Consolas", 9f);

        txtLog.Dock = DockStyle.Fill;
        txtLog.Multiline = true;
        txtLog.ReadOnly = true;
        txtLog.ScrollBars = ScrollBars.Vertical;
        txtLog.BackColor = Color.FromArgb(248, 248, 248);
        txtLog.Font = new Font("Consolas", 8.5f);

        // --- right (Panel2): Vorschau ---
        // Gleichmaessiger Rand, damit die Vorschau nicht am Fensterrand "klebt".
        split.Panel2.Padding = new Padding(8);
        split.Panel2.Controls.Add(preview);
        split.Panel2.Controls.Add(previewBar);

        previewBar.Dock = DockStyle.Top;
        previewBar.Height = 34;
        previewBar.Padding = new Padding(6, 4, 6, 4);
        previewBar.Controls.Add(lblFile);
        previewBar.Controls.Add(btnExternal);

        lblFile.Dock = DockStyle.Fill;
        lblFile.TextAlign = ContentAlignment.MiddleLeft;
        lblFile.Text = "Keine Datei geladen";

        btnExternal.Dock = DockStyle.Right;
        btnExternal.Width = 150;
        btnExternal.Text = "Im Standard-Viewer";
        btnExternal.Click += BtnExternal_Click;

        preview.Dock = DockStyle.Fill;

        // --- Form ---
        AutoScaleMode = AutoScaleMode.Font;
        ClientSize = new Size(1180, 760);
        MinimumSize = new Size(900, 560);
        Controls.Add(split);
        Controls.Add(topBar);
        Controls.Add(statusStrip);
        Text = "eRechnung-Checker";
        AllowDrop = true;

        ((System.ComponentModel.ISupportInitialize)split).EndInit();
        split.Panel1.ResumeLayout(false);
        split.Panel2.ResumeLayout(false);
        split.ResumeLayout(false);
        ((System.ComponentModel.ISupportInitialize)preview).EndInit();
        topBar.ResumeLayout(false);
        topBar.PerformLayout();
        leftLayout.ResumeLayout(false);
        leftLayout.PerformLayout();
        previewBar.ResumeLayout(false);
        ResumeLayout(false);
        PerformLayout();
    }
}
