using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Panny;

public partial class App : Application
{
    /// <summary>Every open dock, the main one first.</summary>
    public static readonly List<DockWindow> Docks = [];
    /// <summary>All docks there are, closed ones too.</summary>
    public static List<Config> Configs = [];
    static DockWindow? _settingsDock;
    static SettingsWindow? _settings;
    Forms.NotifyIcon? _tray;
    Mutex? _one;

    public static bool SettingsFor(DockWindow d) => _settings != null && _settingsDock == d;
    public static bool IsMain(DockWindow d) => Docks.Count == 0 || Docks[0] == d;
    public static void ToggleAll(bool show) => Docks.ForEach(d => d.Toggle(show));

    /// <summary>Docks at the same spot stand one behind another, in the order they were made.</summary>
    public static double StackFor(DockWindow d) => d.Cfg.Reserve ? 0 : Docks.TakeWhile(x => x != d).Where(x => !x.Cfg.Reserve && !x.Empty && d.Shares(x)).Sum(x => x.Cfg.Gap + x.Cfg.Depth);

    /// <summary>Copy the common settings of one dock to the others.</summary>
    public static void Share(DockWindow from)
    {
        foreach (var d in Docks)
            if (d != from && d.Cfg.Follow(from.Cfg)) { d.Cfg.Save(); d.Apply(); }
        foreach (var c in Configs)
            if (c.Closed && c.Follow(from.Cfg)) c.Save();
    }

    /// <summary>The user has put a program into another category.</summary>
    public static void MoveProgram(DockWindow d, string path, string key)
    {
        d.Cfg.Categories = new(d.Cfg.Categories) { [path] = key };
        d.Cfg.Save();
        Share(d);
        Docks.ForEach(x => x.ReloadIcons());
    }

    /// <summary>Remember how a folder is arranged; null: back to the usual order.</summary>
    public static void SetOrder(DockWindow d, string folder, List<string>? paths)
    {
        var o = new Dictionary<string, List<string>>(d.Cfg.Order);
        if (paths == null) o.Remove(folder); else o[folder] = paths;
        d.Cfg.Order = o;
        d.Cfg.Save();
        Share(d);
        Docks.ForEach(x => x.ReloadIcons()); // the pictures show the first four things
    }

    /// <summary>A few lines about every drag, to find out what happens on a real screen.</summary>
    public static void Trace(string text)
    {
        try
        {
            var f = Path.Combine(Config.Dir, "drag.txt");
            if (File.Exists(f) && new FileInfo(f).Length > 60000) File.Delete(f);
            File.AppendAllText(f, $"{DateTime.Now:HH:mm:ss.fff} {text}\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Put one dock away; the last one stays, there is "Quit" for that.</summary>
    public static void CloseDock(Config c)
    {
        if (Docks.Count < 2 || Docks.FirstOrDefault(d => d.Cfg == c) is not { } w) return;
        bool settings = _settings != null;
        if (_settingsDock == w) _settings?.Close();
        c.Closed = true; c.Save();
        Docks.Remove(w);
        w.Close();
        Docks.ForEach(d => d.Apply()); // the hotkey and the place at the edge may pass to another dock
        if (settings) { if (_settings == null) OpenSettings(Docks[0]); else RefreshSettings(); }
    }

    public static DockWindow OpenDock(Config c)
    {
        c.Closed = false; c.Save();
        var w = new DockWindow(c);
        Docks.Insert(Docks.Count(d => Configs.IndexOf(d.Cfg) < Configs.IndexOf(c)), w);
        w.Show();
        Docks.ForEach(d => d.Apply());
        RefreshSettings();
        return w;
    }

    public static void AddDock(DockWindow like, bool running = false)
    {
        // a free edge of the same screen; when all are taken, the docks line up at the bottom
        var free = new[] { Edge.Bottom, Edge.Left, Edge.Right, Edge.Top }.Where(e => !Docks.Any(d => d.ScreenName == like.ScreenName && d.Cfg.Edge == e));
        var c = like.Cfg.Another(free.DefaultIfEmpty(Edge.Bottom).First());
        if (running)
        {
            // everything that is open lives there, so the other docks keep only what was put into them
            c.Items = []; c.Running = true; c.Name = Running.Title; c.Save();
            foreach (var o in Configs) if (o.Running) { o.Running = false; o.Save(); }
        }
        var w = new DockWindow(c);
        Configs.Add(w.Cfg);
        Docks.Add(w);
        w.Show();
        OpenSettings(w);
    }

    public static bool CanRemove => Configs.Count > 1;

    public static void RemoveDock(DockWindow d, bool ask = true)
    {
        if (!CanRemove) return;
        if (ask)
        {
            // owned by the dock, which is above all windows: the question must not open behind something
            Native.SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(d).Handle);
            if (!Dialog.Ask(d, Loc.T($"Удалить «{NameOf(d)}»?", $"Delete \"{NameOf(d)}\"?"), Loc.T("Программы и файлы останутся на месте.", "Programs and files stay where they are."), Loc.T("Удалить", "Delete"))) return;
        }
        bool settings = _settings != null;
        _settings?.Close(); // it saves on closing, so before the file goes
        if (Docks.Count == 1) OpenDock(Configs.First(c => c != d.Cfg));
        Docks.Remove(d); Configs.Remove(d.Cfg);
        d.Close();
        bool first = d.Cfg.First;
        d.Cfg.Delete();
        if (first)
        {
            var next = Docks[0].Cfg;
            next.BecomeFirst();
            Configs.Remove(next); Configs.Insert(0, next);
        }
        Docks.ForEach(x => x.Apply());
        if (settings) OpenSettings(Docks[0]);
    }

    public static string NameOf(DockWindow d) => d.Cfg.Title;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, x) => { Log(x.Exception); x.Handled = true; };
        if (Array.IndexOf(e.Args, "--config") is >= 0 and var i && i + 1 < e.Args.Length) Config.Dir = Path.GetFullPath(e.Args[i + 1]);

        // a second start opens the settings of the first one
        var id = "zeithub.panny." + Config.Dir.ToLowerInvariant().Replace('\\', '/');
        _one = new Mutex(true, id, out bool first);
        var call = new EventWaitHandle(false, EventResetMode.AutoReset, id + ".show");
        // "--quit" lets an installer or a script close the dock properly
        var quit = new EventWaitHandle(false, EventResetMode.AutoReset, id + ".quit");
        bool leave = e.Args.Contains("--quit");
        // "--show" brings hidden docks back
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, id + ".unhide");
        if (!first || leave) { if (!first) (leave ? quit : e.Args.Contains("--show") ? show : call).Set(); Shutdown(); return; }
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => Dispatcher.BeginInvoke(() => ToggleAll(true)), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => Dispatcher.BeginInvoke(() => Shutdown()), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(call, (_, _) => Dispatcher.BeginInvoke(() => OpenSettings()), null, -1, false);

