using System.ComponentModel;
using System.Diagnostics;

namespace TuckIn;

internal enum TerminalKind { CommandPrompt, PowerShell }

/// <summary>
/// Opens Command Prompt or PowerShell in a folder. Windows decides the window it runs in
/// (Windows Terminal or the console host) from its "default terminal application" setting.
/// </summary>
internal static class Terminal
{
    private const int ErrorCancelled = 1223;

    /// <summary>Menu text, with the access key given (each menu has its own free letters).</summary>
    public static string MenuText(TerminalKind kind, char key) => kind == TerminalKind.CommandPrompt
        ? T($"コマンド プロンプトを開く(&{key})", InsertKey("Open Command Prompt", key))
        : T($"PowerShell を開く(&{key})", InsertKey("Open PowerShell", key));

    /// <summary>Puts &amp; before the first occurrence of the letter (or appends "(&amp;X)" when it is missing).</summary>
    private static string InsertKey(string text, char key)
    {
        int i = text.IndexOf(char.ToUpperInvariant(key));
        if (i < 0) i = text.IndexOf(char.ToLowerInvariant(key));
        return i < 0 ? $"{text} (&{key})" : text.Insert(i, "&");
    }

    public static void Open(TerminalKind kind, string folder, IWin32Window owner)
    {
        if (!Directory.Exists(folder))
        {
            MessageBox.Show(owner, T($"フォルダが見つかりません。\n{folder}", $"The folder was not found.\n{folder}"), "TuckIn",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var start = kind == TerminalKind.CommandPrompt ? CommandPrompt(folder) : PowerShell(folder);
        try
        {
            using var process = Process.Start(start);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            // The user cancelled a prompt; nothing to report.
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, T($"開けませんでした。\n{start.FileName}\n\n{ex.Message}", $"Could not open.\n{start.FileName}\n\n{ex.Message}"), "TuckIn",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static ProcessStartInfo CommandPrompt(string folder)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe")) { UseShellExecute = false };
        if (IsNetworkPath(folder))
        {
            // Command Prompt cannot use \\server\share as its current folder; pushd maps a drive letter for it.
            start.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            start.Arguments = $"/k pushd \"{folder}\"";
        }
        else
        {
            start.WorkingDirectory = folder;
        }
        return start;
    }

    private static ProcessStartInfo PowerShell(string folder) =>
        new(PowerShellPath()) { UseShellExecute = false, WorkingDirectory = folder };

    /// <summary>PowerShell 7 (pwsh.exe) when it is installed, otherwise Windows PowerShell 5.1.</summary>
    private static string PowerShellPath()
    {
        var candidates = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(dir => SafeCombine(dir, "pwsh.exe"))
            .Append(SafeCombine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe"));
        foreach (var path in candidates)
            if (path != null && File.Exists(path)) return path;
        return Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
    }

    private static string? SafeCombine(params string[] parts)
    {
        try
        {
            return Path.Combine(parts.Select(Environment.ExpandEnvironmentVariables).ToArray());
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static bool IsNetworkPath(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal);
}
