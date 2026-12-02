using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TuckIn;

/// <summary>
/// Lets other apps' additions to the context menu and Properties (shell extensions) find their own
/// DLLs in the Microsoft Store version, as they do in File Explorer.
/// </summary>
/// <remarks>
/// Inside a package, Windows does not look in the folders on PATH for a DLL loaded by name. Some
/// shell extensions rely on that: NEC InfoCage FileShell's Properties page (IcfPropSheetEx.dll, for
/// all files) loads a DLL from its own folder, which its installer puts on PATH, and the Store
/// version closed with exception c06d007e (a delay-loaded DLL not found) on Properties.
/// Only the PATH folders that hold such an extension are added, not all of PATH: the added folders
/// are searched before System32, so a PATH folder with its own copy of a Windows DLL (Python's
/// vcruntime140.dll, say) must not take its place.
/// </remarks>
internal static class ShellExtensionSearchPath
{
    private static readonly string[] Classes = { "*", "AllFilesystemObjects", "Directory", @"Directory\Background", "Folder", "Drive" };
    private static readonly string[] HandlerKinds = { "ContextMenuHandlers", "PropertySheetHandlers", "DragDropHandlers", "CopyHookHandlers" };

    /// <summary>Call once at startup, before any shell extension is loaded.</summary>
    public static void Apply()
    {
        if (Distribution.Kind != DistributionKind.Store) return;
        try
        {
            var folders = FoldersToAdd();
            if (folders.Count == 0) return;
            // Names without a path are then looked for in TuckIn's folder, the added folders and System32.
            if (!SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_DEFAULT_DIRS)) return;
            foreach (var folder in folders) AddDllDirectory(folder);
        }
        catch (Exception)
        {
            // Without this, TuckIn works as before.
        }
    }

    /// <summary>The PATH folders that hold a shell extension registered for files, folders or drives.</summary>
    public static List<string> FoldersToAdd()
    {
        var onPath = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            if (Normalize(entry) is { } folder) onPath.Add(folder);
        }

        // Windows' own extensions are in System32, which is searched anyway.
        string windows = Path.TrimEndingDirectorySeparator(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) + Path.DirectorySeparatorChar;
        var result = new List<string>();
        foreach (var dll in ExtensionDlls())
        {
            if (Normalize(Path.GetDirectoryName(dll)) is { } folder && onPath.Contains(folder)
                && !(folder + Path.DirectorySeparatorChar).StartsWith(windows, StringComparison.OrdinalIgnoreCase)
                && !result.Contains(folder, StringComparer.OrdinalIgnoreCase))
            {
                result.Add(folder);
            }
        }
        return result;
    }

    private static IEnumerable<string> ExtensionDlls()
    {
        foreach (var cls in Classes)
        {
            foreach (var kind in HandlerKinds)
            {
                using var handlers = Registry.ClassesRoot.OpenSubKey($@"{cls}\shellex\{kind}");
                if (handlers == null) continue;
                foreach (var name in handlers.GetSubKeyNames())
                {
                    string? clsid = name.StartsWith('{') ? name : null;
                    if (clsid == null)
                    {
                        using var handler = handlers.OpenSubKey(name);
                        clsid = handler?.GetValue("") as string;
                    }
                    if (string.IsNullOrEmpty(clsid)) continue;
                    using var server = Registry.ClassesRoot.OpenSubKey($@"CLSID\{clsid}\InprocServer32");
                    if (server?.GetValue("") is string dll && dll.Length > 0) yield return Environment.ExpandEnvironmentVariables(dll.Trim('"'));
                }
            }
        }
    }

    private static string? Normalize(string? folder)
    {
        folder = folder?.Trim().Trim('"');
        if (string.IsNullOrEmpty(folder) || !Path.IsPathFullyQualified(folder)) return null;
        try
        {
            folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            return Directory.Exists(folder) ? folder : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private const uint LOAD_LIBRARY_SEARCH_DEFAULT_DIRS = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetDefaultDllDirectories(uint directoryFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr AddDllDirectory(string newDirectory);
}