        var all = Config.LoadAll();
        var cfg = all[0];
        Configs = all;
        Loc.Set(cfg.Lang);
#if DEBUG
        if (Array.IndexOf(e.Args, "--dump") is >= 0 and var du)
        {
            File.WriteAllLines(e.Args[du + 1], WindowList.Get().Select(w => $"{Path.GetFileName(w.Exe)} | {w.AppId}"));
            Shutdown();
            return;
        }
        if (Array.IndexOf(e.Args, "--folders") is >= 0 and var fo)
        {
            ApplyTheme(cfg.Light);
            try { RenderTest.Folders(e.Args[fo + 1], cfg, e.Args[fo + 2]); } catch (Exception x) { Log(x); }
            Shutdown();
            return;
        }
        ApplyTheme(cfg.Light);
        if (Array.IndexOf(e.Args, "--quick") is >= 0 and var qu)
        {
            try { RenderTest.Panels(e.Args[qu + 1], cfg); } catch (Exception x) { Log(x); }
            Shutdown();
            return;
        }
        if (Array.IndexOf(e.Args, "--render") is >= 0 and var r)
        {
            try { RenderTest.Run(e.Args[r + 1], cfg); } catch (Exception x) { Log(x); }
            Shutdown();
            return;
        }
#endif
        ApplyTheme(cfg.Light);
        if (all.All(c => c.Closed)) cfg.Closed = false;
        foreach (var c in all) if (!c.Closed) Docks.Add(new DockWindow(c));
        if (e.Args.Contains("--collect-desktop")) { cfg.HideDesktop = true; Docks[0].AddDesktop(); Share(Docks[0]); }
        if (e.Args.Contains("--organize")) Docks[0].Organize();
        // left by the setup: works whenever the dock is started for the first time after it
        var fill = Path.Combine(Config.Dir, "autofill");
        if (File.Exists(fill)) { File.Delete(fill); try { Docks[0].AutoFill(); } catch (Exception x) { Log(x); } }
        if (e.Args.Contains("--running")) Docks[0].ShowRunning();
        Docks.ForEach(d => d.Show());
        if (!e.Args.Contains("--config")) DesktopMenu.Set(cfg.DesktopMenu);

