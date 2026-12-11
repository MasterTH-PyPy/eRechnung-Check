using System.Text.Json;
using ERechnungCheck.Core.Config;

namespace ERechnungCheck.Gui.Postfach;

/// <summary>
/// Editierbare Vorlage fuer die Kunden-Benachrichtigung, wenn keine ZUGFeRD/XRechnung vorliegt.
/// Platzhalter: {Absender}, {Betreff}, {Datum}, {Frist}.
/// </summary>
public sealed class NotificationTemplate
{
    public const string Name = "Standard";

    public const string DefaultSubject =
        "Ihre Rechnung – bitte als E-Rechnung (ZUGFeRD/XRechnung) übermitteln";

    public const string DefaultBody =
        """
        Sehr geehrte Damen und Herren,

        vielen Dank für Ihre Rechnung{Betreff}.

        Als öffentliche Verwaltung sind wir verpflichtet, elektronische Rechnungen im Format
        ZUGFeRD oder XRechnung (nach EN 16931) zu empfangen und zu verarbeiten. Ihre Rechnung
        lag uns nicht in einem dieser strukturierten Formate vor.

        Wir bitten Sie daher, uns die Rechnung künftig als ZUGFeRD-PDF oder XRechnung-XML zu
        übermitteln. Übergangsweise – längstens bis zum {Frist} – können wir eine einfache
        Rechnung (z. B. als PDF) weiterhin akzeptieren, sofern Sie dem Empfang auf diesem Weg
        ausdrücklich zustimmen.

        Bitte senden Sie uns den entsprechenden Nachweis bzw. Ihre kurze Rückmeldung an diese
        E-Mail-Adresse.

        Mit freundlichen Grüßen
        {Absender}
        """;

    public string Subject { get; set; } = DefaultSubject;
    public string Body { get; set; } = DefaultBody;

    private static string Path_ => System.IO.Path.Combine(CheckConfig.AppDir, "notification-template.json");

    public static NotificationTemplate Load()
    {
        try
        {
            if (File.Exists(Path_))
                return JsonSerializer.Deserialize<NotificationTemplate>(File.ReadAllText(Path_)) ?? new NotificationTemplate();
        }
        catch { /* Standard */ }
        return new NotificationTemplate();
    }

    public void Save()
    {
        Directory.CreateDirectory(CheckConfig.AppDir);
        AtomicFile.WriteAllText(Path_, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    public (string subject, string body) Render(string? absender, string? betreff, string frist)
    {
        string betreffPart = string.IsNullOrWhiteSpace(betreff) ? "" : $" zum Betreff „{betreff}“";
        string S(string t) => t
            .Replace("{Absender}", absender ?? "")
            .Replace("{Betreff}", betreffPart)
            .Replace("{Datum}", DateTime.Now.ToString("dd.MM.yyyy"))
            .Replace("{Frist}", frist);
        return (S(Subject), S(Body));
    }
}
