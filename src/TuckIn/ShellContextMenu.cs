using System.Runtime.InteropServices;

namespace TuckIn;

/// <summary>A command of TuckIn's own, shown above Windows' items; null in a list is a separator.</summary>
internal sealed record OwnMenuItem(string Text, Action Run, bool Enabled = true);

/// <summary>
/// Shows the context menu File Explorer shows for files and folders (Open, Open with, Send to,
/// Properties, and the items other apps add), with TuckIn's own commands above it.
/// This is Windows' classic menu (the one behind "Show more options" in Windows 11).
/// </summary>
internal static class ShellContextMenu
{
    private const uint FirstShellId = 0x100;
    private const uint LastShellId = 0x7FFF;

    /// <summary>
    /// Shows the menu for <paramref name="paths"/> (all in the same folder) at <paramref name="screenPoint"/>.
    /// When the user picks one of Windows' commands, <paramref name="handleVerb"/> gets its verb (such as
    /// "open", "rename", "delete"; empty when it has none) and returns true if TuckIn did it itself;
    /// otherwise Windows carries it out. Returns false when Windows could not make the menu.
    /// </summary>
    public static bool Show(Control owner, IReadOnlyList<string> paths, Point screenPoint,
        IReadOnlyList<OwnMenuItem?> ownItems, Func<string, bool> handleVerb, bool canRename = true)
    {
        if (paths.Count == 0) return false;
        var parents = paths.Select(p => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(p)) ?? "").Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (parents != 1) return false;

        var pidls = new List<IntPtr>();
        IntPtr folderPtr = IntPtr.Zero, menuPtr = IntPtr.Zero, hmenu = IntPtr.Zero;
        object? folderObject = null, menuObject = null;
        try
        {
            foreach (var path in paths)
            {
                if (SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _) != 0 || pidl == IntPtr.Zero) return false;
                pidls.Add(pidl);
            }
            var iidFolder = typeof(IShellFolder).GUID;
            if (SHBindToParent(pidls[0], ref iidFolder, out folderPtr, out _) != 0) return false;
            folderObject = Marshal.GetObjectForIUnknown(folderPtr);
            var folder = (IShellFolder)folderObject;
            var children = pidls.Select(ILFindLastID).ToArray();
            var iidMenu = typeof(IContextMenu).GUID;
            if (folder.GetUIObjectOf(owner.Handle, (uint)children.Length, children, ref iidMenu, IntPtr.Zero, out menuPtr) != 0) return false;
            menuObject = Marshal.GetObjectForIUnknown(menuPtr);
            var menu = (IContextMenu)menuObject;

            hmenu = CreatePopupMenu();
            uint ownId = 1;
            var ownById = new Dictionary<uint, OwnMenuItem>();
            uint position = 0;
            foreach (var item in ownItems)
            {
                if (item == null)
                {
                    InsertMenu(hmenu, position++, MF_BYPOSITION | MF_SEPARATOR, UIntPtr.Zero, null);
                    continue;
                }
                ownById[ownId] = item;
                InsertMenu(hmenu, position++, MF_BYPOSITION | MF_STRING | (item.Enabled ? 0 : MF_GRAYED), (UIntPtr)ownId, item.Text);
                ownId++;
            }

            bool shift = (Control.ModifierKeys & Keys.Shift) != 0;
            uint flags = CMF_EXPLORE | CMF_ITEMMENU | (canRename ? CMF_CANRENAME : 0) | (shift ? CMF_EXTENDEDVERBS : 0);
            int hr = menu.QueryContextMenu(hmenu, position, FirstShellId, LastShellId, flags);
            if (hr < 0) return false;

            // Windows' own "open in new window" opens File Explorer; TuckIn has its own above.
            RemoveVerb(menu, hmenu, "opennewwindow");

            uint chosen;
            using (var window = new MenuMessageWindow(owner, menu))
            {
                chosen = TrackPopupMenuEx(hmenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, screenPoint.X, screenPoint.Y, window.Handle, IntPtr.Zero);
            }
            if (chosen == 0) return true;

