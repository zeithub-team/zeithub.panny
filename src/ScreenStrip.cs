using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Panny;

/// <summary>
/// A strip at a screen edge that maximized windows leave free, the way the taskbar has one. Windows keeps the list;
/// it is owned by a hidden helper window, so the dock's own, much larger window does not matter.
/// </summary>
sealed class ScreenStrip : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct APPBARDATA { public int Size; public IntPtr Hwnd; public uint Callback, Edge; public RECT Rect; public IntPtr Param; }

    [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA d);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
    const uint New = 0, Remove = 1, QueryPos = 2, SetPos = 3;
    const int Callback = 0x8001;
    static readonly uint TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    readonly HwndSource _w = new(new HwndSourceParameters("zeithub.panny.strip") { WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, Width = 1, Height = 1 });
    bool _on;
    (Edge edge, RECT screen, int size) _asked;

    /// <summary>What Windows gave us; it is moved inwards when the taskbar or another strip is at the same edge.</summary>
    public RECT Rect { get; private set; }

    /// <summary>The strip has moved because something else at the edge did.</summary>
    public event Action? Moved;

    public ScreenStrip()
    {
        _w.AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (m == TaskbarCreated) { _on = false; Again(); } // Explorer restarted and forgot everything
            else if (m == Callback && w == 1) Again();
            return IntPtr.Zero;
        });
    }

    void Again()
    {
        var a = _asked; var was = Rect;
        _asked = default;
        if (a.size > 0) Set(a.edge, a.screen, a.size);
        if (!was.Equals(Rect)) Moved?.Invoke();
    }

    APPBARDATA Data() => new() { Size = Marshal.SizeOf<APPBARDATA>(), Hwnd = _w.Handle, Callback = Callback };

    /// <summary>False when there is no taskbar process to keep the strip.</summary>
    public bool Set(Edge edge, RECT screen, int size)
    {
        if (_on && _asked.Equals((edge, screen, size))) return true;
        _asked = (edge, screen, size);
        var d = Data();
        if (!_on)
        {
            _on = SHAppBarMessage(New, ref d) != UIntPtr.Zero;
            if (!_on) return false;
        }
        d.Edge = edge switch { Edge.Left => 0u, Edge.Top => 1u, Edge.Right => 2u, _ => 3u };
        d.Rect = Cut(edge, screen, size);
        SHAppBarMessage(QueryPos, ref d);
        // the answer moves only the outer side: measure our size from it again
        d.Rect = Cut(edge, d.Rect, size);
        if (d.Rect.Equals(Rect)) return true;
        SHAppBarMessage(SetPos, ref d);
        Rect = d.Rect;
        return true;
    }

    static RECT Cut(Edge edge, RECT r, int size)
    {
        switch (edge)
        {
            case Edge.Bottom: r.Top = r.Bottom - size; break;
            case Edge.Top: r.Bottom = r.Top + size; break;
            case Edge.Left: r.Right = r.Left + size; break;
            default: r.Left = r.Right - size; break;
        }
        return r;
    }

    public void Dispose()
    {
        if (_on) { var d = Data(); SHAppBarMessage(Remove, ref d); _on = false; }
        _w.Dispose();
    }
}
