using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Panny;

public enum FolderView { Grid, Fan, List, Accordion, Explorer, Menu }
public enum FolderSort { Name, Date, Type }
public enum FolderLook { Folder, Preview }

public sealed record Entry(string Path, bool Dir, string Title = "", string Section = "")
{
    /// <summary>"This PC": drives and the user's own folders instead of files on a disk.</summary>
    public const string Computer = "shell:MyComputerFolder";
    public static bool Opens(string path) => path == Computer || Programs.Is(path) || Directory.Exists(path);
    public bool IsDrive => Path.Length <= 3 && Path.EndsWith(@":\");

    /// <summary>Set for an open window: a click brings it to the front.</summary>
    public IntPtr Window { get; init; }

    static List<Entry> ReadComputer()
    {
        var l = new List<Entry>();
        foreach (var d in DriveInfo.GetDrives())
            try
            {
                if (!d.IsReady) continue;
                var letter = d.Name.TrimEnd('\\');
                var free = d.AvailableFreeSpace / 1073741824.0;
                l.Add(new Entry(d.Name, true, $"{(d.VolumeLabel != "" ? d.VolumeLabel + " " : "")}({letter})\n" + Loc.T($"{free:0} ГБ своб.", $"{free:0} GB free")));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // a card reader or a locked disk
        foreach (var f in new[] { Desktop, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Downloads,
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) })
            if (Directory.Exists(f)) l.Add(new Entry(f, true, Native.DisplayName(f) ?? ""));
        return l;
    }

    public static string Downloads => global::System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    public string Name => Title != "" ? Title : Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || Path.EndsWith(".url", StringComparison.OrdinalIgnoreCase)
        ? global::System.IO.Path.GetFileNameWithoutExtension(Path) : global::System.IO.Path.GetFileName(Path);

    public static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static bool IsDesktop(string? path) => path != null && path.TrimEnd('\\').Equals(Desktop, StringComparison.OrdinalIgnoreCase);

    /// <summary>Which of our own pictures stands for a folder; empty: the system one.</summary>
    public static string Look(string path, Config c) => path == Programs.Root ? "apps" : Programs.Is(path) ? "preview" : path == Computer || path.Length <= 3 || !c.OwnIcons ? "" : IsDesktop(path) ? "desktop" : "folder";

    /// <summary>0 programs, 1 folders, 2 other files.</summary>
    public int Group => Dir ? 1 : global::System.IO.Path.GetExtension(Path).ToLowerInvariant() is ".lnk" or ".exe" or ".url" or ".cmd" or ".bat" or ".appref-ms" ? 0 : 2;

    /// <summary>The user's own order first, whatever is new after it.</summary>
    public static List<Entry> Arrange(string folder, IEnumerable<Entry> list)
    {
        if (App.Configs.FirstOrDefault()?.Order.GetValueOrDefault(folder) is not { } order) return [.. list];
        var at = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < order.Count; i++) at.TryAdd(order[i], i);
        return [.. list.OrderBy(e => at.GetValueOrDefault(e.Path, int.MaxValue))];
    }

    public static List<Entry> Read(string path, FolderSort sort) => Programs.Is(path) ? Programs.Read(path) : Arrange(path, ReadSorted(path, sort));