        using var ico = GetResourceStream(new Uri("Assets/panny.ico", UriKind.Relative)).Stream;
        _tray = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(ico, Forms.SystemInformation.SmallIconSize), Text = "zeithub.panny", Visible = true };
        _tray.MouseUp += (_, m) => { if (m.Button == Forms.MouseButtons.Right) Docks[0].ShowMenu(null); else if (m.Button == Forms.MouseButtons.Left) OpenSettings(); };
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { ThemeChanged(cfg); Docks.ForEach(d => d.Apply()); });
        void Balloon(string text) { _tray!.BalloonTipTitle = "zeithub.panny"; _tray.BalloonTipText = text; _tray.ShowBalloonTip(8000); }
        _tray.BalloonTipClicked += (_, _) => { if (Updater.Found != null) OpenUpdates(); };
        if (Updater.Finished() is { } done) Balloon(done ? Loc.T($"Обновлено до версии {Updater.Current}", $"Updated to version {Updater.Current}") : Loc.T("Обновить не получилось, работает прежняя версия", "The update failed, the previous version is running"));
        Updater.News += v => Balloon(Loc.T($"Вышла версия {v}. Нажми, чтобы обновить", $"Version {v} is out. Click to update"));
        // a dock with settings of its own is there for tests
        if (!e.Args.Contains("--config")) Updater.Watch(() => Configs[0].Updates);
        if (e.Args.Contains("--settings")) OpenSettings();
#if DEBUG
        if (Array.IndexOf(e.Args, "--update") is >= 0 and var up)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { try { RenderTest.UpdateTest(e.Args[up + 1], e.Args[up + 2], e.Args[up + 3]); } catch (Exception x) { Log(x); } });
        if (Array.IndexOf(e.Args, "--docks") is >= 0 and var dk)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { try { RenderTest.DocksTest(e.Args[dk + 1]); } catch (Exception x) { Log(x); } Shutdown(); });
#endif
    }

    protected override void OnExit(ExitEventArgs e) { Docks.ForEach(d => d.Close()); DockWindow.SyncDesktop(false); _tray?.Dispose(); base.OnExit(e); }

    static bool? _light;

    /// <summary>Colours of the settings, menus and folder windows.</summary>
    public static void ApplyTheme(bool light)
    {
        _light = light;
        foreach (var (key, dark, lite) in new[]
        {
            ("Bg", "#0D0F11", "#F4F5F7"), ("Side", "#121518", "#EBEDF0"), ("Card", "#171A1E", "#FFFFFF"), ("Raised", "#20242A", "#E9ECF0"), ("Hover", "#2A2F36", "#DDE1E7"),
            ("Stroke", "#2C3138", "#D5DAE1"), ("Off", "#3A414A", "#C2C9D2"), ("Knob", "#D5D9E0", "#FFFFFF"), ("Text", "#E8EAF0", "#1B1D22"), ("Muted", "#9AA3B2", "#5C6673"),
            ("Accent", "#00F5A0", "#00855A"), ("OnAccent", "#06120D", "#FFFFFF")
        })
        {
            var b = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(light ? lite : dark));
            b.Freeze();
            Current.Resources[key] = b;
        }
    }

    public static bool IsLight => _light == true;

    /// <summary>Repaint our windows if the chosen or the system theme is now different.</summary>
    public static void ThemeChanged(Config c)
    {
        if (_light == c.Light) return;
        ApplyTheme(c.Light);
        if (_settings != null) Current.Dispatcher.BeginInvoke(() => { if (_settings != null) ReopenSettings(); });
    }

    public static void OpenSettings(DockWindow? dock = null)
    {
        if (_settings != null && dock != null && dock != _settingsDock) { ReopenSettings(dock); return; }
        if (_settings == null)
        {
            _settingsDock = dock ?? Docks[0];
            _settings = new SettingsWindow(_settingsDock);
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }
        _settings.Activate();
    }

    /// <summary>The settings at the place where the program is updated.</summary>
    public static void OpenUpdates() { OpenSettings(); _settings!.GoUpdates(); }

    /// <summary>Something was changed from the dock's menu.</summary>
    public static void RefreshSettings() { if (_settings != null) ReopenSettings(); }

    /// <summary>The interface language changed: build the window again.</summary>
    public static void ReopenSettings(DockWindow? dock = null)
    {
        dock ??= _settingsDock;
        double x = _settings!.Left, y = _settings.Top, w = _settings.Width, h = _settings.Height;
        _settings.Close();
        OpenSettings(dock);
        _settings!.Left = x; _settings.Top = y; _settings.Width = w; _settings.Height = h;
    }

    public static void Log(Exception e)
    {
        try { File.AppendAllText(Path.Combine(Config.Dir, "log.txt"), $"{DateTime.Now:s} {e}\n"); } catch (IOException) { }
    }

    public static void Error(string text) => Dialog.Tell(text);
}
