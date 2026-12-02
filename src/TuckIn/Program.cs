namespace TuckIn;

internal static class Program
{
    /// <summary>
    /// Usage: TuckIn.exe [--data-dir &lt;folder&gt;] [folder ...]
    /// --data-dir keeps settings somewhere other than the usual place (%APPDATA%\TuckIn, or
    /// "TuckIn Data" next to the portable exe); used for testing. The TUCKIN_DATA_DIR environment
    /// variable does the same and is passed on when TuckIn is started again after an update.
    /// Folders given on the command line are opened instead of the saved session.
    /// </summary>
    [STAThread]
    private static void Main(string[] args)
    {
        ShellExtensionSearchPath.Apply();
        string? dataDir = Environment.GetEnvironmentVariable("TUCKIN_DATA_DIR") is { Length: > 0 } fromEnv ? fromEnv : null;
        var restartArgs = new List<string>();
        var folders = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--data-dir" && i + 1 < args.Length)
            {
                dataDir = args[++i];
                restartArgs.AddRange(new[] { "--data-dir", dataDir });
            }
            else if (Network.IsServerPath(args[i]))
            {
                folders.Add(PathUtil.TrimServer(args[i])); // a network computer: its shares are listed
            }
            else if (Directory.Exists(args[i]))
            {
                folders.Add(Path.GetFullPath(args[i]));
            }
        }
        dataDir ??= Distribution.DefaultDataDir();

        var settings = AppSettings.Load(dataDir);
        Lang.Init(settings.Language);

        // Held while TuckIn runs, so the installer can wait for TuckIn to close before replacing it.
        using var running = new Mutex(false, "TuckIn.Running");

        ApplicationConfiguration.Initialize();
        Application.SetDefaultFont(new Font(IsJapanese ? "Yu Gothic UI" : "Segoe UI", 9f));
        Application.Run(new MainForm(dataDir, settings, folders, restartArgs));
    }
}