    static List<Entry> ReadSorted(string path, FolderSort sort)
    {
        if (path == Computer) return ReadComputer();
        var dirs = new List<string> { path };
        // what one sees on the desktop is two folders: the user's own and the one shared by everybody
        if (IsDesktop(path) && Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory) is { Length: > 0 } common && Directory.Exists(common)) dirs.Add(common);
        var all = dirs.SelectMany(d => new DirectoryInfo(d).EnumerateFileSystemInfos()).Where(i => (i.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0).Take(5000).ToList();
        static bool D(FileSystemInfo i) => (i.Attributes & FileAttributes.Directory) != 0;
        IEnumerable<FileSystemInfo> l = sort switch
        {
            FolderSort.Date => all.OrderByDescending(i => i.LastWriteTimeUtc),
            FolderSort.Type => all.OrderByDescending(D).ThenBy(i => i.Extension, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => all.OrderByDescending(D).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
        };
        return [.. l.Select(i => new Entry(i.FullName, D(i)))];
    }
}

/// <summary>A folder opened next to its icon: tiles, a fan, or a list whose subfolders unfold in place.</summary>
public sealed class FolderStack : Window
{
    const int Max = 300, FanMax = 9;
    const double FanW = 460, FanStep = 54, FanIcon = 44;
    readonly string _root;
    readonly RECT _anchor;
    readonly Config _c;
    readonly FolderView _view;
    readonly Panel _items;
    readonly TextBlock _title = Ui.Text("", false, 14), _note = Ui.Text("", true, 12);
    readonly Button? _back, _explorer;
    string _path = "";
    readonly Stack<string> _history = [];
    bool _menu;
    readonly global::System.Windows.Threading.DispatcherTimer _watch = new(global::System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
    List<Entry> _shown = [];
    bool _closing;
    TextBox? _find;
    List<Entry> _all = [];

    public FolderStack(string path, RECT anchor, Config c, FolderView view)
    {
        _root = path; _anchor = anchor; _c = c;
        // a fan needs height, and at the side edges there is only width: Apple shows tiles there too
        _view = view == FolderView.Fan && (c.Edge is Edge.Left or Edge.Right || Programs.Is(path)) ? FolderView.Grid : view;
        Ui.Dress(this);
        Title = "zeithub.panny.folder";
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; Topmost = true; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
        Left = Top = -5000;
        if (_view == FolderView.Fan) Content = _items = new Canvas { Width = FanW, Height = (FanMax + 1) * FanStep + 30 };
        else
        {
            _items = _view == FolderView.Menu ? new StackPanel { Width = 6 * 92 } : _view == FolderView.List ? new StackPanel { Width = 320 } : new WrapPanel();
            _title.FontWeight = FontWeights.SemiBold; _title.TextWrapping = TextWrapping.NoWrap; _title.TextTrimming = TextTrimming.CharacterEllipsis; _title.MaxWidth = 260; _title.HorizontalAlignment = HorizontalAlignment.Left;
            _back = Ui.Button("←", Back);
            _back.Padding = new Thickness(9, 4, 9, 4); _back.Margin = new Thickness(0, 0, 10, 0); _back.ToolTip = Loc.T("Назад", "Back"); _back.Visibility = Visibility.Collapsed;
            var open = Ui.Button(Loc.T("В Проводнике", "In Explorer"), () => { Explore(_path); Close(); });
            open.Padding = new Thickness(10, 4, 10, 4); open.Margin = new Thickness(12, 0, 0, 0); open.FontSize = 12;
            _explorer = open;
            var head = new DockPanel { Margin = new Thickness(4, 0, 4, 8) };
            DockPanel.SetDock(_back, Dock.Left); DockPanel.SetDock(open, Dock.Right);
            head.Children.Add(_back); head.Children.Add(open); head.Children.Add(_title);
            _note.Margin = new Thickness(6, 4, 6, 4);
            var p = new DockPanel();
            DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(_note, Dock.Bottom);
            p.Children.Add(head);
            if (_view == FolderView.Menu)
            {
                _find = new TextBox { Margin = new Thickness(2, 0, 2, 8) };
                global::System.Windows.Automation.AutomationProperties.SetName(_find, Loc.T("Поиск", "Search"));
                _find.TextChanged += (_, _) => Sections(false);
                DockPanel.SetDock(_find, Dock.Top);
                p.Children.Add(_find);
            }
            p.Children.Add(_note);
            p.Children.Add(new ScrollViewer { Content = _items, MaxHeight = _view == FolderView.Menu ? 560 : 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var card = new Border { Child = p, Background = Ui.Res("Card"), BorderBrush = Ui.Res("Stroke"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(12) };
            Content = card;
            Appear(card, 0, c.Edge == Edge.Top ? -14 : 14);
        }
        SourceInitialized += (_, _) => Native.AddExStyle(new WindowInteropHelper(this).Handle, Native.WS_EX_TOOLWINDOW);
        if (_view != FolderView.Fan) AcceptTiles();
        SizeChanged += (_, _) => Place();
        Loaded += (_, _) => { Place(); Native.SetForegroundWindow(new WindowInteropHelper(this).Handle); Go(_root); _find?.Focus(); };
        Closing += (_, _) => { _closing = true; _watch.Stop(); };
        // Windows does not always give us the focus, and without it "Deactivated" never comes: watch the mouse and the front window as well
        Native.MouseDown();
        bool was = true;
        var front = IntPtr.Zero;
        _watch.Tick += (_, _) =>
        {
            bool down = Native.MouseDown(), press = down && !was;
            was = down;
            var fg = Native.GetForegroundWindow();
            bool switched = front != IntPtr.Zero && fg != IntPtr.Zero && fg != front && !Native.Mine(fg);
            if (fg != IntPtr.Zero) front = fg;
            if (_closing || _menu) return;
            // a press on the dock itself is the dock's business
            if (switched || press && !Native.Mine(Native.WindowFromPoint(Native.Cursor()))) Close();
        };
        _watch.Start();
        Deactivated += (_, _) => { if (!_closing && !_menu) Close(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key == Key.Enter && _find is { IsKeyboardFocused: true, Text: not "" } && Found().FirstOrDefault() is { } hit) { e.Handled = true; if (hit.Dir) Into(hit.Path); else Open(hit); }
            else if (e.Key == Key.Back && _back is { IsVisible: true } && _find is not { Text: not "" }) Back();
        };
        MouseRightButtonUp += (_, e) => { if (_view != FolderView.Fan) { e.Handled = true; Menu(_path); } };
    }

    public static void Explore(string path) => Process.Start("explorer.exe", Programs.Is(path) ? "shell:AppsFolder" : $"\"{path}\"");

    /// <summary>Fade and slide in, later items a little later.</summary>
    void Appear(FrameworkElement e, int order, double from)
    {
        if (_c.Speed <= 0) return;
        var move = new TranslateTransform(0, from);
        e.RenderTransform = e.RenderTransform is { } t && t != Transform.Identity ? new TransformGroup { Children = { t, move } } : move;
        var time = TimeSpan.FromMilliseconds(220 / _c.Speed); var wait = TimeSpan.FromMilliseconds(Math.Min(order, 24) * 22 / _c.Speed);
        e.Opacity = 0;
        e.BeginAnimation(OpacityProperty, new DoubleAnimation(1, time) { BeginTime = wait });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, time) { BeginTime = wait, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    void Place()
    {
        double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)(ActualWidth * k), h = (int)(ActualHeight * k), g = (int)(10 * k), cx = (_anchor.Left + _anchor.Right) / 2, cy = (_anchor.Top + _anchor.Bottom) / 2;
        int off = _view == FolderView.Fan ? (int)((FanW - 130) * k) : w / 2;
        var (x, y) = _c.Edge switch
        {
            Edge.Bottom => (cx - off, _anchor.Top - g - h),
            Edge.Top => (cx - off, _anchor.Bottom + g),
            Edge.Left => (_anchor.Right + g, cy - h / 2),
            _ => (_anchor.Left - g - w, cy - h / 2)
        };
        var a = global::System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(cx, cy)).WorkingArea;
        x = Math.Clamp(x, a.Left + 4, Math.Max(a.Left + 4, a.Right - w - 4)); y = Math.Clamp(y, a.Top + 4, Math.Max(a.Top + 4, a.Bottom - h - 4));
        Native.SetWindowPos(new WindowInteropHelper(this).Handle, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    async Task<List<Entry>?> Read(string path)
    {
        // a network folder can take a while: not on the interface thread
        try { return await Task.Run(() => Entry.Read(_view == FolderView.Menu && path == Programs.Root ? Programs.Everything : path, _c.FolderSort)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { if (_path == path || _view == FolderView.List) Note(e.Message); return null; }
    }

    void Note(string s)
    {
        if (_view == FolderView.Fan && s != "")
        {
            var pill = Pill(s);
            Canvas.SetRight(pill, 130); Canvas.SetTop(pill, _c.Edge == Edge.Top ? 10 : _items.Height - 50);
            _items.Children.Add(pill);
            return;
        }
        _note.Text = s;
        _note.Visibility = s == "" ? Visibility.Collapsed : Visibility.Visible;
    }

    void Into(string path) { _history.Push(_path); Go(path); }
    void Back() { if (_history.TryPop(out var p)) Go(p); }

    /// <summary>The Windows menu for one of the things shown here.</summary>
    void Menu(string path, Entry? of = null)
    {
        _menu = true;
        bool done, stay = false;
        List<MenuLine>? own = null;
        if (path != _path && App.Docks.FirstOrDefault(d => d.Cfg == _c) is { } dock)
        {
            own = [];
            var e = of ?? _shown.FirstOrDefault(x => x.Path == path);
            var name = e == null ? Path.GetFileName(path) : e.Window != IntPtr.Zero ? Running.NameOf(path) : e.Name;
            if (e is { Window: var win } && win != IntPtr.Zero) own.Add(new(Loc.T("Закрыть окно", "Close window"), () => WindowList.Close(win)));
            if (dock.Pinned.All(s => s.Item.Path != path)) own.Add(new(Loc.T("Закрепить в доке", "Pin to the dock"), () => dock.Add(new DockItem { Path = path, Name = name.Replace('\n', ' ') })));
            if (path.StartsWith("shell:AppsFolder") && Programs.KeyOf(path) is { Length: > 0 } key)
                own.Add(new(Loc.T("Категория", "Category"), Sub: [.. Programs.Categories.Select(c => new MenuLine(c.title, () => { stay = true; App.MoveProgram(dock, path, c.key); }, c.key == key))]));
        }
        else if (path == _path && _c.Order.Keys.Where(k => k == path || path == Programs.Root && Programs.Is(k)).ToList() is { Count: > 0 } mine && App.Docks.FirstOrDefault(d => d.Cfg == _c) is { } dk)
            own = [new(Loc.T("Вернуть обычный порядок", "Back to the usual order"), () => { stay = true; mine.ForEach(k => App.SetOrder(dk, k, null)); })];
        try { done = ShellMenu.Show(Programs.Is(path) ? "" : path, Native.Cursor(), own, Keyboard.Modifiers == ModifierKeys.Shift); }
        catch (Exception e) { App.Log(e); done = false; }
        _menu = false;
        if (_closing) return;
        // a chosen command may have opened a window of its own: do not stay in its way
        if (done && !stay) Close(); else { Native.SetForegroundWindow(new WindowInteropHelper(this).Handle); Activate(); if (stay) Go(_path); }
    }

    async void Go(string path)
    {
        _path = path;
        if (_find is { Text: not "" }) _find.Text = "";
        _all = [];
        _title.Text = Entry.IsDesktop(path) ? Loc.T("Рабочий стол", "Desktop") : path == Entry.Computer ? Loc.T("Этот компьютер", "This PC") : Programs.Is(path) ? Programs.Title(path) : Path.GetFileName(path) is { Length: > 0 } n ? n : path;
        // the program folders exist only here: Explorer would show one heap of all apps
        if (_explorer != null) _explorer.Visibility = Programs.Is(path) ? Visibility.Collapsed : Visibility.Visible;
        if (_back != null) _back.Visibility = _history.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _items.Children.Clear();
        _places.Clear();
        if (_view != FolderView.Fan) Note(Loc.T("Читаю…", "Reading…"));
        if (await Read(path) is not { } list || _path != path || _closing) return;
        _shown = list;
        Note(list.Count == 0 ? path == Running.Path ? Loc.T("Ничего не запущено", "Nothing is running") : Loc.T("Здесь пусто", "Nothing here") : _view != FolderView.Fan && list.Count > Max ? Loc.T($"Показаны первые {Max}, остальное в Проводнике", $"First {Max} shown, the rest is in Explorer") : "");
        if (_view == FolderView.Fan) { Fan(list); return; }
        if (_view == FolderView.Menu) { _all = Programs.Is(path) ? list : [.. list.Take(Max)]; Sections(true); return; }
        if (_view == FolderView.Grid) _items.Width = 92 * Math.Clamp(list.Count, 4, 6);
        int i = 0;
        foreach (var e in list.Take(Max))
        {
            var b = Known(_view == FolderView.List ? Row(e, 0) : Tile(e), e, path == Running.Path ? "" : path);
            if (i < 30) Appear(b, i++, 10);
            _items.Children.Add(b);
        }
    }

    List<Entry> Found() => [.. _all.Where(e => e.Name.Contains(_find!.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).OrderBy(e => e.Section != "" ? 0 : e.Group)];

    string SectionFolder(Entry e) => e.Section == "" ? (_path == Running.Path ? "" : _path) : Programs.Categories.FirstOrDefault(c => _path == Programs.Root && c.title == e.Section).key is { } k ? Programs.Folder(k) : "";

    /// <summary>The start menu look: programs, folders and files under their own headings.</summary>
    void Sections(bool animate)
    {
        _places.Clear();
        _items.Children.Clear();
        if (_all.Count == 0) return;
        var found = Found();
        Note(found.Count == 0 ? Loc.T("Ничего не нашлось", "Nothing found") : "");
        int i = 0;
        foreach (var g in found.GroupBy(e => (e.Section, Group: e.Section != "" ? 0 : e.Group)))
        {
            _items.Children.Add(new TextBlock { Text = g.Key.Section != "" ? g.Key.Section : g.Key.Group switch { 0 => Loc.T("Программы", "Programs"), 1 => Loc.T("Папки", "Folders"), _ => Loc.T("Файлы", "Files") }, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ui.Res("Muted"), Margin = new Thickness(8, 6, 0, 2) });
            var w = new WrapPanel();
            foreach (var e in g) { var b = Known(Tile(e), e, SectionFolder(e)); if (animate && i < 30) Appear(b, i++, 10); w.Children.Add(b); }
            _items.Children.Add(w);
        }
    }

    void Open(Entry e)
    {
        if (e.Window != IntPtr.Zero) { WindowList.Activate(e.Window); Close(); return; }
        WindowList.Launch(new DockItem { Path = e.Path, Name = e.Name });
        Close();
    }

    Image Pic(Entry e, double size)
    {
        var img = new Image { Width = size, Height = size };
        double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Icons.Load(new IconRequest(e.Path, BuiltIn: e.Dir ? Entry.Look(e.Path, _c) : ""), s => img.Source = s?.Get(size * k, true));
        return img;
    }

    static Button Flat(object content, string tip) => new() { Content = content, ToolTip = tip, Style = (Style)Application.Current.Resources["Cell"] };

    // ---- arranging by hand: the dragged tile takes the place of the one under the cursor ----

    /// <summary>What stands behind a tile and in which folder; an empty folder cannot be arranged.</summary>
    readonly Dictionary<Button, (Entry e, string folder)> _places = [];
    Button? _carried;
    string _carriedFrom = "";
    bool _moved, _dropped;

    IEnumerable<Button> Tiles() => _items.Children.OfType<UIElement>().SelectMany(x => x is Panel p ? p.Children.OfType<Button>() : x is Button b ? [b] : []);
    internal Button? TileOf(string name) => Tiles().FirstOrDefault(b => _places.TryGetValue(b, out var x) && x.e.Name == name);

    Button Known(Button b, Entry e, string folder) { _places[b] = (e, folder); return b; }

    internal void Carry(Button b) { _carried = b; _moved = _dropped = false; _carriedFrom = _places.TryGetValue(b, out var x) ? x.folder : ""; }

    /// <summary>The cursor is over another tile.</summary>
    internal void CarryOver(Button target)
    {
        if (_carried is not { } b || target == b || _carriedFrom == "" || _find is { Text: not "" } || !_places.TryGetValue(target, out var t) || t.folder == "") return;
        if (Tiles().Any(x => x.Tag is List<Button>)) return; // rows of an unfolded subfolder are in between
        bool same = target.Parent == b.Parent;
        if (!same && !(t.folder.StartsWith(Programs.Root + "/") && _carriedFrom.StartsWith(Programs.Root + "/"))) return;
        var from = (Panel)b.Parent; var to = (Panel)target.Parent;
        int at = to.Children.IndexOf(target);
        b.BeginAnimation(OpacityProperty, null); b.Opacity = 0.45;
        from.Children.Remove(b);
        to.Children.Insert(Math.Min(at, to.Children.Count), b);
        _places[b] = (_places[b].e, t.folder);
        _moved = true;
    }

    internal void PutDown()
    {
        if (_carried is not { } b || !_moved || App.Docks.FirstOrDefault(d => d.Cfg == _c) is not { } dock) return;
        _dropped = true;
        b.Opacity = 1;
        var (e, folder) = _places[b];
        var order = Tiles().Where(x => _places.TryGetValue(x, out var p) && p.folder == folder).Select(x => _places[x].e.Path).ToList();
        if (folder != _carriedFrom) App.MoveProgram(dock, e.Path, folder[(Programs.Root.Length + 1)..]);
        App.SetOrder(dock, folder, order);
        App.Trace($"folder: {e.Name} placed in {folder} at {order.IndexOf(e.Path)}");
    }

    void AcceptTiles()
    {
        AllowDrop = true;
        void Over(object o, DragEventArgs x)
        {
            x.Handled = true;
            x.Effects = _carried == null ? DragDropEffects.None : DragDropEffects.Copy;
            if (_carried == null) return;
            for (var h = VisualTreeHelper.HitTest(this, x.GetPosition(this))?.VisualHit; h != null; h = VisualTreeHelper.GetParent(h))
                if (h is Button b && _places.ContainsKey(b)) { CarryOver(b); break; }
        }
        PreviewDragEnter += Over; PreviewDragOver += Over;
        PreviewDrop += (_, x) => { x.Handled = true; if (_carried == null) return; x.Effects = DragDropEffects.Copy; _dropped = true; PutDown(); };
    }

    /// <summary>Data format of a thing carried from a folder window to a dock.</summary>
    public const string Dragged = "zeithub.panny.item";

    void Mouse(Button b, Entry e)
    {
        Point? from = null;
        b.PreviewMouseLeftButtonDown += (_, x) => from = x.GetPosition(this);
        b.PreviewMouseLeftButtonUp += (_, _) => from = null;
        b.PreviewMouseMove += (_, x) =>
        {
            if (from is not { } f || x.LeftButton != MouseButtonState.Pressed || (x.GetPosition(this) - f).Length < 7) return;
            from = null;
            x.Handled = true;
            b.ReleaseMouseCapture();
            var data = new DataObject();
            data.SetData(Dragged, new DockItem { Path = e.Path, Name = (e.Window != IntPtr.Zero ? Running.NameOf(e.Path) : e.Name).Replace('\n', ' ') });
            if (File.Exists(e.Path) || Directory.Exists(e.Path)) data.SetData(DataFormats.FileDrop, new[] { e.Path }); // other programs understand this one
            _menu = true; // stay open meanwhile
            Carry(b);
            App.Trace($"folder: carrying {e.Name}");
            DragDropEffects done;
            try { done = DragDrop.DoDragDrop(b, data, DragDropEffects.Copy | DragDropEffects.Link); }
            finally { _menu = false; _carried = null; }
            App.Trace($"folder: done {done} moved={_moved} dropped here={_dropped}");
            if (_closing) return;
            if (_dropped) return;
            if (done != DragDropEffects.None) Close();
            else if (_moved) Go(_path); // given up: everything back
        };
        RightClick(b, e);
    }

    void RightClick(Button b, Entry e) => b.MouseRightButtonUp += (_, x) => { x.Handled = true; Menu(e.Path, e); };

    Button Tile(Entry e)
    {
        var img = Pic(e, 42);
        img.Margin = new Thickness(0, 0, 0, 6);
        var b = Flat(new StackPanel { Children = { img, new TextBlock { Text = e.Name, FontSize = 11.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 32, Width = 82 } } }, e.Name);
        b.Width = 92; b.Padding = new Thickness(4, 8, 4, 6); b.VerticalAlignment = VerticalAlignment.Top;
        b.Click += (_, _) => { if (e.Dir) Into(e.Path); else Open(e); };
        Mouse(b, e);
        return b;
    }

    // ---- list: a subfolder unfolds under its own row ----

    Button Row(Entry e, int level)
    {
        var arrow = new TextBlock { Text = e.Dir ? "›" : "", Width = 16, FontSize = 16, Foreground = Ui.Res("Muted"), TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.58) };
        var img = Pic(e, 22);
        img.Margin = new Thickness(4, 0, 10, 0);
        var text = new TextBlock { Text = e.Name.Replace('\n', ' '), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var p = new DockPanel { Children = { arrow, img, text } };
        var b = Flat(p, e.Name);
        b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.Padding = new Thickness(4 + level * 20, 5, 8, 5);
        Mouse(b, e);
        List<Button>? open = null;
        bool reading = false;
        b.Click += async (_, _) =>
        {
            if (!e.Dir) { Open(e); return; }
            if (open != null) { Fold(open); open = null; arrow.RenderTransform = Transform.Identity; return; }
            if (reading) return;
            reading = true;
            var list = await Read(e.Path);
            reading = false;
            if (list == null) return;
            open = [];
            b.Tag = open;
            arrow.RenderTransform = new RotateTransform(90);
            int at = _items.Children.IndexOf(b) + 1, i = 0;
            foreach (var x in list.Take(Max))
            {
                var r = Row(x, level + 1);
                open.Add(r);
                _items.Children.Insert(at++, r);
                if (i < 30) Appear(r, i++, -10);
            }
        };
        return b;
    }

    void Fold(List<Button> rows)
    {
        foreach (var r in rows)
        {
            if (r.Tag is List<Button> inner) Fold(inner);
            _items.Children.Remove(r);
        }
    }

    // ---- fan ----

    Border Pill(string text) => new()
    {
        Background = Ui.Res("Card"), BorderBrush = Ui.Res("Stroke"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(11, 5, 11, 6), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 12.5, MaxWidth = 210, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Ui.Res("Text") }
    };

    void Fan(List<Entry> list)
    {
        bool down = _c.Edge == Edge.Top;
        var show = list.Take(FanMax).Select(e => (e, more: false)).ToList();
        if (list.Count > FanMax) show.Add((new Entry(_path, true), true));
        for (int i = 0; i < show.Count; i++)
        {
            var (e, more) = show[i];
            var img = Pic(e, FanIcon);
            img.Margin = new Thickness(10, 0, 0, 0);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { Pill(more ? Loc.T($"Ещё {list.Count - FanMax} в Проводнике", $"{list.Count - FanMax} more in Explorer") : e.Name.Replace('\n', ' ')), img } };
            var b = Flat(row, e.Name);
            b.Padding = new Thickness(4); b.Background = Brushes.Transparent;
            b.Click += (_, _) => { if (e.Dir) { Explore(e.Path); Close(); } else Open(e); };
            if (!more) Mouse(b, e);
            // the further from the dock, the more the column leans aside
            double bend = 1.15 * Math.Pow(i, 1.75);
            b.RenderTransformOrigin = new Point(1, 0.5);
            b.RenderTransform = new RotateTransform((down ? -1 : 1) * i * 0.9);
            Canvas.SetRight(b, 130 - FanIcon / 2 - 4 - bend);
            if (down) Canvas.SetTop(b, 6 + i * FanStep); else Canvas.SetBottom(b, 6 + i * FanStep);
            Appear(b, i, down ? -24 : 24);
            _items.Children.Add(b);
        }
    }
}
