using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Screen = System.Windows.Forms.Screen;
using RecycleOption = Microsoft.VisualBasic.FileIO.RecycleOption;
using UIOption = Microsoft.VisualBasic.FileIO.UIOption;

namespace Panny;

public sealed class DockWindow : Window
{
    public Config Cfg { get; }
    readonly DockView _view = new();
    readonly DispatcherTimer _timer;
    IntPtr _hwnd;
    HwndSource? _glass;
    RECT _win, _screen;          // physical pixels
    double _scale = 1;
    int _tick;
    bool _menuOpen, _fullscreen, _shown = true, _overlap, _binFull, _muted;
    long _leftAt;
    Window? _stack;
    Slot? _stackSlot;
    object _iconLook;
    long _outAt;
    /// <summary>Set by the hotkey: true keeps the dock hidden, false keeps it out.</summary>
    bool? _manual;
    long _edgeAt;
    bool _raised = true;
    string _hotkey = "";
    ScreenStrip? _strip;
    /// <summary>A dock with its own strip has no reason to hide.</summary>
    HideMode Hiding => Cfg.Reserve ? HideMode.Never : Cfg.Hide;
    IntPtr ZOrder => Cfg.OnTop || _raised ? Native.HWND_TOPMOST : Native.HWND_BOTTOM;
    readonly Dictionary<string, DateTime> _folderTimes = [];
    List<AppWindow> _windows = [];

