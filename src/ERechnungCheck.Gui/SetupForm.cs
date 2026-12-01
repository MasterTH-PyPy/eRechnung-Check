using ERechnungCheck.Core.Config;
using ERechnungCheck.Core.Validation;

namespace ERechnungCheck.Gui;

/// <summary>
/// Modaler Dialog: laedt den KoSIT-Validator (und bei Bedarf eine portable Java-Laufzeit)
/// sowie die XRechnung-Konfiguration herunter und traegt die Pfade in die config.json ein.
/// </summary>
public sealed class SetupForm : Form
{
    private readonly TextBox _log = new();
    private readonly ProgressBar _bar = new();
    private readonly Button _close = new();
    private readonly Button _cancel = new();
    private readonly CancellationTokenSource _cts = new();
    private bool _succeeded;

    public SetupForm()
    {
        Text = "KoSIT-Validator herunterladen";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(640, 420);
        MinimumSize = new Size(480, 320);
        ShowInTaskbar = false;
        MinimizeBox = false;

        _log.Multiline = true;
        _log.ReadOnly = true;
        _log.ScrollBars = ScrollBars.Vertical;
        _log.Dock = DockStyle.Fill;
        _log.Font = new Font("Consolas", 9f);
        _log.BackColor = Color.FromArgb(248, 248, 248);

        _bar.Dock = DockStyle.Top;
        _bar.Height = 18;
        _bar.Style = ProgressBarStyle.Marquee;
        _bar.MarqueeAnimationSpeed = 30;

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            Height = 48,
            Padding = new Padding(8)
        };
        _close.Text = "Schließen";
        _close.Size = new Size(110, 30);
        _close.Enabled = false;
        _close.Click += (_, _) => { DialogResult = _succeeded ? DialogResult.OK : DialogResult.Cancel; Close(); };
        _cancel.Text = "Abbrechen";
        _cancel.Size = new Size(110, 30);
        _cancel.Click += (_, _) => { _cancel.Enabled = false; _cts.Cancel(); };
        buttons.Controls.Add(_close);
        buttons.Controls.Add(_cancel);

        var header = new Label
        {
            Dock = DockStyle.Top,
            Height = 40,
            Padding = new Padding(10, 10, 10, 0),
            Text = "Lädt Validator, ggf. Java-Laufzeit und die XRechnung-Konfiguration. " +
                   "Das kann einige Minuten dauern."
        };

        Controls.Add(_log);
        Controls.Add(_bar);
        Controls.Add(header);
        Controls.Add(buttons);

        FormClosing += (_, e) =>
        {
            // Waehrend des Laufs (Close noch gesperrt) nicht ueber das X schließen.
            if (!_close.Enabled && DialogResult == DialogResult.None)
            {
                e.Cancel = true;
                _cts.Cancel();
                return;
            }
            // Schließen ueber das Fenster-X: Erfolg trotzdem melden.
            if (DialogResult == DialogResult.None)
                DialogResult = _succeeded ? DialogResult.OK : DialogResult.Cancel;
        };

        Shown += async (_, _) => await RunAsync();
    }

    private async Task RunAsync()
    {
        string targetDir = Path.Combine(CheckConfig.AppDir, "kosit");
        try
        {
            var res = await ValidatorSetup.RunAsync(targetDir, AppendLog, ensureJre: true, _cts.Token);

            var cfg = CheckConfig.Load();
            cfg.Validation.JavaPath = res.JavaPath;
            cfg.Validation.ValidatorJar = res.ValidatorJar;
            cfg.Validation.Scenarios = res.Scenarios;
            cfg.Validation.Repository = res.Repository;
            cfg.Save();

            _succeeded = true;
            AppendLog("");
            AppendLog("✓ Fertig – Validator ist eingerichtet.");
        }
        catch (OperationCanceledException)
        {
            AppendLog("");
            AppendLog("Abgebrochen.");
        }
        catch (Exception ex)
        {
            AppendLog("");
            AppendLog("✗ Fehler: " + ex.Message);
        }
        finally
        {
            _bar.Style = ProgressBarStyle.Blocks;
            _bar.Value = _bar.Maximum;
            _cancel.Enabled = false;
            _close.Enabled = true;
        }
    }

    private void AppendLog(string line)
    {
        if (InvokeRequired) { BeginInvoke(new Action<string>(AppendLog), line); return; }
        if (_log.TextLength > 0) _log.AppendText(Environment.NewLine);
        _log.AppendText(line);
    }
}
