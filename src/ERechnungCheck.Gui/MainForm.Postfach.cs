using ERechnungCheck.Gui.Postfach;

namespace ERechnungCheck.Gui;

// Kundenspezifisch (Stadt Pfungstadt): Button „Postfach…" oeffnet die Postfach-Verarbeitung.
public partial class MainForm
{
    private Button? _btnPostfach;

    private void InitPostfachButton()
    {
        _btnPostfach = new Button
        {
            Text = "Postfach…",
            Size = new Size(110, 30),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        int ablegenLeft = _btnFile?.Left ?? (topBar.Width - 8);
        _btnPostfach.Location = new Point(ablegenLeft - _btnPostfach.Width - 6, 9);
        _btnPostfach.Click += (_, _) => { using var f = new PostfachForm { Icon = Icon }; f.ShowDialog(this); };
        topBar.Controls.Add(_btnPostfach);
        _btnPostfach.BringToFront();
        tip.SetToolTip(_btnPostfach,
            "Postfach abrufen, Rechnungen automatisch per KoSIT prüfen, ablegen,\r\n" +
            "fehlerhafte rot markieren und Kunden ohne E-Rechnung benachrichtigen.");
    }
}