    Slot? _pressed;
    /// <summary>
    /// Follows the mouse while a button is held on an icon. Mouse messages alone are not enough: another window
    /// can take the capture away in the middle of a drag, and then neither moves nor the release arrive.
    /// </summary>
    readonly DispatcherTimer _hold = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(15) };
    int _ups;
    /// <summary>False when Windows hides the button state from us, as it does while a program run as administrator is in front.</summary>
    bool _poll;
    Point _pressedAt;
    Ghost? _ghost;
    bool _outside;
    DockWindow? _over;
    Slot? _placeholder, _dropTarget;

    public DockWindow(Config cfg)
    {
        Cfg = cfg;
        Title = "zeithub.panny";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        AllowDrop = true;
        UseLayoutRounding = true;
        Content = _view;
        _view.Cfg = cfg;
        _view.Style_ = DockStyle.Load(cfg.Style, cfg.Edge, cfg.Light);
        _view.Pointer = ViewCursor;
        _view.BodyMoved += PlaceGlass;
        _binFull = Native.RecycleBinFull();
        _iconLook = IconLook;
        foreach (var i in cfg.Items) _view.Slots.Add(NewSlot(i));

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.AddExStyle(_hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            HwndSource.FromHwnd(_hwnd)!.AddHook(WndProc);
            Apply();
        };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(() => Place(true));
        _timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(60) };
        _timer.Tick += (_, _) => Tick();
        _hold.Tick += (_, _) =>
        {
            if (_pressed == null) { _hold.Stop(); return; }
            if (_ghost != null && Native.EscapeDown()) { App.Trace("dock: Esc"); EndDrag(false); Native.ReleaseCapture(); return; }
            // the usual message comes first when it comes at all
            if (_poll && Native.LeftDown() == false) { if (++_ups > 1) Released(); }
            else { _ups = 0; DragStep(); }
        };
        Loaded += (_, _) => { RefreshWindows(); _timer.Start(); _view.Wake(); };
        Closed += (_, _) => { _timer.Stop(); _glass?.Dispose(); _ghost?.Close(); foreach (var r in _removed) if (!App.Configs.Any(c => c.Items.Any(i => i.Path == r.item.Path))) Config.Forget(r.item); _strip?.Dispose(); _strip = null; };

        MouseLeave += (_, _) => _view.Wake();
        DragEnter += OnDrag; DragOver += OnDrag;
        DragLeave += (_, _) => ClearPlaceholder();
        Drop += OnDrop;
    }

    IntPtr WndProc(IntPtr h, int m, IntPtr w, IntPtr l, ref bool handled)
    {
        switch (m)
        {
            case 0x21: handled = true; return 3; // a click must not take focus from the user's program
            case 0x200: _view.Wake(); DragStep(); break;
            case 0x201 or 0x203:
                _pressed = _view.At(ToView(Native.Cursor()), true);
                App.Docks.ForEach(d => d.CloseStack(_pressed));
                _pressedAt = ToView(Native.Cursor());
                if (_pressed != null) { Native.SetCapture(h); _ups = 0; _poll = Native.LeftDown() != false; _hold.Start(); }
                App.Trace($"dock: press {_pressed?.Item.Name ?? "nothing"} poll={_poll} locked={Cfg.Locked} at {_pressedAt}");
                handled = true;
                break;
            case 0x204: App.Docks.ForEach(d => d.CloseStack(null)); break;
            case 0x215: if (_pressed != null) App.Trace($"dock: capture went to {(l == IntPtr.Zero ? "nobody" : Native.Class(l))}"); break;
            case 0x202: Released(); handled = true; break;
            case 0x205: var under = _view.At(ToView(Native.Cursor())); Dispatcher.BeginInvoke(() => ShowMenu(under)); handled = true; break;
            case 0x208:
                if (_view.At(ToView(Native.Cursor())) is { } s && s.Item.Kind == ItemKind.App)
                {
                    if (Quick.Is(s.Item.Path)) { if (s.Item.Path == Quick.SoundId) Mute(s); handled = true; break; }
                    if (Cfg.Middle == MiddleClick.NewWindow) Start(s);
                    else if (Cfg.Middle == MiddleClick.Close) s.Windows.ForEach(x => WindowList.Close(x.Handle));
                } handled = true; break;
            case 0x312:
                App.ToggleAll(_view.WantHidden);
                handled = true;
                break;
            case 0x20A when _view.Hover is { } v && v.Item.Path == Quick.SoundId: Louder(v, (short)((long)w >> 16) > 0 ? 2 : -2); handled = true; break;
            case 0x20A: if (Cfg.Wheel && _view.Hover is { Windows.Count: > 1 } c) Cycle(c); handled = true; break;
        }
        return IntPtr.Zero;
    }

    // ---- items ----

    Slot NewSlot(DockItem i)
    {
        var s = new Slot(i) { Target = Target.Of(i) };
        if (s.Target.Folder == Running.Path) s.Badge = Running.Now.Count;
        LoadIcon(s);
        return s;
    }

    void LoadIcon(Slot s)
    {
        if (s.Item.Kind == ItemKind.Separator) return;
        var exe = s.Target.Exe is { } x ? Path.GetFileNameWithoutExtension(x) : "";
        bool explorer = exe.Equals("explorer", StringComparison.OrdinalIgnoreCase);
        var own = Quick.Is(s.Item.Path) ? Quick.Look(s.Item.Path, _muted) : Programs.Is(s.Target.Folder) ? Entry.Look(s.Target.Folder!, Cfg) : !Cfg.OwnIcons ? "" : s.Item.Kind == ItemKind.RecycleBin ? (_binFull ? "bin-full" : "bin") : Entry.IsDesktop(s.Target.Folder) ? "desktop" : s.Target.Folder == Entry.Computer ? "" : s.Target.Folder != null ? (Cfg.FolderLook == FolderLook.Preview ? "preview" : "folder") : explorer ? "explorer" : "";
        string[] names = s.Item.Kind == ItemKind.RecycleBin ? (_binFull ? ["trash-full", "recycle-bin-full", "trash", "bin"] : ["trash", "recycle-bin", "bin"])
            : Entry.IsDesktop(s.Target.Folder) ? ["desktop", "user-desktop"] : s.Target.Folder == Entry.Computer ? ["computer", "this-pc", "my-computer"] : s.Target.Folder != null ? [s.Item.Name, "folder"] : explorer ? ["explorer", "file-explorer", "finder"] : [s.Item.Name, exe];
        Icons.Load(new IconRequest(s.Target.Folder ?? s.Item.Path, s.Item.Icon, own, Cfg.EvenIcons, Cfg.Shape, Cfg.Light, Cfg.Pack, names, true), i => { if (i != null) s.Icon = i; _view.Wake(); });
    }

    object IconLook => (Cfg.Shape, Cfg.EvenIcons, Cfg.OwnIcons, Cfg.Light, Cfg.Pack, Cfg.FolderLook);

    public void ReloadIcons() { foreach (var s in _view.Slots) LoadIcon(s); }

    void SaveItems()
    {
        Cfg.Items = [.. _view.Slots.Where(s => s.Pinned && !s.Leaving && !s.Placeholder).Select(s => s.Item)];
        Cfg.Save();
    }

    public void Add(DockItem i, int at = -1)
    {
        var s = NewSlot(i);
        s.Presence = 0;
        _view.Slots.Insert(at < 0 ? TailIndex() : Math.Min(at, _view.Slots.Count), s);
        SaveItems();
        RefreshWindows();
        _view.Wake();
    }

    /// <summary>End of the programs: before a closing "separator, recycle bin".</summary>
    int TailIndex()
    {
        var l = _view.Slots;
        int n = l.Count;
        if (n > 0 && l[n - 1].Item.Kind == ItemKind.RecycleBin) n--;
        if (n > 0 && n < l.Count && l[n - 1].Item.Kind == ItemKind.Separator) n--;
        return n;
    }

    /// <summary>Taken out of the dock since it was opened; the shortcut files are kept until it closes.</summary>
    readonly Stack<(DockItem item, int at)> _removed = [];

    public void BringBack() { if (_removed.TryPop(out var r)) Add(r.item, r.at); }

    void Remove(Slot s)
    {
        Collapse();
        _removed.Push((s.Item, _view.Slots.IndexOf(s)));
        s.Leaving = true;
        SaveItems();
        RefreshWindows();
        _view.Wake();
    }

    void Pin(Slot s) { s.Pinned = true; s.Parent = null; SaveItems(); }

    static DockItem ItemFor(AppWindow w)
    {
        // the Start menu entry survives program updates, a path inside a versioned folder does not
        if (w.AppId != null && Native.Item("shell:AppsFolder\\" + w.AppId) != null)
            return new DockItem { Path = "shell:AppsFolder\\" + w.AppId, Name = Native.DisplayName("shell:AppsFolder\\" + w.AppId) ?? w.Title };
        return new DockItem { Path = w.Exe ?? "", Name = (w.Exe != null ? Config.ExeName(w.Exe) : null) ?? w.Title };
    }

    string _running = "";

    void RefreshWindows()
    {
        _windows = WindowList.Get();
        if (App.IsMain(this)) Running.Update(_windows, ItemFor);
        if (_running != Running.Stamp)
        {
            _running = Running.Stamp;
            foreach (var s in _view.Slots.Where(s => s.Target.Folder == Running.Path)) { s.Badge = Running.Now.Count; LoadIcon(s); }
            _view.Wake();
        }
        var fg = Native.GetForegroundWindow();
        bool changed = fg != _view.Foreground;
        _view.Foreground = fg;

        var map = new Dictionary<Slot, List<AppWindow>>();
        var loose = new List<AppWindow>();
        var pinned = _view.Slots.Where(s => s.Pinned && !s.Leaving && s.Item.Kind == ItemKind.App).ToList();
        foreach (var w in _windows)
        {
            var s = pinned.FirstOrDefault(p => p.Target.SameId(w))
                    ?? pinned.FirstOrDefault(p => !p.Target.HasArgs && p.Target.SameExe(w)) ?? pinned.FirstOrDefault(p => p.Target.SameExe(w));
            if (s == null) loose.Add(w);
            else if (map.TryGetValue(s, out var l)) l.Add(w); else map[s] = [w];
        }
        if (Cfg.Running)
            foreach (var g in loose.Where(w => w.Exe != null || w.AppId != null).GroupBy(w => w.Key))
            {
                var s = _view.Slots.FirstOrDefault(x => !x.Pinned && !x.Leaving && x.Key == g.Key);
                if (s == null)
                {
                    s = new Slot(ItemFor(g.First())) { Pinned = false, Key = g.Key, Presence = IsLoaded && _tick > 0 ? 0 : 1 };
                    s.Target.Exe = g.First().Exe; s.Target.AppId = g.First().AppId;
                    LoadIcon(s);
                    _view.Slots.Insert(TailIndex(), s);
                    changed = true;
                }
                map[s] = [.. g];
            }
        // programs without a window, only sitting next to the clock
        var back = new Dictionary<Slot, TrayPanel.App>();
        if (Cfg.Running && Cfg.Background)
        {
            BackgroundApps.Poll();
            foreach (var a in BackgroundApps.Now)
            {
                if (_windows.Any(w => w.Exe != null && (string.Equals(w.Exe, a.Exe, StringComparison.OrdinalIgnoreCase) || Target.Helper(a.Exe, w.Exe))) || Cfg.NoBackground.Contains(a.Exe, StringComparer.OrdinalIgnoreCase)) continue;
                var w = new AppWindow(IntPtr.Zero, a.Name, a.Exe, a.AppId);
                var s = pinned.FirstOrDefault(p => p.Target.SameId(w) || p.Target.SameExe(w)) ?? _view.Slots.FirstOrDefault(x => !x.Pinned && !x.Leaving && x.Parent == null && (x.Key == w.Key || string.Equals(x.Target.Exe, a.Exe, StringComparison.OrdinalIgnoreCase)));
                if (s == null)
                {
                    var item = ItemFor(w); item.Name = a.Name;
                    s = new Slot(item) { Pinned = false, Key = w.Key, Presence = IsLoaded && _tick > 0 ? 0 : 1 };
                    s.Target.Exe = a.Exe; s.Target.AppId = a.AppId;
                    LoadIcon(s);
                    _view.Slots.Insert(TailIndex(), s);
                    changed = true;
                }
                back[s] = a;
            }
        }
        foreach (var s in _view.Slots)
        {
            var l = map.GetValueOrDefault(s) ?? [];
            var b = back.GetValueOrDefault(s);
            if (b == null != (s.Back == null)) changed = true;
            s.Back = b;
            if (!s.Leaving && !s.Pinned && s.Parent == null && l.Count == 0 && b == null && s != _pressed) { s.Leaving = true; changed = true; }
            if (s.Windows.Count == 0 && l.Count > 0) s.Bounce = -1;
            if (s.Windows.Count != l.Count) changed = true;
            s.Windows = l;
        }
        // those without a window go behind the ones that have it
        foreach (var s in _view.Slots.Where(_view.Aside).Reverse().ToList())
        {
            int last = _view.Slots.FindLastIndex(x => x is { Pinned: false, Leaving: false, Parent: null } && x.Windows.Count > 0);
            if (last > _view.Slots.IndexOf(s)) { _view.Move(s, last + 1); changed = true; }
        }
        if (changed) _view.Wake();
    }

    // ---- placement ----

    Screen CurrentScreen() => Screen.AllScreens.FirstOrDefault(s => s.DeviceName == Cfg.Monitor) ?? Screen.PrimaryScreen ?? Screen.AllScreens[0];

    public string ScreenName => CurrentScreen().DeviceName;

    /// <summary>Does the other dock stand at the same stretch of the same edge?</summary>
    public bool Shares(DockWindow o) => o.Cfg.Edge == Cfg.Edge && o.ScreenName == ScreenName && o._view.RestFrom < _view.RestTo && _view.RestFrom < o._view.RestTo;

    public bool Contains(POINT p) => _shown && _view.HideAmount < 0.5 && _view.Hit(ToView(p));

    /// <summary>An item dragged here from another dock.</summary>
    public void Accept(DockItem i, POINT at) => Add(i, _view.IndexAt(ToView(at)));

    /// <summary>A dock for running programs with nothing running steps aside altogether; its settings bring it back.</summary>
    public bool Empty => Cfg.Running && _view.Slots.Count == 0 && _placeholder == null && !App.SettingsFor(this);

    void Place(bool force)
    {
        var sc = CurrentScreen();
        var a = sc.WorkingArea; var f = sc.Bounds;
        _screen = new RECT { Left = f.Left, Top = f.Top, Right = f.Right, Bottom = f.Bottom };
        _scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        // inside our own strip, or at the border of what the taskbar and other strips leave
        if (Cfg.Reserve && _manual != true && !Empty)
        {
            if (_strip == null) { _strip = new ScreenStrip(); _strip.Moved += () => Place(true); }
            if (_strip.Set(Cfg.Edge, _screen, (int)Math.Ceiling((Cfg.Gap + Cfg.Depth + Math.Min(Cfg.Gap, 8)) * _scale)))
            {
                var s = _strip.Rect;
                a = Cfg.Edge switch
                {
                    Edge.Bottom => System.Drawing.Rectangle.FromLTRB(a.Left, a.Top, a.Right, s.Bottom),
                    Edge.Top => System.Drawing.Rectangle.FromLTRB(a.Left, s.Top, a.Right, a.Bottom),
                    Edge.Left => System.Drawing.Rectangle.FromLTRB(s.Left, a.Top, a.Right, a.Bottom),
                    _ => System.Drawing.Rectangle.FromLTRB(a.Left, a.Top, s.Right, a.Bottom)
                };
            }
        }
        else if (_strip != null) { _strip.Dispose(); _strip = null; }
        int t = (int)Math.Ceiling(DockView.Thickness(Cfg) * _scale);
        var r = Cfg.Edge switch
        {
            Edge.Bottom => new RECT { Left = a.Left, Right = a.Right, Bottom = a.Bottom, Top = a.Bottom - t },
            Edge.Top => new RECT { Left = a.Left, Right = a.Right, Top = a.Top, Bottom = a.Top + t },
            Edge.Left => new RECT { Left = a.Left, Right = a.Left + t, Top = a.Top, Bottom = a.Bottom },
            _ => new RECT { Left = a.Right - t, Right = a.Right, Top = a.Top, Bottom = a.Bottom }
        };
        if (!force && r.Equals(_win)) return;
        _win = r;
        Native.SetWindowPos(_hwnd, ZOrder, r.Left, r.Top, r.Width, r.Height, Native.SWP_NOACTIVATE);
        // the window moved: the glass must follow even when the panel keeps its place inside the window
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => PlaceGlass(_view.Body));
        _view.Wake();
    }

    /// <summary>Settings changed: rebuild everything that depends on them.</summary>
    public void Apply()
    {
        _view.Style_ = DockStyle.Load(Cfg.Style, Cfg.Edge, Cfg.Light);
        if (!_iconLook.Equals(IconLook)) { _iconLook = IconLook; ReloadIcons(); }
        if (_view.Style_.Glass && _glass == null)
        {
            _glass = new HwndSource(new HwndSourceParameters("zeithub.panny.glass")
            {
                WindowStyle = unchecked((int)0x80000000),
                ExtendedWindowStyle = Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x8,
                Width = 10, Height = 10
            });
            _glass.CompositionTarget!.BackgroundColor = Colors.Transparent;
            Native.Dwm(_glass.Handle, 33, 2); // rounded corners
        }
        else if (!_view.Style_.Glass && _glass != null) { _glass.Dispose(); _glass = null; }
        if (_glass != null)
        {
            var c = _view.Style_.Fill[0];
            uint a = (uint)Math.Clamp(Cfg.Opacity * 230, 1, 230);
            Native.Acrylic(_glass.Handle, a << 24 | (uint)c.B << 16 | (uint)c.G << 8 | c.R);
            Native.Dwm(_glass.Handle, 20, Cfg.Light ? 0 : 1);
        }
        SyncDesktop(Cfg.HideDesktop);
        SyncHotkey();
        _manual = null;
        _raised = Cfg.OnTop;
        Place(true);
        RefreshWindows();
        PlaceGlass(_view.Body);
        _view.Wake();
    }

    public static readonly (string keys, uint mods, uint key)[] Hotkeys = [("", 0, 0), ("Ctrl+Alt+D", 3, 0x44), ("Ctrl+Alt+Space", 3, 0x20), ("Win+Alt+D", 9, 0x44)];

    /// <summary>False when another program already owns the combination.</summary>
    public bool HotkeyWorks { get; private set; } = true;

    void SyncHotkey()
    {
        var want = App.IsMain(this) ? Cfg.Hotkey : ""; // one key for all docks
        if (_hotkey == want) return;
        Native.UnregisterHotKey(_hwnd, 1);
        _hotkey = want;
        var k = Hotkeys.FirstOrDefault(x => x.keys == _hotkey);
        HotkeyWorks = k.key == 0 || Native.RegisterHotKey(_hwnd, 1, k.mods | 0x4000, k.key);
    }

    /// <summary>Only ever undoes what it did itself: icons the user hid in Windows stay hidden.</summary>
    public static void SyncDesktop(bool hide)
    {
        if (hide != _iconsHidden && Native.ShowDesktopIcons(!hide)) _iconsHidden = hide;
    }
    static bool _iconsHidden;

    bool HasDesktop => _view.Slots.Any(s => s.Pinned && !s.Leaving && Entry.IsDesktop(s.Target.Folder));
    public void Toggle(bool show) => _manual = !show;

    /// <summary>A menu with everything from the desktop, first in the dock.</summary>
    public void AddDesktop()
    {
        if (HasDesktop || App.Docks.Any(d => d.HasDesktop)) return;
        Add(new DockItem { Name = Loc.T("Рабочий стол", "Desktop"), Path = Entry.Desktop, View = FolderView.Menu }, 0);
    }

    void PlaceGlass(Rect b)
    {
        if (_glass == null || b.IsEmpty) return;
        // never past the work area, or the panel would slide over the taskbar
        b.Intersect(new Rect(0, 0, _view.ActualWidth, _view.ActualHeight));
        if (b.IsEmpty || b.Width < 12 || b.Height < 12 || !_shown)
        {
            Native.SetWindowPos(_glass.Handle, IntPtr.Zero, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_HIDEWINDOW | Native.SWP_NOMOVE | Native.SWP_NOSIZE | 4);
            return;
        }
        int x = _win.Left + (int)Math.Round(b.X * _scale), y = _win.Top + (int)Math.Round(b.Y * _scale);
        Native.SetWindowPos(_glass.Handle, _hwnd, x, y, (int)Math.Round(b.Width * _scale), (int)Math.Round(b.Height * _scale), Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
    }

    Point ToView(POINT p) => new((p.X - _win.Left) / _scale, (p.Y - _win.Top) / _scale);

    Point? ViewCursor()
    {
        if (_menuOpen || !_shown) return null;
        var p = Native.Cursor();
        if (_ghost == null && Native.WindowFromPoint(p) != _hwnd) return null; // something is above the dock there
        return ToView(p);
    }

    // ---- hiding ----

    /// <summary>Resting panel, optionally extended to the physical screen edge (over the taskbar).</summary>
    RECT PanelRect(bool toEdge)
    {
        var b = _view.Body;
        if (b.IsEmpty) return default;
        double hi = Cfg.Base + 2 * Cfg.Padding + Cfg.IconSize;
        int X(double v) => _win.Left + (int)(v * _scale);
        int Y(double v) => _win.Top + (int)(v * _scale);
        double w = _view.ActualWidth, h = _view.ActualHeight;
        return Cfg.Edge switch
        {
            Edge.Bottom => new RECT { Left = X(b.Left), Right = X(b.Right), Top = Y(h - hi), Bottom = toEdge ? _screen.Bottom : Y(h - Cfg.Base) },
            Edge.Top => new RECT { Left = X(b.Left), Right = X(b.Right), Top = toEdge ? _screen.Top : Y(Cfg.Base), Bottom = Y(hi) },
            Edge.Left => new RECT { Top = Y(b.Top), Bottom = Y(b.Bottom), Left = toEdge ? _screen.Left : X(Cfg.Base), Right = X(hi) },
            _ => new RECT { Top = Y(b.Top), Bottom = Y(b.Bottom), Left = X(w - hi), Right = toEdge ? _screen.Right : X(w - Cfg.Base) }
        };
    }

    void Tick()
    {
        _tick++;
        if (_tick % 6 == 0)
        {
            var stack = App.StackFor(this);
            if (stack != Cfg.Stack) { Cfg.Stack = stack; Place(true); }
            Place(false);
            if (_ghost == null) RefreshWindows();
            var fg = _view.Foreground;
            bool full = Cfg.HideFullscreen && !WindowList.IsDesktop(fg) && Native.Frame(fg).Covers(_screen) && !(Native.IsZoomed(fg) && Native.HasCaption(fg));
            if (full != _fullscreen) { _fullscreen = full; ShowDock(!full); }
            var panel = PanelRect(false);
            _overlap = Hiding == HideMode.Dodge && Cfg.OnTop && _windows.Any(w => !Native.IsIconic(w.Handle)
                && (Cfg.Dodge == DodgeWhat.Any || (Cfg.Dodge == DodgeWhat.Active ? w.Handle == fg : Native.IsZoomed(w.Handle))) && Native.Frame(w.Handle).Intersects(panel));
        }
        if (_tick % 40 == 1 && _view.Slots.FirstOrDefault(s => s.Item.Kind == ItemKind.RecycleBin) is { } bin)
        {
            bool f = Native.RecycleBinFull();
            if (f != _binFull) { _binFull = f; LoadIcon(bin); }
        }
        if (_tick % 40 == 11 && _view.Slots.FirstOrDefault(s => s.Item.Path == Quick.SoundId) is { } snd)
        {
            bool off = Sound.Volume()?.Muted == true;
            if (off != _muted) { _muted = off; LoadIcon(snd); }
        }
        if (_levelAt != 0 && Environment.TickCount64 - _levelAt > 1500)
        {
            _levelAt = 0;
            foreach (var s in _view.Slots) if (s.Item.Path == Quick.SoundId) s.Badge = 0;
            _view.Wake();
        }
        if (_tick % 40 == 20 && Cfg.FolderLook == FolderLook.Preview)
            foreach (var s in _view.Slots)
                if (s.Target.Folder is { } d && !d.StartsWith(@"\\")) // not over the network
                {
                    var t = Directory.GetLastWriteTimeUtc(d);
                    if (_folderTimes.TryGetValue(d, out var had) && had != t) LoadIcon(s);
                    _folderTimes[d] = t;
                }
        if (_view.Inside || _menuOpen) _outAt = Environment.TickCount64;
        else if (Environment.TickCount64 - _outAt > 2500) Collapse();
        if (!_shown) return;

        var c = Native.Cursor();
        bool hold = _menuOpen || _stack != null || _ghost != null || _placeholder != null || App.SettingsFor(this) || _view.Inside;
        long now = Environment.TickCount64;
        bool covered = !Cfg.OnTop && !_raised;
        if (!hold || covered)
        {
            var z = PanelRect(true);
            if (_view.HideAmount > 0.5 || covered)
            {
                // hidden: only a push against the very edge brings the dock back
                bool push = c.X >= z.Left && c.X < z.Right && c.Y >= z.Top && c.Y < z.Bottom && Cfg.Edge switch
                {
                    Edge.Bottom => c.Y >= _screen.Bottom - 2,
                    Edge.Top => c.Y <= _screen.Top + 1,
                    Edge.Left => c.X <= _screen.Left + 1,
                    _ => c.X >= _screen.Right - 2
                };
                if (!push) _edgeAt = now;
                push &= now - _edgeAt >= Cfg.RevealDelay * 1000;
                if (push) { _manual = null; if (covered) Raise(true); }
                hold |= push;
            }
            else hold = c.X >= z.Left && c.X < z.Right && c.Y >= z.Top && c.Y < z.Bottom && (_view.WantHidden || Hiding == HideMode.Auto || _overlap || !Cfg.OnTop);
        }
        bool may = Hiding == HideMode.Auto || _overlap;
        if (hold || !may && Cfg.OnTop) _leftAt = now;
        bool left = !hold && now - _leftAt > Cfg.HideDelay * 1000;
        if (!Cfg.OnTop && _raised && left) Raise(false);
        bool want = Empty || (_manual ?? (may && left));
        if (want != _view.WantHidden) { _view.WantHidden = want; _view.Wake(); }
        // the mouse can leave without an event when a window opens above the dock
        if (_view.Inside != (ViewCursor() is { } v && _view.HideAmount < 0.5 && _view.Hit(v))) _view.Wake();
    }

    /// <summary>A dock that lives on the desktop comes above the windows while it is in use.</summary>
    void Raise(bool up)
    {
        _raised = up;
        Native.SetWindowPos(_hwnd, ZOrder, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE);
        PlaceGlass(_view.Body);
    }

    public void ShowDock(bool on)
    {
        _shown = on;
        Native.SetWindowPos(_hwnd, ZOrder, 0, 0, 0, 0, Native.SWP_NOACTIVATE | Native.SWP_NOMOVE | Native.SWP_NOSIZE | (on ? Native.SWP_SHOWWINDOW : Native.SWP_HIDEWINDOW));
        PlaceGlass(_view.Body);
        _view.Wake();
    }

    // ---- sound, background programs, power ----

    long _levelAt;

    /// <summary>The wheel over the sound icon; the new level shows on it for a moment.</summary>
    void Louder(Slot s, int by)
    {
        if (Sound.Volume() is not { } v) return;
        if (by > 0 && v.Muted) Mute(s);
        v.Level += by;
        s.Badge = v.Level; _levelAt = Environment.TickCount64;
        _view.Wake();
    }

    void Mute(Slot s)
    {
        if (Sound.Volume() is not { } v) return;
        _muted = v.Muted = !v.Muted;
        LoadIcon(s);
    }

    void OpenQuick(Slot s)
    {
        if (s.Item.Path == Quick.Lock || s.Item.Path == Quick.Sleep) { Quick.Do(s.Item.Path); return; }
        Show(s, a => Quick.Open(s.Item.Path, a, Cfg));
    }

    public bool HasQuick(string id) => Has(id);

    /// <summary>Put one of these into the dock or take it out.</summary>
    public void SetQuick(string id, bool on)
    {
        if (on == Has(id)) return;
        if (on) Add(Quick.Item(id)); else foreach (var s in Pinned.Where(s => s.Item.Path == id)) Remove(s);
    }

    // ---- clicks ----

    void Start(Slot s)
    {
        if (Quick.Is(s.Item.Path)) { OpenQuick(s); return; }
        if (Cfg.Bounce) s.Bounce = 0;
        _view.Wake();
        WindowList.Launch(s.Item);
    }

    void Click(Slot s)
    {
        if (_stack != null)
        {
            var same = _stackSlot == s;
            _stack.Close();
            if (same) return;
        }
        if (Quick.Is(s.Item.Path)) { Collapse(); OpenQuick(s); return; }
        if (s.Parent is { } from && Programs.Is(s.Target.Folder)) { Collapse(); OpenStack(from, s.Target.Folder!, FolderView.Grid); return; }
        if (s.Parent != null) { Collapse(); if (s.Window != IntPtr.Zero) WindowList.Activate(s.Window); else WindowList.Launch(s.Item); return; }
        var view = s.Item.View ?? Cfg.FolderView;
        bool ours = Programs.Is(s.Target.Folder); // nothing for Explorer to show
        if (ours && view == FolderView.Explorer) view = FolderView.Grid;
        if (s.Target.Folder is { } folder && view != FolderView.Explorer && (ours || Keyboard.Modifiers != ModifierKeys.Shift) && Entry.Opens(folder))
        {
            if (view == FolderView.Accordion) Unfold(s, folder); else OpenStack(s, folder, view);
            return;
        }
        if (s is { Windows.Count: 0, Back: { } hidden } && Keyboard.Modifiers != ModifierKeys.Shift) { TrayPanel.Open(hidden); return; }
        if (s.Windows.Count == 0 || Keyboard.Modifiers == ModifierKeys.Shift || !Native.IsWindowVisible(s.Windows[0].Handle)) { Start(s); return; }
        var fg = Native.GetForegroundWindow();
        if (s.Windows.All(w => w.Handle != fg)) WindowList.Activate(s.Windows[0].Handle);
        else if (s.Windows.Count == 1) { if (Cfg.ClickMinimizes) WindowList.Minimize(fg); }
        else Cycle(s);
        RefreshWindows();
    }

    const int UnfoldMax = 12;

    /// <summary>Accordion: the contents of a folder become icons right after it, one by one.</summary>
    async void Unfold(Slot s, string folder)
    {
        if (Collapse() == s) return;
        List<Entry> list;
        try { list = await Task.Run(() => Entry.Read(folder, Cfg.FolderSort)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { App.Error(e.Message); return; }
        int at = _view.Slots.IndexOf(s) + 1, i = 0;
        if (at == 0 || s.Leaving) return;
        Collapse();
        void Put(DockItem item, string builtIn, IntPtr window = default)
        {
            var c = new Slot(item) { Pinned = false, Parent = s, Window = window, Presence = 0, Delay = i * 0.03 };
            c.Target = Target.Of(item);
            Icons.Load(new IconRequest(item.Path, BuiltIn: builtIn, Even: Cfg.EvenIcons, Shape: Cfg.Shape, Light: Cfg.Light, Zooms: true), x => { c.Icon = x; _view.Wake(); });
            _view.Slots.Insert(at + i++, c);
        }
        foreach (var e in list.Take(UnfoldMax)) Put(new DockItem { Path = e.Path, Name = e.Name.Replace('\n', ' ') }, e.Dir ? Entry.Look(e.Path, Cfg) : "", e.Window);
        if (list.Count != 0 && list.Count <= UnfoldMax) { _outAt = Environment.TickCount64; _view.Wake(); return; }
        Put(new DockItem { Path = folder, Name = list.Count == 0 ? Loc.T("Папка пуста", "The folder is empty") : Loc.T($"Ещё {list.Count - UnfoldMax}", $"{list.Count - UnfoldMax} more") }, "more");
        _outAt = Environment.TickCount64;
        _view.Wake();
    }

    /// <summary>Fold everything back; returns the folder that was open.</summary>
    Slot? Collapse()
    {
        Slot? was = null;
        foreach (var x in _view.Slots) if (x is { Parent: { } p, Leaving: false }) { was = p; x.Leaving = true; }
        if (was != null) _view.Wake();
        return was;
    }

    /// <summary>The icon of the open folder closes it on its own, when the button is released.</summary>
    void CloseStack(Slot? unless) { if (_stack != null && _stackSlot != unless) _stack.Close(); }

    void OpenStack(Slot s, string folder, FolderView view) => Show(s, a => new FolderStack(folder, a, Cfg, view));

    void Show(Slot s, Func<RECT, Window> make)
    {
        var r = s.Drawn;
        int X(double v) => _win.Left + (int)(v * _scale);
        int Y(double v) => _win.Top + (int)(v * _scale);
        _stackSlot = s;
        _stack = make(new RECT { Left = X(r.Left), Right = X(r.Right), Top = Y(r.Top), Bottom = Y(r.Bottom) });
        _stack.Closed += (_, _) => { _stack = null; _view.Wake(); };
        _stack.Show();
    }

    /// <summary>The list is front to back, so the last window is the one not seen for longest.</summary>
    void Cycle(Slot s) => WindowList.Activate(s.Windows[^1].Handle);

    void Released()
    {
        // the button may go up far from the last step of a quick drag, or before the first one: look again where the mouse is now
        DragStep();
        var s = _pressed;
        if (_ghost != null) { EndDrag(true); Native.ReleaseCapture(); return; }
        _pressed = null;
        Native.ReleaseCapture();
        if (s != null && _view.At(ToView(Native.Cursor())) == s) Click(s);
    }

    // ---- moving items ----

    void DragStep()
    {
        if (_pressed == null || _pressed.Parent != null) return;
        var p = ToView(Native.Cursor());
        if (_ghost == null)
        {
            if (Cfg.Locked || (p - _pressedAt).Length < 7) return;
            Collapse();
            _view.Dragging = true;
            _pressed.Hidden = true;
            _ghost = new Ghost(_pressed.Item.Kind == ItemKind.Separator ? _view.Line() : _pressed.Icon?.Get(256, false), Cfg.IconSize * 1.15);
            _ghost.Show();
            App.Trace($"dock: carrying {_pressed.Item.Name}");
        }
        var (along, depth) = _view.Local(p);
        _outside = depth > Cfg.Base + 2 * Cfg.Padding + Cfg.IconSize + 70 || depth < -200 || along < -100;
        _over = App.Docks.FirstOrDefault(d => d != this && d.Contains(Native.Cursor()));
        _outside |= _over != null;
        _ghost.MoveTo(Native.Cursor(), _over != null ? Loc.T("Перенести", "Move here") : _outside && _pressed.Pinned ? Loc.T("Убрать", "Remove") : null);
        if (!_view.Slots.Contains(_pressed))
        {
            if (_outside) return;
            _pressed.Presence = 0;
            _view.Slots.Insert(_view.IndexAt(p), _pressed);
        }
        _pressed.Leaving = _outside;
        if (!_outside) _view.Move(_pressed, _view.IndexAt(p));
        _view.Wake();
    }

    void EndDrag(bool commit)
    {
        var s = _pressed!;
        App.Trace($"dock: end {s.Item.Name} commit={commit} outside={_outside} other dock={_over != null} order={string.Join(",", _view.Slots.Where(x => x.Pinned).Select(x => x.Item.Name))}");
        _ghost!.Close();
        _ghost = null;
        _pressed = null;
        _view.Dragging = false;
        s.Hidden = false;
        if (commit && _over is { } to && s.Item.Path != "" | s.Pinned)
        {
            _over = null;
            if (s.Pinned) { s.Hidden = true; s.Leaving = true; SaveItems(); _view.Wake(); }
            else s.Leaving = false; // a running program stays here as well
            to.Accept(s.Item, Native.Cursor());
            return;
        }
        if (commit && _outside && s.Pinned) { s.Hidden = true; Remove(s); return; }
        s.Leaving = false;
        if (!_view.Slots.Contains(s)) _view.Slots.Insert(TailIndex(), s);
        if (commit) s.Pinned = true; // placing a running program is a way to keep it
        SaveItems();
        _view.Wake();
    }

    static bool IsProgram(string p) => p.StartsWith("shell:") || Path.GetExtension(p).ToLowerInvariant() is ".lnk" or ".exe" or ".url" or ".appref-ms";

    void OnDrag(object o, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        var p = e.GetPosition(_view);
        var files = e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] ?? [] : [];
        if (files.Length == 0 && !e.Data.GetDataPresent(FolderStack.Dragged) && !e.Data.GetDataPresent("Shell IDList Array") && !e.Data.GetDataPresent(DataFormats.UnicodeText)) return;

        // over the middle of an icon: give the files to it; between icons: a new item
        double a = _view.Local(p).along;
        _dropTarget = files.Length == 0 ? null : _view.Slots.FirstOrDefault(s => !s.Placeholder && !s.Leaving
            && Math.Abs(a - (s.Left + s.Right) / 2) < (s.Right - s.Left) * 0.27
            && (s.Item.Kind == ItemKind.RecycleBin || s.Target.Exe != null && files.All(f => !IsProgram(f)) && File.Exists(s.Target.Exe)));
        if (_dropTarget != null)
        {
            ClearPlaceholder(false);
            e.Effects = _dropTarget.Item.Kind == ItemKind.RecycleBin ? e.AllowedEffects & DragDropEffects.Move : e.AllowedEffects & (DragDropEffects.Copy | DragDropEffects.Link);
        }
        else if (!Cfg.Locked)
        {
            e.Effects = (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : e.AllowedEffects & DragDropEffects.Link;
            if (_placeholder == null) _view.Slots.Insert(_view.IndexAt(p), _placeholder = new Slot(new DockItem()) { Placeholder = true, Presence = 0 });
            else _view.Move(_placeholder, _view.IndexAt(p));
        }
        _view.Dragging = true;
        _view.Wake();
    }

    void ClearPlaceholder(bool stop = true)
    {
        if (_placeholder != null) _placeholder.Leaving = true;
        _placeholder = null;
        if (stop) { _view.Dragging = false; _dropTarget = null; }
        _view.Wake();
    }

    void OnDrop(object o, DragEventArgs e)
    {
        e.Handled = true;
        var own = e.Data.GetData(FolderStack.Dragged) as DockItem;
        var paths = own != null ? [own.Path] : Native.DroppedPaths(e.Data);
        if (_dropTarget is { } t)
        {
            ClearPlaceholder();
            if (t.Item.Kind != ItemKind.RecycleBin) { t.Bounce = 0; WindowList.OpenWith(t.Target.Exe!, paths); return; }
            // answer the drag source first: it waits for us, and the shell may show a dialog
            e.Effects = DragDropEffects.None;
            Dispatcher.BeginInvoke(() => Recycle(paths));
            return;
        }
        int at = _placeholder != null ? _view.Slots.IndexOf(_placeholder) : -1;
        if (_placeholder != null) _view.Slots.Remove(_placeholder);
        ClearPlaceholder();
        if (Cfg.Locked) return;
        e.Effects = (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : DragDropEffects.Link;
        foreach (var p in paths)
        {
            Add(own ?? Config.FromPath(p), at);
            if (at >= 0) at++;
        }
    }

    static void Recycle(List<string> paths)
    {
        foreach (var p in paths)
            try
            {
                if (Directory.Exists(p)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(p, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                else if (File.Exists(p)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { App.Error(e.Message); return; }
    }

    // ---- menus ----

    static MenuItem Item(string text, Action act, bool check = false)
    {
        var m = new MenuItem { Header = text.Replace("_", "__"), IsChecked = check };
        m.Click += (_, _) => act();
        return m;
    }

    bool Has(string path) => Pinned.Any(s => s.Item.Path == path);

    /// <summary>One folder for everything that is open, in front of the program folders; the loose icons of running programs leave this dock.</summary>
    public void AddRunning()
    {
        Cfg.Running = false;
        if (!Has(Running.Path))
        {
            int at = _view.Slots.FindIndex(s => s.Item.Path.StartsWith(Programs.Root));
            Add(new DockItem { Path = Running.Path, Name = Running.Title, View = FolderView.Grid }, at);
        }
        else { Cfg.Save(); RefreshWindows(); }
        App.RefreshSettings();
    }

    /// <summary>Open programs as icons of this dock again, instead of the folder.</summary>
    public void ShowRunning()
    {
        foreach (var s in Pinned.Where(s => s.Item.Path == Running.Path)) { s.Leaving = true; }
        Cfg.Running = !App.Configs.Any(c => c != Cfg && c is { Running: true, Closed: false });
        SaveItems();
        RefreshWindows();
        _view.Wake();
        App.RefreshSettings();
    }

    /// <summary>All installed programs, one folder for each category, and one with everything.</summary>
    public void AddPrograms()
    {
        var all = Programs.Read(Programs.Root).Where(e => e.Path != Programs.Folder("extra")).Select(e => new DockItem { Path = e.Path, Name = e.Name, View = FolderView.Grid }).ToList();
        all.Add(new DockItem { Path = Programs.Root, Name = Programs.Title(Programs.Root), View = FolderView.Menu });
        // the folder was split in two; a name given by the user stays
        foreach (var s in _view.Slots) if (s.Item.Path == Programs.Folder("net") && s.Item.Name is "Интернет и общение" or "Internet and chat") s.Item.Name = Programs.Title(s.Item.Path);
        int t = TailIndex();
        if (!_view.Slots.Any(s => s.Item.Path.StartsWith(Programs.Root)) && t > 0 && _view.Slots[t - 1].Item.Kind != ItemKind.Separator) Add(new DockItem { Kind = ItemKind.Separator });
        for (int i = 0; i < all.Count; i++)
        {
            if (Has(all[i].Path)) continue;
            int next = _view.Slots.FindIndex(s => !s.Leaving && all.Skip(i + 1).Any(x => x.Path == s.Item.Path));
            Add(all[i], next);
        }
        SaveItems();
    }

    /// <summary>The desktop, This PC and Control Panel in front, the programs by category at the end; what is there already stays.</summary>
    public void Organize()
    {
        if (!File.Exists(Cfg.FilePath + ".before")) File.Copy(Cfg.FilePath, Cfg.FilePath + ".before");
        int at = HasDesktop ? _view.Slots.FindIndex(s => Entry.IsDesktop(s.Target.Folder)) + 1 : 0;
        foreach (var p in Places().Take(2)) if (!Has(p.Path)) Add(p, at++);
        AddPrograms();
    }

    /// <summary>The setup asked to fill the dock: shortcuts from the desktop, the desktop itself, then the programs by category.</summary>
    public void AutoFill()
    {
        const int enough = 10; // the rest is one click away in the Desktop menu
        var known = Pinned.Where(s => s.Item.Kind == ItemKind.App).ToList();
        int count = known.Count(s => s.Target.Folder == null);
        var names = known.Select(s => s.Item.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var exes = known.Where(s => s.Target is { Exe: not null, HasArgs: false }).Select(s => s.Target.Exe!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var d in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
            foreach (var f in Directory.GetFiles(Environment.GetFolderPath(d)).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".lnk" or ".url").OrderBy(f => File.GetCreationTimeUtc(f)))
            {
                var name = Path.GetFileNameWithoutExtension(f);
                var t = Target.Of(new DockItem { Path = f });
                // only programs and games that are really there; our own dock and uninstallers are of no use in it
                bool url = f.EndsWith(".url", StringComparison.OrdinalIgnoreCase);
                if (count >= enough || !url && (t.Exe == null ? t.AppId == null : !File.Exists(t.Exe)) || t.Folder != null
                    || name.StartsWith("zeithub.panny", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(t.Exe ?? "").StartsWith("unins", StringComparison.OrdinalIgnoreCase)
                    || t is { Exe: not null, HasArgs: false } && !exes.Add(t.Exe) || !names.Add(name)) continue;
                Add(Config.FromPath(f)); count++;
            }
        AddDesktop();
        Organize();
    }

    /// <summary>Folders, documents and system places have a Windows menu worth showing; programs get ours.</summary>
    static bool HasShellMenu(Slot s) => s.Item.Kind == ItemKind.RecycleBin || s.Item.Kind == ItemKind.App && (s.Target.Folder != null
        || File.Exists(s.Item.Path) && !IsProgram(s.Item.Path)
        || s.Item.Path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && !s.Item.Path.StartsWith("shell:AppsFolder", StringComparison.OrdinalIgnoreCase));

    void ShowShellMenu(Slot s, bool ownLines)
    {
        List<MenuLine>? own = null;
        if (ownLines)
        {
            own = [];
            if (s.Pinned)
            {
                if (s.Target.Folder != null)
                {
                    MenuLine Way(string t, FolderView? v) => new(t, () => { s.Item.View = v; SaveItems(); }, s.Item.View == v);
                    own.Add(new(Loc.T("Как раскрывать", "Open as"), Sub: [Way(Loc.T("Как в настройках", "As in settings"), null), .. SettingsWindow.FolderViews.Select(x => Way(x.Item2, x.Item1))]));
                }
                own.Add(new(Loc.T("Изменить в доке…", "Edit in dock…"), () => Dispatcher.BeginInvoke(() => Edit(s))));
                own.Add(new(Loc.T("Убрать из дока", "Remove from dock"), () => Remove(s)));
            }
            else own.Add(new(Loc.T("Оставить в доке", "Keep in dock"), () => Pin(s)));
            own.Add(new(Loc.T("Настройки дока", "Dock settings"), () => Dispatcher.BeginInvoke(() => App.OpenSettings(this))));
            // our own lines in one place, so that the rest is the menu everybody knows
            own = [new(Loc.T("В доке", "In the dock"), Sub: own)];
            if (s.Target.Folder == Entry.Computer || s.Item.Path == ControlPanel) own.Add(new(Loc.T("Инструменты", "Tools"), Sub: Tools()));
        }
        _menuOpen = true;
        try { ShellMenu.Show(Programs.Is(s.Target.Folder) ? "" : s.Target.Folder ?? s.Item.Path, Native.Cursor(), own, Keyboard.Modifiers == ModifierKeys.Shift); }
        catch (Exception e) { App.Log(e); }
        _menuOpen = false;
        _view.Wake();
    }

    public const string ControlPanel = "shell:ControlPanelFolder";

    /// <summary>What people look for in the menu of the Start button.</summary>
    static List<MenuLine> Tools()
    {
        static MenuLine T(string ru, string en, string path) => new(Loc.T(ru, en), () => WindowList.Launch(new DockItem { Name = Loc.T(ru, en), Path = path.Contains(':') ? path : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), path) }));
        return
        [
            T("Управление компьютером", "Computer Management", "compmgmt.msc"), T("Диспетчер устройств", "Device Manager", "devmgmt.msc"), T("Управление дисками", "Disk Management", "diskmgmt.msc"),
            T("Службы", "Services", "services.msc"), T("Диспетчер задач", "Task Manager", "taskmgr.exe"), new(""),
            T("Удаление программ", "Uninstall programs", "appwiz.cpl"), T("Сетевые подключения", "Network connections", "ncpa.cpl"), T("Электропитание", "Power options", "powercfg.cpl"), T("Звук", "Sound", "mmsys.cpl"), new(""),
            T("О компьютере", "About this PC", "ms-settings:about"), T("Параметры", "Settings", "ms-settings:")
        ];
    }

    /// <summary>Places that are not files: ready to be added in one click.</summary>
    static IEnumerable<DockItem> Places()
    {
        var sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
        yield return new() { Name = Loc.T("Этот компьютер", "This PC"), Path = Entry.Computer, View = FolderView.Grid };
        yield return new() { Name = Loc.T("Панель управления", "Control Panel"), Path = ControlPanel };
        yield return new() { Name = Loc.T("Параметры", "Settings"), Path = @"shell:AppsFolder\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel" };
        yield return new() { Name = Loc.T("Сеть", "Network"), Path = "shell:NetworkPlacesFolder" };
        yield return new() { Name = Loc.T("Диспетчер задач", "Task Manager"), Path = Path.Combine(sys, "taskmgr.exe") };
        yield return new() { Name = Loc.T("Загрузки", "Downloads"), Path = Entry.Downloads };
        yield return new() { Name = Loc.T("Документы", "Documents"), Path = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        yield return new() { Name = Loc.T("Заблокировать", "Lock"), Path = Path.Combine(sys, "rundll32.exe"), Args = "user32.dll,LockWorkStation", Icon = Path.Combine(sys, "credwiz.exe") };
    }

    public void ShowMenu(Slot? s)
    {
        if (s != null && HasShellMenu(s)) { ShowShellMenu(s, true); return; }
        var m = new ContextMenu();
        void Line() { if (m.Items.Count > 0 && m.Items[^1] is not Separator) m.Items.Add(new Separator()); }
        if (s != null)
        {
            foreach (var w in s.Windows.Take(12))
                m.Items.Add(Item(w.Title.Length > 50 ? w.Title[..50] + "…" : w.Title, () => WindowList.Activate(w.Handle), w.Handle == _view.Foreground));
            Line();
            if (s.Item.Kind == ItemKind.RecycleBin)
            {
                m.Items.Add(Item(Loc.T("Открыть", "Open"), () => WindowList.Launch(s.Item)));
                var e = Item(Loc.T("Очистить корзину…", "Empty Recycle Bin…"), () => Native.SHEmptyRecycleBin(_hwnd, null, 0));
                e.IsEnabled = Native.RecycleBinFull();
                m.Items.Add(e);
            }
            else if (Quick.Is(s.Item.Path))
            {
                m.Items.Add(Item(Quick.Asks(s.Item.Path) ? s.Item.Name + "…" : s.Item.Path is Quick.Sleep or Quick.Lock ? s.Item.Name : Loc.T("Открыть", "Open"), () => Start(s)));
                if (s.Item.Path == Quick.SoundId && Sound.Volume() is { } v) m.Items.Add(Item(Loc.T("Без звука", "Mute"), () => Mute(s), v.Muted));
                if (s.Item.Path == Quick.Tray) m.Items.Add(Item(Loc.T("Значки Windows", "Windows icons"), Native.OpenTray));
            }
            else
            {
                if (s.Target.Folder is { } dir) m.Items.Add(Item(Loc.T("Открыть в Проводнике", "Open in Explorer"), () => Process.Start("explorer.exe", $"\"{dir}\"")));
                else m.Items.Add(Item(s.Windows.Count > 0 ? Loc.T("Новое окно", "New window") : Loc.T("Открыть", "Open"), () => { if (s is { Windows.Count: 0, Back: { } h }) TrayPanel.Open(h); else Start(s); }));
                var file = s.Target.Exe ?? s.Item.Path;
                if (File.Exists(file) || Directory.Exists(file))
                    m.Items.Add(Item(Loc.T("Показать в папке", "Show in folder"), () => Process.Start("explorer.exe", $"/select,\"{file}\"")));
                if (s.Windows.Count > 0)
                    m.Items.Add(Item(s.Windows.Count == 1 ? Loc.T("Закрыть окно", "Close window") : Loc.T("Закрыть все окна", "Close all windows"), () => s.Windows.ForEach(w => WindowList.Close(w.Handle))));
                else if (s.Back is { } b)
                {
                    m.Items.Add(Item(Loc.T("Завершить…", "End…"), () => Dispatcher.BeginInvoke(() => TrayPanel.End(this, b))));
                    if (!s.Pinned) m.Items.Add(Item(Loc.T("Не показывать здесь", "Do not show here"), () => { Cfg.NoBackground = [.. Cfg.NoBackground, b.Exe]; Cfg.Save(); RefreshWindows(); App.RefreshSettings(); }));
                }
            }
            if (s.Item.Kind == ItemKind.App && !Quick.Is(s.Item.Path) && !s.Item.Path.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                m.Items.Add(Item(Loc.T("Меню Windows…", "Windows menu…"), () => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => ShowShellMenu(s, false))));
            Line();
            if (!s.Pinned) m.Items.Add(Item(Loc.T("Оставить в доке", "Keep in dock"), () => Pin(s)));
            else
            {
                if (s.Target.Folder != null)
                {
                    var how = new MenuItem { Header = Loc.T("Как раскрывать", "Open as") };
                    void Way(string t, FolderView? v) => how.Items.Add(Item(t, () => { s.Item.View = v; SaveItems(); }, s.Item.View == v));
                    Way(Loc.T("Как в настройках", "As in settings"), null);
                    foreach (var (v, t) in SettingsWindow.FolderViews) Way(t, v);
                    m.Items.Add(how);
                }
                m.Items.Add(Item(Loc.T("Изменить…", "Edit…"), () => Edit(s)));
                m.Items.Add(Item(Loc.T("Убрать из дока", "Remove from dock"), () => Remove(s)));
            }
            Line();
        }
        else if (_view.Slots.FirstOrDefault(x => x.Item.Kind == ItemKind.Separator && _view.Inside && x.Drawn.Contains(ToView(Native.Cursor()))) is { } sep)
        {
            m.Items.Add(Item(Loc.T("Убрать разделитель", "Remove separator"), () => Remove(sep)));
            Line();
        }
        if (s == null && _removed.TryPeek(out var last)) m.Items.Add(Item(last.item.Kind == ItemKind.Separator ? Loc.T("Вернуть разделитель", "Bring back the separator") : Loc.T($"Вернуть «{last.item.Name}»", $"Bring back \"{last.item.Name}\""), BringBack));
        var add = new MenuItem { Header = Loc.T("Добавить", "Add") };
        AddMenu(add.Items);
        m.Items.Add(add);
        if (s == null)
        {
            void Set(Action a) { a(); Cfg.Save(); App.Share(this); App.ThemeChanged(Cfg); Apply(); App.RefreshSettings(); }
            MenuItem Pick<T>(string title, (T v, string t)[] options, T now, Action<T> set)
            {
                var top = new MenuItem { Header = title };
                foreach (var (v, t) in options) top.Items.Add(Item(t, () => Set(() => set(v)), Equals(v, now)));
                return top;
            }
            Line();
            var docks = new MenuItem { Header = Loc.T("Доки", "Docks") };
            docks.Items.Add(Item(Loc.T("Новый док", "New dock"), () => App.AddDock(this)));
            docks.Items.Add(Item(Loc.T("Док только для запущенных", "Dock for running programs only"), () => App.AddDock(this, true)));
            foreach (var c in App.Configs) docks.Items.Add(Item(c.Title, () => { if (!c.Closed) App.CloseDock(c); else App.OpenDock(c); }, !c.Closed));
            docks.Items.Add(new Separator());
            var del = Item(Loc.T("Удалить этот док…", "Delete this dock…"), () => App.RemoveDock(this));
            del.IsEnabled = App.CanRemove;
            docks.Items.Add(del);
            m.Items.Add(docks);
            m.Items.Add(Pick(Loc.T("Прятать док", "Hide the dock"), SettingsWindow.HideModes, Hiding, v => { Cfg.Hide = v; if (v != HideMode.Never) Cfg.Reserve = false; }));
            m.Items.Add(Pick(Loc.T("Поверх окон или под ними", "Above or below windows"), SettingsWindow.Layers, Cfg.Layer, v => Cfg.Layer = v));
            m.Items.Add(Pick(Loc.T("Край экрана", "Screen edge"), SettingsWindow.Edges, Cfg.Edge, v => Cfg.Edge = v));
            m.Items.Add(Pick(Loc.T("Тема", "Theme"), SettingsWindow.Themes, Cfg.Theme, v => Cfg.Theme = v));
            m.Items.Add(Pick(Loc.T("Стиль", "Style"), [.. DockStyle.All(Cfg.Light).Select(x => (x.Id, x.Name))], Cfg.Style, v => Cfg.Style = v));
            Line();
            m.Items.Add(Item(Cfg.HideDesktop ? Loc.T("Показать значки рабочего стола", "Show the desktop icons") : Loc.T("Скрыть значки рабочего стола", "Hide the desktop icons"),
                () => Set(() => { Cfg.HideDesktop = !Cfg.HideDesktop; if (Cfg.HideDesktop) AddDesktop(); })));
            m.Items.Add(Item(Cfg.Locked ? Loc.T("Разрешить перетаскивание", "Unlock the items") : Loc.T("Запретить перетаскивание", "Lock the items"), () => Set(() => Cfg.Locked = !Cfg.Locked)));
            Line();
        }
        if (Updater.Found is { } news) m.Items.Add(Item(Loc.T($"Обновить до {news.Version}", $"Update to {news.Version}"), () => Dispatcher.BeginInvoke(App.OpenUpdates)));
        m.Items.Add(Item(Loc.T("Настройки", "Settings"), () => App.OpenSettings(this)));
        if (App.Docks.Count > 1) m.Items.Add(Item(Loc.T($"Закрыть «{Cfg.Title}»", $"Close \"{Cfg.Title}\""), () => App.CloseDock(Cfg)));
        m.Items.Add(Item(App.Docks.Count > 1 ? Loc.T("Выйти из всех доков", "Quit all docks") : Loc.T("Выход", "Quit"), () => Application.Current.Shutdown()));

        _menuOpen = true;
        m.Closed += (_, _) => { _menuOpen = false; _view.Wake(); };
        m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        // without focus the menu would never learn about a click elsewhere
        Native.SetForegroundWindow(_hwnd);
        m.IsOpen = true;
        _view.Wake();
    }

    // ---- the item list in settings ----

    public List<Slot> Pinned => [.. _view.Slots.Where(s => s.Pinned && !s.Leaving && !s.Placeholder)];
    public void RemoveItem(Slot s) => Remove(s);

    public void MoveItem(Slot s, int by)
    {
        var l = Pinned;
        int to = l.IndexOf(s) + by;
        if (to < 0 || to >= l.Count) return;
        int at = _view.Slots.IndexOf(l[to]);
        _view.Move(s, by > 0 ? at + 1 : at);
        SaveItems();
    }

    public void AddMenu(ItemCollection to)
    {
        to.Add(Item(Loc.T("Программу…", "Program…"), () => { var d = new AppPicker(); if (d.ShowDialog() == true) foreach (var i in d.Picked) Add(i); }));
        to.Add(Item(Loc.T("Файл…", "File…"), () => { var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, DereferenceLinks = false }; if (d.ShowDialog() == true) foreach (var f in d.FileNames) Add(Config.FromPath(f)); }));
        to.Add(Item(Loc.T("Папку…", "Folder…"), () => { var d = new Microsoft.Win32.OpenFolderDialog(); if (d.ShowDialog() == true) Add(Config.FromPath(d.FolderName)); }));
        if (_view.Slots.All(x => x.Leaving || !Entry.IsDesktop(x.Target.Folder))) to.Add(Item(Loc.T("Рабочий стол", "Desktop"), AddDesktop));
        var places = new MenuItem { Header = Loc.T("Системное", "System") };
        foreach (var p in Places()) places.Items.Add(Item(p.Name, () => Add(p)));
        to.Add(places);
        var quick = new MenuItem { Header = Loc.T("Звук, фон, питание", "Sound, background, power") };
        foreach (var id in Quick.Items) quick.Items.Add(Item(Quick.Title(id), () => SetQuick(id, !Has(id)), Has(id)));
        to.Add(quick);
        to.Add(Has(Running.Path) ? Item(Loc.T("Запущенные программы значками, а не папкой", "Running programs as icons, not a folder"), ShowRunning) : Item(Loc.T("Запущенные программы одной папкой", "Running programs in one folder"), AddRunning));
        var apps = new MenuItem { Header = Loc.T("Программы по категориям", "Programs by category") };
        apps.Items.Add(Item(Loc.T("Добавить всё сразу", "Add them all"), AddPrograms));
        apps.Items.Add(Item(Programs.Title(Programs.Root), () => Add(new DockItem { Path = Programs.Root, Name = Programs.Title(Programs.Root), View = FolderView.Menu })));
        foreach (var (key, title) in Programs.Categories) apps.Items.Add(Item(title, () => Add(new DockItem { Path = Programs.Folder(key), Name = title, View = FolderView.Grid })));
        to.Add(apps);
        to.Add(Item(Loc.T("Разделитель", "Separator"), () => Add(new DockItem { Kind = ItemKind.Separator })));
        if (_view.Slots.All(x => x.Item.Kind != ItemKind.RecycleBin || x.Leaving))
            to.Add(Item(Loc.T("Корзину", "Recycle Bin"), () => Add(Config.Bin(), _view.Slots.Count)));
    }

    public void Edit(Slot s)
    {
        if (new ItemDialog(s.Item).ShowDialog() != true) return;
        s.Target = Target.Of(s.Item);
        LoadIcon(s);
        SaveItems();
        RefreshWindows();
        _view.Wake();
    }
}

/// <summary>The icon under the cursor while an item is being moved.</summary>
sealed class Ghost : Window
{
    readonly TextBlock _text;
    readonly Border _label;
    readonly double _size;

    public Ghost(ImageSource? icon, double size)
    {
        _size = size;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; Topmost = true; ResizeMode = ResizeMode.NoResize;
        Width = 160; Height = size + 40;
        Left = Top = -5000;
        _text = new TextBlock { Foreground = Brushes.White, FontSize = 12.5, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI") };
        _label = new Border { Child = _text, Background = new SolidColorBrush(Color.FromArgb(240, 22, 24, 28)), CornerRadius = new CornerRadius(8), Padding = new Thickness(11, 4, 11, 6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Hidden };
        var img = new Image { Source = icon, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Bottom };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        Content = new Grid { Children = { img, _label } };
        SourceInitialized += (_, _) => Native.AddExStyle(new WindowInteropHelper(this).Handle, Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
    }

    public void MoveTo(POINT p, string? text)
    {
        _label.Visibility = text == null ? Visibility.Hidden : Visibility.Visible;
        if (text != null) _text.Text = text;
        double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Native.SetWindowPos(new WindowInteropHelper(this).Handle, Native.HWND_TOPMOST, p.X - (int)(80 * k), p.Y - (int)((40 + _size / 2) * k), 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }
}