            if (ownById.TryGetValue(chosen, out var own))
            {
                owner.BeginInvoke(own.Run);
                return true;
            }
            if (chosen < FirstShellId) return true;

            uint offset = chosen - FirstShellId;
            string verb = GetVerb(menu, offset);
            if (handleVerb(verb)) return true;
            Invoke(menu, offset, owner, paths[0], screenPoint);
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            return false;
        }
        finally
        {
            if (hmenu != IntPtr.Zero) DestroyMenu(hmenu);
            if (menuObject != null) Marshal.FinalReleaseComObject(menuObject);
            if (folderObject != null) Marshal.FinalReleaseComObject(folderObject);
            if (menuPtr != IntPtr.Zero) Marshal.Release(menuPtr);
            if (folderPtr != IntPtr.Zero) Marshal.Release(folderPtr);
            foreach (var pidl in pidls) Marshal.FreeCoTaskMem(pidl);
        }
    }

    private static string GetVerb(IContextMenu menu, uint offset)
    {
        IntPtr buffer = Marshal.AllocHGlobal(512);
        try
        {
            Marshal.WriteInt16(buffer, 0);
            if (menu.GetCommandString((UIntPtr)offset, GCS_VERBW, IntPtr.Zero, buffer, 256) != 0) return "";
            return (Marshal.PtrToStringUni(buffer) ?? "").Trim().ToLowerInvariant();
        }
        catch (Exception)
        {
            return "";
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void RemoveVerb(IContextMenu menu, IntPtr hmenu, string verb)
    {
        for (int i = GetMenuItemCount(hmenu) - 1; i >= 0; i--)
        {
            uint id = GetMenuItemID(hmenu, i);
            if (id == uint.MaxValue || id < FirstShellId || id > LastShellId) continue;
            if (GetVerb(menu, id - FirstShellId) == verb) DeleteMenu(hmenu, (uint)i, MF_BYPOSITION);
        }
    }

    private static void Invoke(IContextMenu menu, uint offset, Control owner, string anyPath, Point point)
    {
        string directory = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(anyPath)) ?? "";
        IntPtr dirA = Marshal.StringToHGlobalAnsi(directory), dirW = Marshal.StringToHGlobalUni(directory);
        try
        {
            var info = new CMINVOKECOMMANDINFOEX
            {
                cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                fMask = CMIC_MASK_UNICODE | CMIC_MASK_PTINVOKE
                    | ((Control.ModifierKeys & Keys.Shift) != 0 ? CMIC_MASK_SHIFT_DOWN : 0)
                    | ((Control.ModifierKeys & Keys.Control) != 0 ? CMIC_MASK_CONTROL_DOWN : 0),
                hwnd = owner.FindForm()?.Handle ?? owner.Handle,
                lpVerb = (IntPtr)offset,
                lpVerbW = (IntPtr)offset,
                lpDirectory = dirA,
                lpDirectoryW = dirW,
                nShow = SW_SHOWNORMAL,
                ptInvoke = new POINT { X = point.X, Y = point.Y },
            };
            menu.InvokeCommand(ref info);
        }
        finally
        {
            Marshal.FreeHGlobal(dirA);
            Marshal.FreeHGlobal(dirW);
        }
    }

    /// <summary>
    /// Receives the menu's messages while it is open and passes them to Windows' menu, which needs
    /// them to fill in and draw submenus such as "Send to" and "Open with".
    /// </summary>
    private sealed class MenuMessageWindow : NativeWindow, IDisposable
    {
        private readonly IContextMenu2? _menu2;
        private readonly IContextMenu3? _menu3;

        public MenuMessageWindow(Control owner, IContextMenu menu)
        {
            _menu2 = menu as IContextMenu2;
            _menu3 = menu as IContextMenu3;
            CreateHandle(new CreateParams { Parent = owner.Handle, Style = WS_CHILD });
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_INITMENUPOPUP:
                case WM_DRAWITEM:
                case WM_MEASUREITEM:
                case WM_MENUCHAR:
                    if (_menu3 != null)
                    {
                        if (_menu3.HandleMenuMsg2((uint)m.Msg, m.WParam, m.LParam, out var result) == 0)
                        {
                            m.Result = result;
                            return;
                        }
                    }
                    else if (_menu2 != null && m.Msg != WM_MENUCHAR)
                    {
                        if (_menu2.HandleMenuMsg((uint)m.Msg, m.WParam, m.LParam) == 0)
                        {
                            m.Result = m.Msg == WM_INITMENUPOPUP ? IntPtr.Zero : (IntPtr)1;
                            return;
                        }
                    }
                    break;
            }
            base.WndProc(ref m);
        }

        public void Dispose() => DestroyHandle();
    }

    // ---- interop -------------------------------------------------------------------------

    private const int WS_CHILD = 0x40000000;
    private const int WM_INITMENUPOPUP = 0x0117, WM_DRAWITEM = 0x002B, WM_MEASUREITEM = 0x002C, WM_MENUCHAR = 0x0120;
    private const uint MF_STRING = 0x0, MF_GRAYED = 0x1, MF_SEPARATOR = 0x800, MF_BYPOSITION = 0x400;
    private const uint TPM_RETURNCMD = 0x100, TPM_RIGHTBUTTON = 0x2;
    private const uint CMF_EXPLORE = 0x4, CMF_CANRENAME = 0x10, CMF_ITEMMENU = 0x80, CMF_EXTENDEDVERBS = 0x100;
    private const uint GCS_VERBW = 0x4;
    private const uint CMIC_MASK_UNICODE = 0x4000, CMIC_MASK_PTINVOKE = 0x20000000,
        CMIC_MASK_SHIFT_DOWN = 0x10000000, CMIC_MASK_CONTROL_DOWN = 0x40000000;
    private const int SW_SHOWNORMAL = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CMINVOKECOMMANDINFOEX
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public IntPtr lpVerb;
        public IntPtr lpParameters;
        public IntPtr lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public IntPtr hIcon;
        public IntPtr lpTitle;
        public IntPtr lpVerbW;
        public IntPtr lpParametersW;
        public IntPtr lpDirectoryW;
        public IntPtr lpTitleW;
        public POINT ptInvoke;
    }

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName, IntPtr pchEaten, out IntPtr ppidl, IntPtr pdwAttributes);
        [PreserveSig] int EnumObjects(IntPtr hwnd, int grfFlags, out IntPtr ppenumIDList);
        [PreserveSig] int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
        [PreserveSig] int CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetAttributesOf(uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref uint rgfInOut);
        [PreserveSig] int GetUIObjectOf(IntPtr hwndOwner, uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref Guid riid, IntPtr rgfReserved, out IntPtr ppv);
        [PreserveSig] int GetDisplayNameOf(IntPtr pidl, uint uFlags, IntPtr pName);
        [PreserveSig] int SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string pszName, uint uFlags, out IntPtr ppidlOut);
    }

    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
    }

    [ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
        [PreserveSig] int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam);
    }

    [ComImport, Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu3
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX pici);
        [PreserveSig] int GetCommandString(UIntPtr idCmd, uint uType, IntPtr pReserved, IntPtr pszName, uint cchMax);
        [PreserveSig] int HandleMenuMsg(uint uMsg, IntPtr wParam, IntPtr lParam);
        [PreserveSig] int HandleMenuMsg2(uint uMsg, IntPtr wParam, IntPtr lParam, out IntPtr plResult);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string pszName, IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHBindToParent(IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr ppidlLast);

    [DllImport("shell32.dll")]
    private static extern IntPtr ILFindLastID(IntPtr pidl);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "InsertMenuW")]
    private static extern bool InsertMenu(IntPtr hMenu, uint uPosition, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern bool DeleteMenu(IntPtr hMenu, uint uPosition, uint uFlags);

    [DllImport("user32.dll")]
    private static extern int GetMenuItemCount(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern uint GetMenuItemID(IntPtr hMenu, int nPos);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr hmenu, uint fuFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);
}
