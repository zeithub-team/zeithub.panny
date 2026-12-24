using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Panny;

[ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IShellFolder
{
    void ParseDisplayName(IntPtr h, IntPtr pbc, IntPtr name, IntPtr eaten, out IntPtr pidl, IntPtr attrs);
    void EnumObjects(IntPtr h, int flags, out IntPtr e);
    void BindToObject(IntPtr pidl, IntPtr pbc, ref Guid iid, out IntPtr ppv);
    void BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid iid, out IntPtr ppv);
    [PreserveSig] int CompareIDs(IntPtr l, IntPtr a, IntPtr b);
    void CreateViewObject(IntPtr h, ref Guid iid, out IntPtr ppv);
    void GetAttributesOf(uint n, IntPtr pidls, ref uint attrs);
    [PreserveSig] int GetUIObjectOf(IntPtr h, uint n, ref IntPtr pidl, ref Guid iid, IntPtr reserved, [MarshalAs(UnmanagedType.Interface)] out object? o);
}

[ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IContextMenu
{
    [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
    [PreserveSig] int InvokeCommand(ref InvokeInfo i);
    [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr reserved, IntPtr name, uint max);
}

[ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IContextMenu3
{
    [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
    [PreserveSig] int InvokeCommand(ref InvokeInfo i);
    [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr reserved, IntPtr name, uint max);
    [PreserveSig] int HandleMenuMsg(uint msg, IntPtr w, IntPtr l);
    [PreserveSig] int HandleMenuMsg2(uint msg, IntPtr w, IntPtr l, out IntPtr result);
}

[StructLayout(LayoutKind.Sequential)]
struct InvokeInfo
{
    public int Size; public uint Mask; public IntPtr Hwnd, Verb, Parameters, Directory; public int Show; public uint HotKey; public IntPtr Icon;
    public IntPtr Title, VerbW, ParametersW, DirectoryW, TitleW; public POINT At;
}

/// <summary>One of our own lines above the Windows ones; without an action and children it is a divider.</summary>
public sealed record MenuLine(string Text, Action? Act = null, bool Checked = false, List<MenuLine>? Sub = null);

/// <summary>The menu Explorer shows for a file or a folder, with everything other programs have added to it.</summary>
static class ShellMenu
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr pbc, out IntPtr pidl, uint want, out uint got);
    [DllImport("shell32.dll")] static extern int SHBindToParent(IntPtr pidl, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellFolder folder, out IntPtr child);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr m);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenu(IntPtr m, uint flags, UIntPtr id, string? text);
    [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr m);
    [DllImport("user32.dll")] static extern int TrackPopupMenuEx(IntPtr m, uint flags, int x, int y, IntPtr h, IntPtr p);
    [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
    [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();

    const uint Own = 0x7000, LastShell = 0x6FFF;
    static HwndSource? _owner;
    static IContextMenu3? _live;

    /// <summary>
    /// The owner outlives every dock and folder window: "Properties" and "Delete" keep their dialogs on it after ours are gone.
    /// </summary>
    static IntPtr Owner()
    {
        if (_owner != null) return _owner.Handle;
        _owner = new HwndSource(new HwndSourceParameters("zeithub.panny.menu") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = Native.WS_EX_TOOLWINDOW, Width = 1, Height = 1 });
        _owner.AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled) =>
        {
            // submenus such as "Send to" are filled in, and icons drawn, only through these
            if (_live == null || m is not (0x117 or 0x2B or 0x2C or 0x120)) return IntPtr.Zero;
            if (_live.HandleMenuMsg2((uint)m, w, l, out var r) != 0) return IntPtr.Zero;
            handled = true;
            return m == 0x120 ? r : m == 0x117 ? IntPtr.Zero : 1;
        });
        return _owner.Handle;
    }

    static void Fill(IntPtr menu, List<MenuLine> lines, List<Action> acts)
    {
        foreach (var l in lines)
            if (l.Sub != null) { var sub = CreatePopupMenu(); Fill(sub, l.Sub, acts); AppendMenu(menu, 0x10, (UIntPtr)(nuint)(nint)sub, l.Text); }
            else if (l.Act == null) AppendMenu(menu, 0x800, UIntPtr.Zero, null);
            else { acts.Add(l.Act); AppendMenu(menu, l.Checked ? 8u : 0, (UIntPtr)(Own + (uint)acts.Count - 1), l.Text.Replace("&", "&&")); }
    }

    /// <summary>Shows the menu and waits; true when something was chosen, false when it was dismissed.</summary>
    public static bool Show(string path, POINT at, List<MenuLine>? own = null, bool extended = false)
    {
        IntPtr pidl = IntPtr.Zero, menu = CreatePopupMenu();
        object? com = null;
        var owner = Owner();
        try
        {
            // undocumented, but the only way to a dark system menu; Explorer itself uses it
            try { SetPreferredAppMode(App.IsLight ? 3 : 2); FlushMenuThemes(); } catch (EntryPointNotFoundException) { }
            var acts = new List<Action>();
            if (own != null) Fill(menu, own, acts);
            Guid folderId = typeof(IShellFolder).GUID, menuId = typeof(IContextMenu).GUID;
            if (SHParseDisplayName(path, IntPtr.Zero, out pidl, 0, out _) == 0 && SHBindToParent(pidl, ref folderId, out var folder, out var child) == 0)
            {
                if (folder.GetUIObjectOf(owner, 1, ref child, ref menuId, IntPtr.Zero, out com) == 0 && com is IContextMenu cm)
                {
                    if (acts.Count > 0) AppendMenu(menu, 0x800, UIntPtr.Zero, null);
                    cm.QueryContextMenu(menu, (uint)GetMenuItemCount(menu), 1, LastShell, extended ? 0x100u : 0);
                    _live = com as IContextMenu3;
                }
                Marshal.ReleaseComObject(folder);
            }
            if (GetMenuItemCount(menu) == 0) return false;
            Native.SetForegroundWindow(owner);
            int id = TrackPopupMenuEx(menu, 0x100 | 0x2, at.X, at.Y, owner, IntPtr.Zero);
            Native.PostMessage(owner, 0, IntPtr.Zero, IntPtr.Zero);
            if (id == 0) return false;
            if (id >= Own) { acts[id - (int)Own](); return true; }
            var info = new InvokeInfo
            {
                Size = Marshal.SizeOf<InvokeInfo>(), Mask = 0x4000 | 0x20000000 | 0x100, // unicode, point given, wait for threads that need us
                Hwnd = owner, Verb = id - 1, VerbW = id - 1, Show = 1, At = at
            };
            int hr = ((IContextMenu)com!).InvokeCommand(ref info);
            if (hr < 0 && hr != unchecked((int)0x800704C7)) App.Log(new COMException("Shell menu command", hr)); // 4C7: cancelled by the user
            return true;
        }
        finally
        {
            _live = null;
            DestroyMenu(menu);
            if (com != null) Marshal.ReleaseComObject(com);
            if (pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(pidl);
        }
    }
}
