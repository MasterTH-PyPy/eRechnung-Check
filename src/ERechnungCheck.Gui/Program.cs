namespace ERechnungCheck.Gui;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        // Optional: Datei als Startargument (z. B. aus "Oeffnen mit").
        string? startFile = args.FirstOrDefault(a => File.Exists(a));
        Application.Run(new MainForm(startFile));
    }
}
