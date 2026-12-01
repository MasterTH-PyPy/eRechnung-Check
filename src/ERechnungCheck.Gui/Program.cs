namespace ERechnungCheck.Gui;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Codepage-Encodings registrieren (wird u.a. vom MSG-Parser/RTF benoetigt;
        // in .NET 5+ sind diese nicht mehr standardmaessig verfuegbar).
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);

        ApplicationConfiguration.Initialize();
        // Optional: Datei als Startargument (z. B. aus "Oeffnen mit").
        string? startFile = args.FirstOrDefault(a => File.Exists(a));
        Application.Run(new MainForm(startFile));
    }
}
