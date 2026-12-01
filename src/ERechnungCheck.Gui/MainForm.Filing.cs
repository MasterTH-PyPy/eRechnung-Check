using System.Reflection;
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
            string name = Path.GetFileName(_currentFilePath);
            string dest = Path.Combine(targetDir, name);
            if (File.Exists(dest))
            {
                var ask = MessageBox.Show(this,
                    $"„{name}“ existiert dort bereits.\r\nÜberschreiben? (Nein = mit Nummer anlegen)",
                    "Datei vorhanden", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (ask == DialogResult.Cancel) return;
                if (ask == DialogResult.No) dest = UniqueDest(targetDir, name);
            }
            File.Copy(_currentFilePath, dest, overwrite: File.Exists(dest));
            Log("✓ Abgelegt: " + dest);
            SetStatus("Abgelegt in: " + targetDir);
        }
        catch (Exception ex)
        {
            Log("✗ Ablegen fehlgeschlagen: " + ex.Message);
            MessageBox.Show(this, ex.Message, "Ablegen fehlgeschlagen", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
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
