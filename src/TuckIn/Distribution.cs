using System.Reflection;
using System.Runtime.InteropServices;

namespace TuckIn;

internal enum DistributionKind
{
    /// <summary>Built from source without choosing a kind (dotnet build / run).</summary>
    Development,

    /// <summary>Installed by TuckIn-x.y.z-setup.exe; updates itself from GitHub.</summary>
    Installer,

    /// <summary>TuckIn-x.y.z-portable.exe; keeps its settings next to the exe.</summary>
    Portable,

    /// <summary>The Microsoft Store package; the Store updates it.</summary>
    Store,
}

/// <summary>Which version of TuckIn this is, and where it keeps its settings.</summary>
internal static class Distribution
{
    /// <summary>The folder next to the portable exe that holds its settings.</summary>
    public const string PortableDataFolder = "TuckIn Data";

    public static DistributionKind Kind { get; } = Detect();

    /// <summary>Built from source without a kind (it may act as one for testing, see <see cref="Detect"/>).</summary>
    public static bool IsDevelopmentBuild { get; private set; }

    /// <summary>The GitHub versions check for updates; the Store updates the Store version.</summary>
    public static bool ChecksForUpdates => Kind != DistributionKind.Store;

    public static string Label => Kind switch
    {
        DistributionKind.Installer => T("インストーラー版", "installed version"),
        DistributionKind.Portable => T("ポータブル版", "portable version"),
        DistributionKind.Store => T("Microsoft Store 版", "Microsoft Store version"),
        _ => T("開発版", "development build"),
    };

    private static DistributionKind Detect()
    {
        if (IsPackaged()) return DistributionKind.Store;
        // Set when the release is built (tools/Build-Release.ps1): -p:TuckInDistribution=installer or portable.
        string? value = typeof(Distribution).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "Distribution")?.Value;
        // A development build can act as either one, for testing.
        if (string.IsNullOrEmpty(value))
        {
            IsDevelopmentBuild = true;
            value = Environment.GetEnvironmentVariable("TUCKIN_DISTRIBUTION");
        }
        return value switch
        {
            "installer" => DistributionKind.Installer,
            "portable" => DistributionKind.Portable,
            _ => DistributionKind.Development,
        };
    }

    private const int APPMODEL_ERROR_NO_PACKAGE = 15700;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, char[]? packageFullName);

    private static bool IsPackaged()
    {
        try
        {
            uint length = 0;
            return GetCurrentPackageFullName(ref length, null) != APPMODEL_ERROR_NO_PACKAGE;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// %APPDATA%\TuckIn, or for the portable version "TuckIn Data" next to the exe (if that folder
    /// cannot be written, such as inside Program Files: %APPDATA%\TuckIn Portable).
    /// </summary>
    public static string DefaultDataDir()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string installed = Path.Combine(appData, "TuckIn");
        if (Kind != DistributionKind.Portable || Path.GetDirectoryName(Environment.ProcessPath) is not { } exeDir) return installed;

        string portable = Path.Combine(exeDir, PortableDataFolder);
        string dir = CanWrite(portable) ? portable : Path.Combine(appData, "TuckIn Portable");
        // The first time: start from the settings of TuckIn 0.2.0 and earlier, which kept them in
        // %APPDATA%\TuckIn also when run from the downloaded exe (favorites, windows, search history).
        try
        {
            string from = Path.Combine(installed, AppSettings.FileName);
            string to = Path.Combine(dir, AppSettings.FileName);
            if (!File.Exists(to) && File.Exists(from))
            {
                Directory.CreateDirectory(dir);
                File.Copy(from, to);
            }
        }
        catch (Exception)
        {
            // Starting with fresh settings is fine.
        }
        return dir;
    }

    private static bool CanWrite(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, $".write-test-{Environment.ProcessId}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
