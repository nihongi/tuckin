namespace TuckIn;

internal static class Program
{
    /// <summary>
    /// Usage: TuckIn.exe [--data-dir &lt;folder&gt;] [folder ...]
    /// --data-dir keeps settings somewhere other than %APPDATA%\TuckIn (used for testing).
    /// Folders given on the command line are opened instead of the saved session.
    /// </summary>
    [STAThread]
    private static void Main(string[] args)
    {
        string dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TuckIn");
        var folders = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--data-dir" && i + 1 < args.Length) dataDir = args[++i];
            else if (Directory.Exists(args[i])) folders.Add(Path.GetFullPath(args[i]));
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(dataDir, folders));
    }
}
