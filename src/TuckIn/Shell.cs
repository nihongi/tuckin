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
