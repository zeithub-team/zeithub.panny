#if DEBUG
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Panny;

/// <summary>Debug only: --render DIR draws the dock and the settings into pictures, with no window on screen.</summary>
static class RenderTest
{
    static void Pump(int ms)
    {
        var f = new DispatcherFrame();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); f.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(f);
    }

    static void Save(Visual v, double w, double h, string file, bool wall)
    {
        var d = new DrawingVisual();
        using (var dc = d.RenderOpen())
        {
            if (wall) dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x4A, 0x6F, 0x8F), Color.FromRgb(0xC9, 0x9C, 0x86), 20), null, new Rect(0, 0, w, h));
            else dc.DrawRectangle(Ui.Res("Bg"), null, new Rect(0, 0, w, h));
        }
        var b = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
        b.Render(d); b.Render(v);
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(b));
        using var s = File.Create(file);
        e.Save(s);
    }

    public static void Run(string dir, Config c)
    {
        Directory.CreateDirectory(dir);
        void Shot(string name, double? at, Action<Config>? set = null)
        {
            var old = (c.Edge, c.Style, c.Shape, c.Opacity, c.Theme, c.FolderLook);
            set?.Invoke(c);
            bool hor = c.Edge is Edge.Bottom or Edge.Top;
            var v = new DockView { Cfg = c, Style_ = DockStyle.Load(c.Style, c.Edge, c.Light) };
            foreach (var i in c.Items)
            {
                var s = new Slot(i) { Target = Target.Of(i) };
                v.Slots.Add(s);
                if (i.Kind != ItemKind.Separator) Icons.Load(new IconRequest(s.Target.Folder ?? i.Path, i.Icon, Quick.Is(i.Path) ? Quick.Look(i.Path, false) : i.Kind == ItemKind.RecycleBin ? "bin-full" : s.Target.Folder != null ? (Entry.Look(s.Target.Folder, c) is "folder" && c.FolderLook == FolderLook.Preview ? "preview" : Entry.Look(s.Target.Folder, c)) : s.Target.Exe?.EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase) == true ? "explorer" : "", c.EvenIcons, c.Shape, c.Light), x => s.Icon = x);
            }
            foreach (var w in WindowList.Get()) if (v.Slots.FirstOrDefault(s => s.Target.SameId(w) || s.Target.SameExe(w)) is { } m) m.Windows.Add(w);
            for (int n = 0; n < 60 && v.Slots.Any(s => s.Icon == null && s.Item.Kind != ItemKind.Separator); n++) Pump(25);
            double W = hor ? 1200 : DockView.Thickness(c), H = hor ? DockView.Thickness(c) : 900;
            v.Measure(new Size(W, H)); v.Arrange(new Rect(0, 0, W, H));
            double depth = c.Gap + 20;
            v.Pointer = () => at is not { } a ? null : c.Edge switch { Edge.Bottom => new Point(a, H - depth), Edge.Top => new Point(a, depth), Edge.Left => new Point(depth, a), _ => new Point(W - depth, a) };
            for (int i = 0; i < 90; i++) v.Step(1 / 60.0);
            v.InvalidateVisual(); v.UpdateLayout();
            Save(v, W, H, Path.Combine(dir, name + ".png"), true);
            File.AppendAllText(Path.Combine(dir, "info.txt"), $"{name}: hover={v.Hover?.Item.Name} body={v.Body} noicon=[{string.Join(",", v.Slots.Where(s => s.Icon == null && s.Item.Kind != ItemKind.Separator).Select(s => s.Item.Name))}] targets=[{string.Join("; ", v.Slots.Select(s => s.Item.Name + "=" + s.Target.Exe + "|" + s.Target.AppId + "|" + s.Windows.Count))}]\n");
            (c.Edge, c.Style, c.Shape, c.Opacity, c.Theme, c.FolderLook) = old;
        }
        Shot("a-tile", null);
        Shot("b-circle", null, x => { x.Shape = IconShape.Circle; x.FolderLook = FolderLook.Preview; });
        Shot("c-none", null, x => x.Shape = IconShape.None);
        Shot("d-light", 560, x => { x.Theme = ThemeMode.Light; x.Shape = IconShape.Tile; });
        foreach (var light in new[] { false, true })
            foreach (var id in new[] { "dusk", "aurora", "gold", "neon", "islands", "cells", "shelf", "retro", "line", "steel" })
                Shot($"s-{(light ? "l" : "d")}-{id}", 600, x => { x.Style = id; x.Theme = light ? ThemeMode.Light : ThemeMode.Dark; x.Opacity = 0.9; });
        Shot("left", 450, x => { x.Edge = Edge.Left; x.Style = "shelf"; });
        foreach (var light in new[] { false, true })
        {
            c.Theme = light ? ThemeMode.Light : ThemeMode.Dark;
            App.ApplyTheme(light);
            var win = new SettingsWindow(new DockWindow(c));
            Pump(300);
            for (int i = 0; i < win.Tabs.Length; i++)
            {
                if (light && i > 1) break;
                if (i == 0 && !light) win.Show(6); // the hiding page has branches of its own
                var page = win.Show(i);
                ((System.Windows.Controls.ScrollViewer)page.Parent)?.SetValue(System.Windows.Controls.ContentControl.ContentProperty, null);
                System.Windows.Documents.TextElement.SetFontFamily(page, win.FontFamily); System.Windows.Documents.TextElement.SetFontSize(page, 13);
                page.Measure(new Size(585, double.PositiveInfinity)); page.Arrange(new Rect(0, 0, 585, page.DesiredSize.Height)); page.UpdateLayout();
                Save(page, 585, page.DesiredSize.Height + 10, Path.Combine(dir, $"set-{(light ? "l" : "d")}-{i}.png"), false);
            }
        }
    }

    /// <summary>Shows real windows, so run it on a separate desktop only.</summary>
    public static void Folders(string dir, Config c, string folder)
    {
        Directory.CreateDirectory(dir);
        var dock = new DockWindow(c);
        dock.Show();
        Pump(700);
        File.WriteAllLines(Path.Combine(dir, "programs.txt"), Programs.Read(Programs.Everything).GroupBy(e => e.Section).Select(g => g.Key + ": " + string.Join(", ", g.Select(e => e.Name))));
        // a folder dropped from Explorer, as the system would report it
        var data = new DataObject(DataFormats.FileDrop, new[] { folder });
        DragEventArgs Args(RoutedEvent e)
        {
            var a = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null,
                [data, DragDropKeyStates.LeftMouseButton, DragDropEffects.All, dock, new Point(dock.ActualWidth / 2, dock.ActualHeight - 40)], null)!;
            a.RoutedEvent = e;
            return a;
        }
        int before = c.Items.Count;
        var over = Args(DragDrop.DragOverEvent); dock.RaiseEvent(over); Pump(300);
        dock.RaiseEvent(Args(DragDrop.DropEvent)); Pump(700);
        var got = dock.Pinned.FirstOrDefault(s => s.Item.Path == folder);
        File.WriteAllText(Path.Combine(dir, "drop.txt"), $"effect={over.Effects} before={before} after={c.Items.Count} name={got?.Item.Name} isFolder={got?.Target.Folder != null} icon={got?.Icon != null}\n");
        dock.Close();
        var desk = new FolderStack(Entry.Desktop, new RECT { Left = 900, Right = 950, Top = 980, Bottom = 1030 }, c, FolderView.Menu);
        desk.Show(); Pump(1200);
        Save((Visual)desk.Content, desk.ActualWidth, desk.ActualHeight, Path.Combine(dir, "desk.png"), true);
        var box = (System.Windows.Controls.TextBox)typeof(FolderStack).GetField("_find", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(desk)!;
        box.Text = "st"; Pump(400);
        Save((Visual)desk.Content, desk.ActualWidth, desk.ActualHeight, Path.Combine(dir, "desk-find.png"), true);
        desk.Close();
        var apps = new FolderStack(Programs.Root, new RECT { Left = 900, Right = 950, Top = 980, Bottom = 1030 }, c, FolderView.Menu);
        apps.Show(); Pump(2500);
        Save((Visual)apps.Content, apps.ActualWidth, apps.ActualHeight, Path.Combine(dir, "apps.png"), true);
        apps.Close();
        foreach (var n in new[] { "net", "games" })
        {
            var one = new FolderStack(Programs.Folder(n), new RECT { Left = 900, Right = 950, Top = 980, Bottom = 1030 }, c, FolderView.Grid);
            one.Show(); Pump(1500);
            Save((Visual)one.Content, one.ActualWidth, one.ActualHeight, Path.Combine(dir, n + ".png"), true);
            one.Close();
        }
        foreach (var light in new[] { false, true })
            foreach (var v in new[] { FolderView.Grid, FolderView.Fan, FolderView.List })
            {
                c.Theme = light ? ThemeMode.Light : ThemeMode.Dark;
                App.ApplyTheme(light);
                var w = new FolderStack(folder, new RECT { Left = 900, Right = 950, Top = 980, Bottom = 1030 }, c, v);
                bool closed = false; w.Closed += (_, _) => closed = true;
                w.Show();
                Pump(900);
                File.AppendAllText(Path.Combine(dir, "drop.txt"), $"{v} light={light} closed={closed} {w.ActualWidth:0}x{w.ActualHeight:0}\n");
                if (closed) continue;
                if (v == FolderView.List && Find(w)?.OfType<System.Windows.Controls.Button>().FirstOrDefault() is { } first) { first.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(700); }
                Save((Visual)w.Content, w.ActualWidth, w.ActualHeight, Path.Combine(dir, $"{v}-{(light ? "l" : "d")}.png"), true);
                w.Close();
            }
    }

    /// <summary>Close and open docks, move a program: through the real menu lines.</summary>
    public static void DocksTest(string file)
    {
        var log = new List<string>();
        void Check(string n, bool ok, object? x = null) => log.Add($"{(ok ? "PASS" : "FAIL")} {n} {x}");
        IEnumerable<DependencyObject> Tree(DependencyObject o)
        {
            yield return o;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) foreach (var c in Tree(VisualTreeHelper.GetChild(o, i))) yield return c;
        }
        void Click(DockWindow d, params string[] way)
        {
            d.ShowMenu(null); Pump(400);
            var m = PresentationSource.CurrentSources.OfType<PresentationSource>().Where(s => s.RootVisual != null).SelectMany(s => Tree(s.RootVisual)).OfType<System.Windows.Controls.ContextMenu>().Last(x => x.IsOpen);
            System.Windows.Controls.ItemsControl at = m;
            foreach (var w in way) at = at.Items.OfType<System.Windows.Controls.MenuItem>().First(i => i.Header is string h ? h == w : (i.Header as System.Windows.Controls.TextBlock)?.Text == w);
            ((System.Windows.Controls.MenuItem)at).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            m.IsOpen = false; Pump(700);
        }
        Pump(1200);
        Check("starts with three", App.Docks.Count == 3 && App.Configs.Count == 3);
        var third = App.Configs[2];
        Click(App.Docks[2], $"Закрыть «{third.Title}»");
        Check("only that dock closes", App.Docks.Count == 2 && third.Closed && third.Items.Count == 1);
        Check("the closed state is saved", Config.LoadAll()[2] is { Closed: true, Items.Count: 1 });
        App.OpenSettings(App.Docks[1]); Pump(600);
        var set = Application.Current.Windows.OfType<SettingsWindow>().Single();
        Save((Visual)set.Content, set.ActualWidth, set.ActualHeight, file + ".png", true);
        var row = Tree(set).OfType<System.Windows.Controls.RadioButton>().First(r => (r.Content as System.Windows.Controls.TextBlock)?.Text.Contains("закрыт") == true);
        row.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(700);
        Check("settings open it again", App.Docks.Count == 3 && !third.Closed && App.Docks[2].Cfg == third);
        Click(App.Docks[1], "Доки", App.Configs[0].Title);
        Check("the first can be closed too", App.Docks.Count == 2 && App.Configs[0].Closed && App.Docks[0].Cfg == App.Configs[1]);
        var p = Programs.Read(Programs.Folder("system"))[0];
        App.MoveProgram(App.Docks[1], p.Path, "games"); Pump(500);
        Check("a program moves to another category", Programs.KeyOf(p.Path) == "games" && Programs.Read(Programs.Folder("games")).Any(e => e.Path == p.Path));
        Check("and every dock file knows it, closed ones too", Config.LoadAll().All(c => c.Categories.ContainsKey(p.Path)) && System.Text.Json.JsonDocument.Parse(File.ReadAllText(App.Configs[0].FilePath)).RootElement.GetProperty("Categories").EnumerateObject().Any());
        Click(App.Docks[0], "Доки", App.Configs[0].Title);
        Check("the first opens again in its place", App.Docks.Count == 3 && App.Docks[0].Cfg == App.Configs[0]);
        // started from the dock: the window fills the screen
        foreach (var max in new[] { true, false })
        {
            App.Configs[0].Maximize = max;
            WindowList.Launch(new DockItem { Path = @"C:\Windows\System32\msinfo32.exe", Name = "msinfo32" }); Pump(5000);
            var win = WindowList.Get().FirstOrDefault(w => w.Exe?.EndsWith("msinfo32.exe", StringComparison.OrdinalIgnoreCase) == true);
            Check($"opens maximized: {max}", win != null && Native.IsZoomed(win.Handle) == max, win?.Title);
            if (win == null) continue;
            Native.GetWindowThreadProcessId(win.Handle, out var id);
            using var mp = System.Diagnostics.Process.GetProcessById((int)id); mp.Kill(); mp.WaitForExit(3000); Pump(500);
        }
        // running programs: as a folder and as a dock of their own
        var main = App.Docks[0];
        main.Cfg.Running = true;
        Click(main, "Добавить", "Запущенные программы одной папкой");
        using var map = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("charmap.exe") { UseShellExecute = false })!;
        using var calc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(@"C:\Windows\System32\msinfo32.exe") { UseShellExecute = false })!;
        try
        {
            Pump(4000);
            var slot = main.Pinned.First(s => s.Item.Path == Running.Path);
            Check("the folder counts the windows", Running.Now.Count == 2 && slot.Badge == 2 && !main.Cfg.Running, slot.Badge);
            Save((Visual)main.Content, main.ActualWidth, main.ActualHeight, file + "-main.png", true);
            var st = new FolderStack(Running.Path, new RECT { Left = 900, Right = 950, Top = 980, Bottom = 1030 }, main.Cfg, FolderView.Grid);
            st.Show(); Pump(1200);
            Save((Visual)st.Content, st.ActualWidth, st.ActualHeight, file + "-run.png", true);
            var first = Running.Now[0].Window;
            bool gone = false; st.Closed += (_, _) => gone = true;
            Tree(st).OfType<System.Windows.Controls.Button>().First(b => b.ToolTip as string == Running.Now[0].Name).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(700);
            Check("a click goes to the window", gone && Native.GetForegroundWindow() is var fg && (fg == first || fg == IntPtr.Zero)); // a hidden desktop has no front window
            Click(main, "Добавить", "Запущенные программы значками, а не папкой");
            var mv = (DockView)main.Content;
            Check("as icons: a group of their own", mv.Slots.Count(s => !s.Pinned && !s.Leaving && s.Windows.Count > 0) == 2 && main.Pinned.All(s => s.Item.Path != Running.Path) && main.Cfg.Running);
            main.Add(new DockItem { Path = @"C:\Windows\System32\charmap.exe", Name = "charmap" }, 0); Pump(800);
            mv.Foreground = calc.MainWindowHandle; mv.InvalidateVisual(); mv.UpdateLayout();
            Save(mv, main.ActualWidth, main.ActualHeight, file + "-glow.png", true);
            foreach (var pr in new[] { 0.0, 0.02, 0.1, 0.3, 1 }) { main.Pinned[0].Presence = pr; mv.Step(0); mv.InvalidateVisual(); mv.UpdateLayout(); }
            Check("lighting an icon that is only appearing", !File.Exists(Path.Combine(Config.Dir, "log.txt")));
            Check("a kept one is lit in its place", main.Pinned[0].Windows.Count == 1 && mv.Slots.Count(s => !s.Pinned && !s.Leaving) == 1);
            main.RemoveItem(main.Pinned[0]); Click(main, "Добавить", "Запущенные программы одной папкой");
            slot = main.Pinned.First(s => s.Item.Path == Running.Path);
            Click(main, "Доки", "Док только для запущенных");
            Application.Current.Windows.OfType<SettingsWindow>().ToList().ForEach(w => w.Close()); Pump(1200);
            var rd = App.Docks[^1];
            var view = (DockView)rd.Content;
            Check("the running dock shows just them", rd.Cfg.Items.Count == 0 && view.Slots.Count(s => !s.Leaving) == 2 && App.Docks.Count(d => d.Cfg.Running) == 1, view.Slots.Count);
            Save((Visual)rd.Content, rd.ActualWidth, rd.ActualHeight, file + "-dock.png", true);
            map.Kill(); Pump(2500);
            Check("a closed program leaves both", Running.Now.Count == 1 && slot.Badge == 1 && view.Slots.Count(s => !s.Leaving) == 1);
        }
        finally { foreach (var p2 in new[] { map, calc }) if (!p2.HasExited) p2.Kill(); }
        Pump(2500);
        Check("nothing running is fine", Running.Now.Count == 0 && ((DockView)App.Docks[^1].Content).Slots.Count == 0);
        var had = main.Pinned.Select(s => s.Item.Name).ToList();
        main.RemoveItem(main.Pinned[0]); Pump(700);
        Click(main, $"Вернуть «{had[0]}»");
        Check("a removed icon comes back to its place", main.Pinned.Select(s => s.Item.Name).SequenceEqual(had) && main.Cfg.Items.Count == had.Count);
        // arranging inside folders
        var before = Programs.Read(Programs.Folder("system")).Select(e => e.Name).ToList();
        FolderStack Open(string path, FolderView v) { var f = new FolderStack(path, new RECT { Left = 900, Right = 950, Top = 980, Bottom = 1030 }, main.Cfg, v); f.Show(); Pump(1500); return f; }
        var fs = Open(Programs.Folder("system"), FolderView.Grid);
        fs.Carry(fs.TileOf(before[4])!); fs.CarryOver(fs.TileOf(before[2])!); fs.CarryOver(fs.TileOf(before[0])!); fs.PutDown(); fs.Close();
        var after = Programs.Read(Programs.Folder("system")).Select(e => e.Name).ToList();
        Check("a tile moves inside a folder", after[0] == before[4] && after.Count == before.Count && after.Skip(1).SequenceEqual(before.Where(n => n != before[4])), string.Join(",", after.Take(5)));
        fs = Open(Programs.Root, FolderView.Menu);
        var target = Programs.Read(Programs.Folder("media"))[1].Name;
        fs.Carry(fs.TileOf(before[1])!); fs.CarryOver(fs.TileOf(target)!); fs.PutDown(); fs.Close();
        Check("and to another category among all programs", Programs.Read(Programs.Folder("media"))[1].Name == before[1] && Programs.Read(Programs.Folder("system")).All(e => e.Name != before[1]) && Config.LoadAll().All(c => c.Order.Count == 2));
        var dir0 = Directory.CreateDirectory(Path.Combine(Config.Dir, "files")).FullName;
        foreach (var n in new[] { "a.txt", "b.txt", "c.txt" }) File.WriteAllText(Path.Combine(dir0, n), "x");
        fs = Open(dir0, FolderView.List);
        fs.Carry(fs.TileOf("c.txt")!); fs.CarryOver(fs.TileOf("a.txt")!); fs.PutDown(); fs.Close();
        File.WriteAllText(Path.Combine(dir0, "0new.txt"), "x");
        Check("files too, new ones go last", string.Join(",", Entry.Read(dir0, FolderSort.Name).Select(e => e.Name)) == "c.txt,a.txt,b.txt,0new.txt");
        App.SetOrder(main, dir0, null);
        Check("and the usual order comes back", Entry.Read(dir0, FolderSort.Name)[0].Name == "0new.txt");

        // delete: the first one, then down to the last, which stays
        var second = App.Configs[1]; var items = second.Items.Select(i => i.Name).ToList(); int n0 = App.Configs.Count;
        App.OpenSettings(App.Docks[0]); Pump(500);
        App.RemoveDock(App.Docks[0], false); Pump(700);
        var disk = Config.LoadAll();
        Check("the first dock can be deleted", App.Docks.All(d => d != main) && App.Configs.Count == n0 - 1 && second.First && disk.Count == n0 - 1 && disk[0].Items.Select(i => i.Name).SequenceEqual(items));
        while (App.Docks.Count > 1) App.CloseDock(App.Docks[^1].Cfg);
        App.RemoveDock(App.Docks[0], false); Pump(700);
        Check("another opens when the only open one is deleted", App.Docks.Count == 1 && App.Docks[0].Cfg == App.Configs[0] && App.Configs[0].First);
        while (App.CanRemove) { App.RemoveDock(App.Docks[0], false); Pump(300); }
        App.RemoveDock(App.Docks[0], false);
        Check("the last one stays", App.Docks.Count == 1 && App.Configs.Count == 1 && Config.LoadAll().Count == 1);
        File.WriteAllLines(file, log);
    }

    /// <summary>--quick DIR: the sound, background and power windows; nothing is really switched off. Run it on a separate desktop only.</summary>
    public static void Panels(string dir, Config c)
    {
        Directory.CreateDirectory(dir);
        var log = new List<string>();
        var asked = new List<string>();
        Quick.Instead = asked.Add;
        IEnumerable<T> All<T>(DependencyObject o) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var x = VisualTreeHelper.GetChild(o, i); if (x is T t) yield return t; foreach (var y in All<T>(x)) yield return y; }
        }
        void Press(Window w, string name)
        {
            var b = All<System.Windows.Controls.Button>(w).First(b => b.Content as string == name || System.Windows.Automation.AutomationProperties.GetName(b) == name);
            b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(250);
        }
        var at = new RECT { Left = 900, Right = 950, Top = 980, Bottom = 1030 };
        foreach (var light in new[] { false, true })
        {
            c.Theme = light ? ThemeMode.Light : ThemeMode.Dark;
            App.ApplyTheme(light);
            foreach (var id in new[] { Quick.SoundId, Quick.Tray, Quick.Power, Quick.Off })
            {
                var w = Quick.Open(id, at, c);
                w.Show(); Pump(1500);
                log.Add($"{id} {w.ActualWidth}x{w.ActualHeight} buttons={All<System.Windows.Controls.Button>(w).Count()}");
                Save((Visual)w.Content, w.ActualWidth, w.ActualHeight, Path.Combine(dir, $"{id[6..]}-{(light ? "l" : "d")}.png"), true);
                w.Close();
            }
        }
        foreach (var light in new[] { false, true })
            foreach (var yes in new[] { true, false })
            {
                App.ApplyTheme(light);
                var tm = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                tm.Tick += (_, _) =>
                {
                    tm.Stop(); var w = Application.Current.Windows.OfType<Dialog>().First();
                    Save((Visual)w.Content, w.ActualWidth, w.ActualHeight, Path.Combine(dir, $"dialog-{(light ? "l" : "d")}.png"), true);
                    Press(w, yes ? Loc.T("Завершить", "End") : Loc.T("Отмена", "Cancel"));
                };
                tm.Start();
                log.Add($"dialog {yes}: " + Dialog.Ask(null, Loc.T("Завершить «Настройки NVIDIA»?", "End \"NVIDIA settings\"?"), Loc.T("Несохранённое в этой программе пропадёт.", "Unsaved work in it will be lost."), Loc.T("Завершить", "End")));
            }
        log.Add("signal, other program: " + WindowList.Signal(@"C:\x\notepad.exe", []));
        var p = Quick.Open(Quick.Power, at, c); p.Show(); Pump(400);
        Press(p, Quick.Title(Quick.Restart)); log.Add("restart asks first: " + (asked.Count == 0));
        Press(p, Loc.T("Отмена", "Cancel")); log.Add("cancel goes back: " + (asked.Count == 0 && All<System.Windows.Controls.Button>(p).Count() == 5));
        Press(p, Quick.Title(Quick.Restart)); Press(p, Quick.Title(Quick.Restart)); log.Add("then does it: " + string.Join(",", asked));
        log.Add("devices: " + Sound.Devices().Count + " mics: " + Sound.Devices(true).Count + " volume: " + Sound.Volume()?.Level + " programs: " + string.Join(", ", Sound.Programs().Select(x => x.Name + " " + x.Level)));
        log.Add("background: " + string.Join(", ", TrayPanel.Read().Select(x => x.Name)));
        // the same value back: nothing audible changes
        if (Sound.Volume() is { } v) { int l = v.Level; v.Level = l; log.Add("volume can be set: " + (v.Level == l)); }
        var d = new DockWindow(c); int n = d.Pinned.Count;
        foreach (var id in Quick.Items) d.SetQuick(id, true);
        Pump(600);
        log.Add("added: " + (d.Pinned.Count - n) + " saved: " + Config.LoadAll()[0].Items.Count(i => Quick.Is(i.Path)));
        foreach (var id in Quick.Items) d.SetQuick(id, false);
        log.Add("removed: " + (d.Pinned.Count == n));
        foreach (var id in Quick.Items) d.SetQuick(id, true);
        // every folder of programs opens as a folder, every button as its own window
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var click = typeof(DockWindow).GetMethod("Click", flags)!; var open = typeof(DockWindow).GetField("_stack", flags)!;
        foreach (var x in Programs.Categories.Select(k => Programs.Folder(k.key)).Append(Programs.Root).Append(Programs.Everything).Append(Running.Path))
            if (d.Pinned.All(s => s.Item.Path != x)) d.Add(new DockItem { Path = x, Name = Programs.Title(x), View = FolderView.Grid });
        Pump(600);
        int good = 0, all = 0;
        foreach (var s in d.Pinned.Where(s => s.Item.Path.StartsWith(Quick.Prefix)).ToList())
        {
            s.Item.View = FolderView.Grid;
            asked.Clear();
            click.Invoke(d, [s]); Pump(120);
            var w = open.GetValue(d) as Window;
            var got = w?.GetType().Name ?? string.Join(",", asked);
            var want = s.Item.Path switch { Quick.SoundId => nameof(SoundPanel), Quick.Tray => nameof(TrayPanel), Quick.Sleep => Quick.Sleep, Quick.Power or Quick.Off or Quick.Restart => nameof(PowerPanel), _ => nameof(FolderStack) };
            all++; if (got == want) good++; else log.Add($"WRONG {s.Item.Path}: {got}");
            w?.Close(); Pump(30);
        }
        log.Add($"clicks: {good} of {all} right");
        File.WriteAllLines(Path.Combine(dir, "log.txt"), log);
    }

    static System.Windows.Controls.UIElementCollection? Find(FolderStack w) =>
        ((System.Windows.Controls.Panel)typeof(FolderStack).GetField("_items", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(w)!).Children;
}
#endif
