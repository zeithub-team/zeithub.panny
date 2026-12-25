using System.Runtime.InteropServices;
using System.Text;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Panny;

[StructLayout(LayoutKind.Sequential)]
public struct RECT
{
    public int Left, Top, Right, Bottom;
    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
    public readonly bool Intersects(RECT o) => Left < o.Right && o.Left < Right && Top < o.Bottom && o.Top < Bottom;
    public readonly bool Covers(RECT o) => Left <= o.Left && Top <= o.Top && Right >= o.Right && Bottom >= o.Bottom;
}

[StructLayout(LayoutKind.Sequential)]
public struct POINT { public int X, Y; }

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct PROPERTYKEY(string id, uint pid) { public Guid Id = new(id); public uint Pid = pid; }

[ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IShellItemImageFactory
{
    [PreserveSig] int GetImage(System.Drawing.Size size, int flags, out IntPtr hbm);
}

[ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IShellItem2
{
    void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
    void GetParent(out IntPtr ppsi);
    [PreserveSig] int GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string? name);
    void GetAttributes(uint mask, out uint attribs);
    void Compare(IntPtr psi, uint hint, out int order);
    void GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
    void GetPropertyStoreWithCreateObject(int flags, IntPtr unk, ref Guid riid, out IntPtr ppv);
    void GetPropertyStoreForKeys(IntPtr keys, uint count, int flags, ref Guid riid, out IntPtr ppv);
    void GetPropertyDescriptionList(ref PROPERTYKEY key, ref Guid riid, out IntPtr ppv);
    void Update(IntPtr pbc);
    void GetProperty(ref PROPERTYKEY key, IntPtr pv);
    void GetCLSID(ref PROPERTYKEY key, out Guid clsid);
    void GetFileTime(ref PROPERTYKEY key, out long ft);
    void GetInt32(ref PROPERTYKEY key, out int i);
    [PreserveSig] int GetString(ref PROPERTYKEY key, [MarshalAs(UnmanagedType.LPWStr)] out string? s);
}

[ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IShellItemArray
{
    void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
    void GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
    void GetPropertyDescriptionList(ref PROPERTYKEY key, ref Guid riid, out IntPtr ppv);
    void GetAttributes(int flags, uint mask, out uint attribs);
    void GetCount(out uint count);
    void GetItemAt(uint index, [MarshalAs(UnmanagedType.Interface)] out object item);
}

[ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPropertyStore
{
    void GetCount(out uint count);
    void GetAt(uint i, out PROPERTYKEY key);
    [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
}

[StructLayout(LayoutKind.Sequential)]
struct PROPVARIANT { public ushort Vt; ushort _1, _2, _3; public IntPtr P; IntPtr _p2; }

static class Native
{
    public static readonly IntPtr HWND_TOPMOST = new(-1), HWND_BOTTOM = new(1);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_HIDEWINDOW = 0x80;
    const int GWL_EXSTYLE = -20;
    public const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x8000000;

    public delegate bool EnumProc(IntPtr h, IntPtr l);

    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll", EntryPoint = "GetCursorPos")] static extern bool GetCursorPosNative(out POINT p);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern IntPtr SetCapture(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput i);
    /// <summary>How long nobody has touched the mouse or the keyboard.</summary>
    public static TimeSpan Idle { get { var i = new LastInput { Size = 8 }; return GetLastInputInfo(ref i) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - i.Time)) : TimeSpan.Zero; } }
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("user32.dll")] public static extern void SwitchToThisWindow(IntPtr h, bool altTab);
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int n);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] public static extern int DwmGetWindowRect(IntPtr h, int a, out RECT v, int n);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int f, StringBuilder s, ref int n);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr h, ref int n, StringBuilder s);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint PrivateExtractIcons(string file, int index, int w, int h, out IntPtr icon, out uint id, uint count, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    /// <summary>The first icon inside a program, 48 pixels; null when it has none.</summary>
    public static System.Windows.Media.Imaging.BitmapSource? SmallIcon(string exe)
    {
        if (PrivateExtractIcons(exe, 0, 48, 48, out var h, out _, 1, 0) is 0 or uint.MaxValue || h == IntPtr.Zero) return null;
        try
        {
            var b = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(h, System.Windows.Int32Rect.Empty, null);
            b.Freeze();
            return b;
        }
        finally { DestroyIcon(h); }
    }
    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, out IPropertyStore ps);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT pv);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object? item);
    [DllImport("shell32.dll")] static extern int SHCreateShellItemArrayFromDataObject(ComDataObject d, ref Guid iid, out IShellItemArray arr);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO i);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHEmptyRecycleBin(IntPtr h, string? root, uint flags);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr h);
    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int n, out BITMAP b);
    [DllImport("gdi32.dll")] static extern unsafe int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, void* bits, ref BITMAPINFOHEADER bi, uint usage);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref WCAD d);

    [StructLayout(LayoutKind.Sequential)] struct SHQUERYRBINFO { public int Cb; public long Size, Count; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int Type, Width, Height, WidthBytes; public short Planes, Bpp; public IntPtr Bits; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFOHEADER { public int Size, Width, Height; public short Planes, Bpp; public int Comp, SizeImage, Xp, Yp, Used, Imp; public int Pad0, Pad1, Pad2; }
    [StructLayout(LayoutKind.Sequential)] struct WCAD { public int Attr; public IntPtr Data; public int Size; }
    [StructLayout(LayoutKind.Sequential)] struct ACCENT { public int State, Flags; public uint Color; public int Anim; }

    public static PROPERTYKEY PkAppId = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3", 5);
    public static PROPERTYKEY PkLinkTarget = new("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25", 2);
    public static PROPERTYKEY PkLinkArgs = new("436F2667-14E2-4FEB-B30A-146C53B5B674", 100);
    static Guid _iidItem2 = typeof(IShellItem2).GUID, _iidStore = typeof(IPropertyStore).GUID, _iidArray = typeof(IShellItemArray).GUID;

#if DEBUG
    /// <summary>Debug builds can be driven by a file holding "x,y", so testing never moves the real mouse.</summary>
    static readonly string? FakeCursor = Environment.GetEnvironmentVariable("PANNY_CURSOR");
    static POINT _fake = new() { X = -9999, Y = -9999 };
#endif
    public static POINT Cursor()
    {
#if DEBUG
        if (FakeCursor != null)
            try { var p = File.ReadAllText(FakeCursor).Split(','); return _fake = new POINT { X = int.Parse(p[0]), Y = int.Parse(p[1]) }; }
            catch { return _fake; }
#endif
        GetCursorPosNative(out var c);
        return c;
    }

    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

    /// <summary>Is a mouse button down now, or was it since the last question? Works no matter which program has the focus.</summary>
    public static bool MouseDown()
    {
#if DEBUG
        if (FakeCursor != null)
            try { return File.ReadAllText(FakeCursor).Split(',') is [_, _, "1"]; }
            catch { return false; }
#endif
        bool down = false;
        foreach (var k in new[] { 1, 2, 4 }) down |= GetAsyncKeyState(k) != 0;
        return down;
    }

    /// <summary>The main button right now; null: a test that sends messages only.</summary>
    public static bool? LeftDown()
    {
#if DEBUG
        if (FakeCursor != null)
            try { return File.ReadAllText(FakeCursor).Split(',') is [_, _, var b] ? b == "1" : null; }
            catch { return null; }
#endif
        return (GetAsyncKeyState(GetSystemMetrics(23) != 0 ? 2 : 1) & 0x8000) != 0; // 23: the buttons are swapped
    }

    public static bool EscapeDown() => (GetAsyncKeyState(0x1B) & 0x8000) != 0;

    public static bool Mine(IntPtr h) { GetWindowThreadProcessId(h, out var pid); return pid == Environment.ProcessId; }

    /// <summary>A normal window with a caption and a maximize button: not a dialog, a splash screen or a game.</summary>
    public static bool CanMaximize(IntPtr h) => ((long)GetWindowLongPtr(h, -16) & 0xC10000) == 0xC10000;
    public static bool HasCaption(IntPtr h) => ((long)GetWindowLongPtr(h, -16) & 0xC00000) == 0xC00000;
    public static int ExStyle(IntPtr h) => (int)GetWindowLongPtr(h, GWL_EXSTYLE);
    public static void AddExStyle(IntPtr h, int s) => SetWindowLongPtr(h, GWL_EXSTYLE, ExStyle(h) | s);
    public static string Text(IntPtr h) { var s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }
    public static string Class(IntPtr h) { var s = new StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }
    public static void Dwm(IntPtr h, int attr, int v) => DwmSetWindowAttribute(h, attr, ref v, 4);

    /// <summary>The visible frame: GetWindowRect also counts the invisible resize border.</summary>
    public static RECT Frame(IntPtr h)
    {
        if (DwmGetWindowRect(h, 9, out var r, Marshal.SizeOf<RECT>()) != 0) GetWindowRect(h, out r);
        return r;
    }

    public static (string? exe, string? packageAppId) Process(uint pid)
    {
        var h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return (null, null);
        try
        {
            var s = new StringBuilder(1024); int n = 1024;
            var exe = QueryFullProcessImageName(h, 0, s, ref n) ? s.ToString() : null;
            var a = new StringBuilder(512); n = 512;
            return (exe, GetApplicationUserModelId(h, ref n, a) == 0 ? a.ToString() : null);
        }
        finally { CloseHandle(h); }
    }

    [DllImport("user32.dll", SetLastError = true)] public static extern bool LockWorkStation();
    [DllImport("user32.dll", SetLastError = true)] public static extern bool ExitWindowsEx(uint flags, uint reason);
    [DllImport("powrprof.dll", SetLastError = true)] public static extern bool SetSuspendState(bool hibernate, bool force, bool noWake);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    public static string KnownFolder(Guid id)
    {
        int r = SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p);
        try { return r == 0 ? Marshal.PtrToStringUni(p)! : ""; } finally { Marshal.FreeCoTaskMem(p); }
    }

    /// <summary>The hidden icons of Windows: Win+B goes to the arrow next to the clock, Enter opens it.</summary>
    public static async void OpenTray()
    {
        void Press(params byte[] keys)
        {
            foreach (var k in keys) keybd_event(k, 0, 0, 0);
            foreach (var k in keys.Reverse()) keybd_event(k, 0, 2, 0);
        }
        await Task.Delay(80);
        Press(0x5B, 0x42);
        await Task.Delay(250);
        Press(0x0D);
    }

    static PROPERTYKEY _deviceName = new("a45c254e-df1c-4efd-8020-67d146a850e0", 14);
    internal static string? DeviceName(IMMDevice d)
    {
        if (d.OpenPropertyStore(0, out var ps) != 0 || ps.GetValue(ref _deviceName, out var pv) != 0) return null;
        var s = pv.Vt == 31 ? Marshal.PtrToStringUni(pv.P) : null;
        PropVariantClear(ref pv);
        return s;
    }

    public static string? WindowAppId(IntPtr h)
    {
        if (SHGetPropertyStoreForWindow(h, ref _iidStore, out var ps) != 0) return null;
        try
        {
            if (ps.GetValue(ref PkAppId, out var pv) != 0) return null;
            var s = pv.Vt == 31 ? Marshal.PtrToStringUni(pv.P) : null;
            PropVariantClear(ref pv);
            return string.IsNullOrEmpty(s) ? null : s;
        }
        finally { Marshal.ReleaseComObject(ps); }
    }

    public static IShellItem2? Item(string path) =>
        SHCreateItemFromParsingName(path, IntPtr.Zero, ref _iidItem2, out var o) == 0 ? o as IShellItem2 : null;

    public static string? Prop(IShellItem2 i, PROPERTYKEY k) => i.GetString(ref k, out var s) == 0 && s != "" ? s : null;
    public static string? DisplayName(string path) => Item(path) is { } i && i.GetDisplayName(0, out var s) == 0 ? s : null;

    /// <summary>Parsing names of whatever is being dropped: files, folders, Start menu apps.</summary>
    public static List<string> DroppedPaths(System.Windows.IDataObject data)
    {
        var res = new List<string>();
        if (data.GetData(System.Windows.DataFormats.FileDrop) is string[] files) return [.. files];
        try
        {
            if (data is ComDataObject com && SHCreateShellItemArrayFromDataObject(com, ref _iidArray, out var arr) == 0)
            {
                arr.GetCount(out var n);
                for (uint i = 0; i < n; i++)
                {
                    arr.GetItemAt(i, out var o);
                    if (o is IShellItem2 it && it.GetDisplayName(0x80028000, out var p) == 0 && p != null)
                        res.Add(p.Replace("::{4234d49b-0245-4df3-b780-3893943456e1}", "shell:AppsFolder", StringComparison.OrdinalIgnoreCase));
                }
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { }
        if (res.Count == 0 && data.GetData(System.Windows.DataFormats.UnicodeText) is string t
            && Uri.TryCreate(t.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https") res.Add(((string)data.GetData(System.Windows.DataFormats.UnicodeText)).Trim());
        return res;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr res);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetStyle(IntPtr h, int i);

    /// <summary>The same switch as "Show desktop icons" in the desktop's own menu. False when there is no desktop to talk to.</summary>
    public static bool ShowDesktopIcons(bool show)
    {
        IntPtr view = IntPtr.Zero;
        // with a slideshow or a live wallpaper the icons live under a WorkerW window instead of Progman
        EnumWindows((h, _) =>
        {
            if (Class(h) is "Progman" or "WorkerW") view = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
            return view == IntPtr.Zero;
        }, IntPtr.Zero);
        var list = view == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
        if (list == IntPtr.Zero) return false;
        bool shown = (GetStyle(list, -16) & 0x10000000) != 0;
        if (shown != show) SendMessageTimeout(view, 0x111, 0x7402, IntPtr.Zero, 2, 2000, out IntPtr _);
        return true;
    }

    public static bool RecycleBinFull()
    {
        var i = new SHQUERYRBINFO { Cb = Marshal.SizeOf<SHQUERYRBINFO>() };
        return SHQueryRecycleBin(null, ref i) == 0 && i.Count > 0;
    }

    /// <summary>Premultiplied BGRA pixels of a shell icon, top row first.</summary>
    public static unsafe byte[]? ShellIcon(string path, int size, out int w, out int h)
    {
        w = h = 0;
        if (Item(path) is not IShellItemImageFactory f) return null;
        // ICONONLY | BIGGERSIZEOK
        if (f.GetImage(new System.Drawing.Size(size, size), 0x4 | 0x1, out var bmp) != 0) return null;
        var dc = GetDC(IntPtr.Zero);
        try
        {
            GetObject(bmp, Marshal.SizeOf<BITMAP>(), out var b);
            w = b.Width; h = Math.Abs(b.Height);
            var px = new byte[w * h * 4];
            var bi = new BITMAPINFOHEADER { Size = 40, Width = w, Height = -h, Planes = 1, Bpp = 32 };
            fixed (byte* p = px) if (GetDIBits(dc, bmp, 0, (uint)h, p, ref bi, 0) == 0) return null;
            bool alpha = false;
            for (int i = 3; i < px.Length; i += 4) if (px[i] != 0) { alpha = true; break; }
            if (!alpha) for (int i = 3; i < px.Length; i += 4) px[i] = 255;
            return px;
        }
        finally { ReleaseDC(IntPtr.Zero, dc); DeleteObject(bmp); }
    }

    /// <summary>Acrylic blur behind a window; color is AABBGGRR.</summary>
    public static unsafe void Acrylic(IntPtr h, uint color)
    {
        var a = new ACCENT { State = 4, Flags = 2, Color = color };
        var d = new WCAD { Attr = 19, Data = (IntPtr)(&a), Size = sizeof(ACCENT) };
        SetWindowCompositionAttribute(h, ref d);
    }
}
