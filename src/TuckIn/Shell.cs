using System.ComponentModel;
using System.Diagnostics;

namespace TuckIn;

internal static class Shell
{
    private const int ErrorCancelled = 1223;

    /// <summary>Opens a file with its associated application.</summary>
    public static void Open(string path, IWin32Window owner)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(path) ?? "",
            });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            // The user cancelled a prompt (for example UAC); nothing to report.
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, T($"開けませんでした。\n{path}\n\n{ex.Message}", $"Could not open.\n{path}\n\n{ex.Message}"), "TuckIn",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>Opens a web page in the default browser (only fixed addresses of TuckIn's own pages).</summary>
    public static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // No browser associated; nothing more to do.
        }
    }

    /// <summary>
    /// Where a shortcut (.lnk) points, as Windows names it: a path, or \\NAME for a shortcut to a computer in
    /// File Explorer's Network (which has no file path of its own). Null when it is not a shortcut.
    /// </summary>
    public static string? ShortcutTarget(string file)
    {
        if (!file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            if (Type.GetTypeFromProgID("Shell.Application") is not { } type) return null;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic? folder = shell.NameSpace(Path.GetDirectoryName(file));
            dynamic? item = folder?.ParseName(Path.GetFileName(file));
            if (item == null || !(bool)item.IsLink) return null;
            string? target = item.GetLink.Target?.Path;
            return string.IsNullOrEmpty(target) ? null : target;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Opens an Explorer window with the item selected.</summary>
    public static void RevealInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Explorer not available; ignore.
        }
    }
}
