using System.Reflection;
using ERechnungCheck.Core.Model;
using ERechnungCheck.Core.Pdf;
using ERechnungCheck.Gui.Filing;

namespace ERechnungCheck.Gui;

// Kundenspezifische Erweiterung (Stadt Pfungstadt): Fenster-Icon + "Ablegen"-Button.
// Haengt sich ueber den OnLoad-Override selbst ein, damit die gemeinsamen Dateien
// (MainForm.cs / MainForm.Designer.cs) unveraendert bleiben.
public partial class MainForm
{
    private Button? _btnFile;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        LoadCustomerIcon();
        InitFilingButton();
        InitPostfachButton();
    }

    private void LoadCustomerIcon()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            string? res = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("app.ico", StringComparison.OrdinalIgnoreCase));
            if (res is not null)
            {
                using var s = asm.GetManifestResourceStream(res);
                if (s is not null) { Icon = new Icon(s); return; }
            }
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch { /* ohne Icon weiter */ }
    }

    private void InitFilingButton()
    {
        _btnFile = new Button
        {
            Text = "Ablegen ▾",
            Size = new Size(130, 30),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        _btnFile.Location = new Point(topBar.Width - _btnFile.Width - 8, 9);
        _btnFile.Click += (_, _) => ShowFilingMenu();
        topBar.Controls.Add(_btnFile);
        _btnFile.BringToFront();
        tip.SetToolTip(_btnFile,
            "Legt die aktuell geladene Datei in einen Unterordner des eingestellten\r\n" +
            "Netzlaufwerk-Ordners ab. Ohne Pfad: „Pfad einstellen…“.");
    }

    private void ShowFilingMenu()
    {
        var menu = new ContextMenuStrip();
        string? root = FilingStore.LoadRoot();

        if (string.IsNullOrWhiteSpace(root))
        {
            AddSetPathItem(menu);
        }
        else if (!Directory.Exists(root))
        {
            menu.Items.Add(new ToolStripMenuItem("Pfad nicht erreichbar:") { Enabled = false });
            menu.Items.Add(new ToolStripMenuItem(root) { Enabled = false });
            menu.Items.Add(new ToolStripSeparator());
            AddSetPathItem(menu);
        }
        else
        {
            try
            {
                var dirs = Directory.EnumerateDirectories(root)
                    .OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
                if (dirs.Count == 0)
                    menu.Items.Add(new ToolStripMenuItem("(keine Unterordner)") { Enabled = false });
                else
                    foreach (var d in dirs) menu.Items.Add(BuildFolderItem(d));
            }
            catch (Exception ex)
            {
                menu.Items.Add(new ToolStripMenuItem("Fehler: " + ex.Message) { Enabled = false });
            }
            menu.Items.Add(new ToolStripSeparator());
            AddSetPathItem(menu);
        }

        if (_btnFile is not null)
            menu.Show(_btnFile, new Point(0, _btnFile.Height));
    }

    private void AddSetPathItem(ContextMenuStrip menu)
    {
        var set = new ToolStripMenuItem("Pfad einstellen…");
        set.Click += (_, _) => SetFilingPath();
        menu.Items.Add(set);
    }

    /// <summary>Baut einen Menuepunkt fuer einen Ordner; Unterordner werden als Baum (Submenue) lazy erzeugt.</summary>
    private ToolStripMenuItem BuildFolderItem(string dir)
    {
        var item = new ToolStripMenuItem(Path.GetFileName(dir));
        if (!SafeHasSubdirs(dir))
        {
            item.Click += (_, _) => FileCurrentInto(dir);
            return item;
        }

        item.DropDownItems.Add(new ToolStripMenuItem("…")); // Platzhalter fuer den Aufklapp-Pfeil
        bool built = false;
        item.DropDownOpening += (_, _) =>
        {
            if (built) return;
            built = true;
            item.DropDownItems.Clear();

            var here = new ToolStripMenuItem("» Hier ablegen");
            here.Click += (_, _) => FileCurrentInto(dir);
            item.DropDownItems.Add(here);
            item.DropDownItems.Add(new ToolStripSeparator());

            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir)
                             .OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                    item.DropDownItems.Add(BuildFolderItem(sub));
            }
            catch (Exception ex)
            {
                item.DropDownItems.Add(new ToolStripMenuItem("Fehler: " + ex.Message) { Enabled = false });
            }
        };
        return item;
    }

    private static bool SafeHasSubdirs(string dir)
    {
        try { return Directory.EnumerateDirectories(dir).Any(); }
        catch { return false; }
    }

    private void SetFilingPath()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Basis-Ordner (Netzlaufwerk) für die Rechnungsablage wählen"
        };
        var cur = FilingStore.LoadRoot();
        if (!string.IsNullOrWhiteSpace(cur) && Directory.Exists(cur)) dlg.SelectedPath = cur;
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            FilingStore.SaveRoot(dlg.SelectedPath);
            Log("Ablage-Pfad gesetzt: " + dlg.SelectedPath);
            SetStatus("Ablage-Pfad: " + dlg.SelectedPath);
        }
    }

    private void FileCurrentInto(string targetDir)
    {
        if (string.IsNullOrWhiteSpace(_currentFilePath) || !File.Exists(_currentFilePath))
        {
            MessageBox.Show(this, "Es ist keine Datei geladen, die abgelegt werden könnte.",
                "Nichts abzulegen", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try
        {
            string src = _currentFilePath!;
            string ext = Path.GetExtension(src);

            // Vorschlag: Rechnungsnummer aus der E-Rechnung, sonst der Original-Dateiname.
            string suggestion = SuggestBaseName(src);
            string? chosen = PromptFileName(suggestion, ext, targetDir);
            if (chosen is null) return; // abgebrochen

            string name = chosen + ext;
            string dest = Path.Combine(targetDir, name);
            if (File.Exists(dest))
            {
                var ask = MessageBox.Show(this,
                    $"„{name}“ existiert dort bereits.\r\nÜberschreiben? (Nein = mit Nummer anlegen)",
                    "Datei vorhanden", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (ask == DialogResult.Cancel) return;
                if (ask == DialogResult.No) dest = UniqueDest(targetDir, name);
            }
            File.Copy(src, dest, overwrite: File.Exists(dest));
            Log("✓ Abgelegt: " + dest);
            SetStatus("Abgelegt in: " + targetDir);
        }
        catch (Exception ex)
        {
            Log("✗ Ablegen fehlgeschlagen: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Ablegen fehlgeschlagen", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>Schlaegt einen Dateinamen (ohne Endung) vor: Rechnungsnummer, sonst Original-Dateiname.</summary>
    private static string SuggestBaseName(string file)
    {
        string? invoiceNo = DetectInvoiceNumber(file);
        string baseName = string.IsNullOrWhiteSpace(invoiceNo)
            ? Path.GetFileNameWithoutExtension(file)
            : "Rechnung_" + invoiceNo;
        foreach (var c in Path.GetInvalidFileNameChars()) baseName = baseName.Replace(c, '_');
        return baseName.Trim();
    }

    /// <summary>Liest die Rechnungsnummer (BT-1) aus der E-Rechnung – aus XML direkt bzw. aus dem PDF-XML.</summary>
    private static string? DetectInvoiceNumber(string file)
    {
        try
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            string? xml = null;
            if (ext == ".xml")
                xml = File.ReadAllText(file);
            else if (ext == ".pdf")
            {
                var r = EmbeddedXml.Extract(file);
                if (r.Found) xml = r.Xml;
            }
            return EInvoiceInfo.Inspect(xml)?.InvoiceNumber;
        }
        catch { return null; }
    }

    /// <summary>Kleiner Dialog zum Bestaetigen/Anpassen des Dateinamens (Endung bleibt fix).</summary>
    private string? PromptFileName(string suggestion, string ext, string targetDir)
    {
        using var dlg = new Form
        {
            Text = "Ablegen als",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            ClientSize = new Size(460, 150),
            ShowInTaskbar = false
        };

        var lblTarget = new Label
        {
            Dock = DockStyle.Top,
            Height = 36,
            Padding = new Padding(10, 10, 10, 0),
            AutoEllipsis = true,
            Text = "Zielordner: " + targetDir
        };
        var lbl = new Label
        {
            Dock = DockStyle.Top,
            Height = 22,
            Padding = new Padding(10, 4, 10, 0),
            Text = "Dateiname (Endung " + ext + " bleibt):"
        };
        var tb = new TextBox
        {
            Dock = DockStyle.Top,
            Margin = new Padding(10),
            Text = suggestion
        };
        // etwas Luft um die TextBox
        var tbHost = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(10, 2, 10, 2) };
        tb.Dock = DockStyle.Fill;
        tbHost.Controls.Add(tb);

        var ok = new Button { Text = "Ablegen", DialogResult = DialogResult.OK, Dock = DockStyle.Right, Width = 100 };
        var cancel = new Button { Text = "Abbrechen", DialogResult = DialogResult.Cancel, Dock = DockStyle.Right, Width = 100 };
        var bar = new Panel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(8) };
        bar.Controls.Add(cancel);
        bar.Controls.Add(ok);

        dlg.Controls.Add(tbHost);
        dlg.Controls.Add(lbl);
        dlg.Controls.Add(lblTarget);
        dlg.Controls.Add(bar);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;

        dlg.Shown += (_, _) => { tb.Focus(); tb.SelectAll(); };

        if (dlg.ShowDialog(this) != DialogResult.OK) return null;
        string name = tb.Text.Trim();
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    private static string UniqueDest(string dir, string name)
    {
        string stem = Path.GetFileNameWithoutExtension(name);
        string ext = Path.GetExtension(name);
        string dest = Path.Combine(dir, name);
        int i = 1;
        while (File.Exists(dest)) dest = Path.Combine(dir, $"{stem}_{i++}{ext}");
        return dest;
    }
}
