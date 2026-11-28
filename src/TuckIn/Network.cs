using System.ComponentModel;
using System.Runtime.InteropServices;

namespace TuckIn;

/// <summary>
/// Computers on the network (\\NAME) and their shared folders (\\NAME\SHARE). A computer is not a
/// folder: its shares are asked for with NetShareEnum, which can take a while (or time out) when the
/// computer is off, so callers do it off the UI thread. Below a share everything is an ordinary path.
/// </summary>
internal static class Network
{
    /// <summary>Paths starting with \\ (but not the \\?\ or \\.\ device forms).</summary>
    public static bool IsUnc(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal) && !path.StartsWith(@"\\.\", StringComparison.Ordinal);

    private static string[] Parts(string path) => path[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>True for \\NAME: a computer, whose "contents" are its shares.</summary>
    public static bool IsServerPath(string path) => IsUnc(path) && Parts(path).Length == 1;

    /// <summary>True for \\NAME\SHARE: the top of a shared folder.</summary>
    public static bool IsShareRoot(string path) => IsUnc(path) && Parts(path).Length == 2;

    /// <summary>\\NAME for any path on that computer.</summary>
    public static string? ServerOf(string path) => IsUnc(path) && Parts(path) is { Length: > 0 } p ? @"\\" + p[0] : null;

    /// <summary>\\NAME\SHARE for any path in that share.</summary>
    public static string? ShareRootOf(string path) => IsUnc(path) && Parts(path) is { Length: >= 2 } p ? $@"\\{p[0]}\{p[1]}" : null;

    /// <summary>
    /// \\NAME from what the user typed: "NAME", "\\NAME", or a path on that computer ("\\NAME\share\folder").
    /// Null when there is no usable name.
    /// </summary>
    public static string? ParseComputer(string text)
    {
        string s = text.Trim().Trim('"').Replace('/', '\\').TrimStart('\\');
        int end = s.IndexOf('\\');
        if (end >= 0) s = s[..end];
        if (s.Length == 0 || s.Any(c => char.IsWhiteSpace(c) || "<>:\"|?*".Contains(c))) return null;
        return @"\\" + s;
    }

    // ---- shares ------------------------------------------------------------------------------

    public sealed record ShareList(IReadOnlyList<string> Names, int Error)
    {
        public bool Ok => Error == 0;
    }

    /// <summary>The disk shares of <paramref name="server"/> that people browse (not IPC$, C$, ADMIN$ and the like). Blocks.</summary>
    public static ShareList ListShares(string server)
    {
        var names = new List<string>();
        int resume = 0;
        int status;
        do
        {
            status = NetShareEnum(server, 1, out IntPtr buffer, MAX_PREFERRED_LENGTH, out int read, out _, ref resume);
            if (status != NERR_Success && status != ERROR_MORE_DATA)
            {
                if (buffer != IntPtr.Zero) NetApiBufferFree(buffer);
                return new ShareList(Array.Empty<string>(), status);
            }
            try
            {
                int size = Marshal.SizeOf<SHARE_INFO_1>();
                for (int i = 0; i < read; i++)
                {
                    var info = Marshal.PtrToStructure<SHARE_INFO_1>(buffer + i * size);
                    bool disk = (info.shi1_type & STYPE_MASK) == STYPE_DISKTREE;
                    bool special = (info.shi1_type & STYPE_SPECIAL) != 0;
                    if (disk && !special && info.shi1_netname is { Length: > 0 } name && !name.EndsWith('$')) names.Add(name);
                }
            }
            finally
            {
                NetApiBufferFree(buffer);
            }
        } while (status == ERROR_MORE_DATA);
        names.Sort(Native.StrCmpLogicalW);
        return new ShareList(names, 0);
    }

    /// <summary>Errors that a sign-in (another user name and password) may cure.</summary>
    public static bool NeedsSignIn(int error) =>
        error is ERROR_ACCESS_DENIED or ERROR_LOGON_FAILURE or ERROR_INVALID_PASSWORD or ERROR_NOT_AUTHENTICATED
            or ERROR_LOGON_TYPE_NOT_GRANTED or ERROR_ACCOUNT_RESTRICTION;

    /// <summary>The same for an exception from reading a folder on a share.</summary>
    public static bool NeedsSignIn(Exception ex) =>
        ex is UnauthorizedAccessException || (ex is IOException && NeedsSignIn(ex.HResult & 0xFFFF));

    public static string Message(int error) => new Win32Exception(error).Message;

    // ---- sign-in -------------------------------------------------------------------------------

    /// <summary>
    /// Connects to <paramref name="remote"/> (\\NAME\IPC$ for a computer, or \\NAME\SHARE), letting Windows ask
    /// for a user name and password (with its own "remember" option). True when connected; false when the
    /// user cancelled, with <paramref name="error"/> set when it failed for another reason.
    /// </summary>
    public static bool Connect(IWin32Window owner, string remote, out string? error)
    {
        error = null;
        var resource = new NETRESOURCE { dwType = RESOURCETYPE_ANY, lpRemoteName = remote };
        int result = WNetAddConnection3(owner.Handle, ref resource, null, null, CONNECT_INTERACTIVE | CONNECT_TEMPORARY);
        if (result == NO_ERROR) return true;
        if (result != ERROR_CANCELLED) error = Message(result);
        return false;
    }

    // ---- reachability --------------------------------------------------------------------------

    /// <summary>
    /// Whether a folder on the network exists, giving up after <paramref name="timeout"/> (a computer that is
    /// off can keep Directory.Exists waiting for half a minute). Null when it took too long.
    /// </summary>
    public static bool? ExistsWithin(string path, TimeSpan timeout)
    {
        var check = Task.Run(() => Directory.Exists(PathUtil.ForIo(path)));
        return check.Wait(timeout) ? check.Result : null;
    }

    // ---- Win32 -----------------------------------------------------------------------------------

    private const int NERR_Success = 0, NO_ERROR = 0;
    private const int ERROR_ACCESS_DENIED = 5, ERROR_INVALID_PASSWORD = 86, ERROR_MORE_DATA = 234, ERROR_CANCELLED = 1223;
    private const int ERROR_NOT_AUTHENTICATED = 1244, ERROR_LOGON_FAILURE = 1326, ERROR_ACCOUNT_RESTRICTION = 1327, ERROR_LOGON_TYPE_NOT_GRANTED = 1385;
    private const int MAX_PREFERRED_LENGTH = -1;
    private const uint STYPE_MASK = 0xFF, STYPE_DISKTREE = 0, STYPE_SPECIAL = 0x80000000;
    private const int RESOURCETYPE_ANY = 0;
    private const uint CONNECT_INTERACTIVE = 0x8, CONNECT_TEMPORARY = 0x4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHARE_INFO_1
    {
        public string? shi1_netname;
        public uint shi1_type;
        public string? shi1_remark;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NETRESOURCE
    {
        public int dwScope;
        public int dwType;
        public int dwDisplayType;
        public int dwUsage;
        public string? lpLocalName;
        public string? lpRemoteName;
        public string? lpComment;
        public string? lpProvider;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetShareEnum(string serverName, int level, out IntPtr buffer, int prefMaxLen,
        out int entriesRead, out int totalEntries, ref int resumeHandle);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode, EntryPoint = "WNetAddConnection3W")]
    private static extern int WNetAddConnection3(IntPtr owner, ref NETRESOURCE resource, string? password, string? userName, uint flags);
}
