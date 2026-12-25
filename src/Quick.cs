using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Panny;

/// <summary>Dock items that are not programs: sound, background programs, power. Each is added only when the user wants it.</summary>
public static class Quick
{
    public const string Prefix = "panny:", SoundId = Prefix + "sound", Tray = Prefix + "tray", Power = Prefix + "power",
        Off = Prefix + "shutdown", Restart = Prefix + "restart", Sleep = Prefix + "sleep", SignOut = Prefix + "signout", Lock = Prefix + "lock";

    /// <summary>Exact names only: the folders of programs ("panny:apps/…") start the same way.</summary>
    public static bool Is(string path) => path is SoundId or Tray or Power or Off or Restart or Sleep or SignOut or Lock;

    public static string Title(string id) => id switch
    {
        SoundId => Loc.T("Звук", "Sound"),
        Tray => Loc.T("Фоновые программы", "Background programs"),
        Power => Loc.T("Питание", "Power"),
        Off => Loc.T("Выключить", "Shut down"),
        Restart => Loc.T("Перезагрузить", "Restart"),
        Sleep => Loc.T("Сон", "Sleep"),
        SignOut => Loc.T("Выйти из учётной записи", "Sign out"),
        _ => Loc.T("Заблокировать", "Lock")
    };

    /// <summary>What can be put into the dock.</summary>
    public static readonly string[] Items = [SoundId, Tray, Power, Off, Restart, Sleep];

    public static DockItem Item(string id) => new() { Path = id, Name = Title(id) };

    public static string Look(string id, bool muted) => id == SoundId && muted ? "sound-off" : id[Prefix.Length..];

    /// <summary>These close everything, so they ask first.</summary>
    public static bool Asks(string id) => id is Off or Restart or SignOut;

#if DEBUG
    /// <summary>Tests put their own action here: nobody wants a real restart in a test.</summary>
    public static Action<string>? Instead;
#endif

    public static void Do(string id)
    {
#if DEBUG
        if (Instead != null) { Instead(id); return; }
#endif
        // no "force" anywhere: a program with unsaved work can still stop it
        if (id == Off) Run("/s /hybrid /t 0");
        else if (id == Restart) Run("/r /t 0");
        else if (id == SignOut) Native.ExitWindowsEx(0, 0);
        else if (id == Sleep) Native.SetSuspendState(false, false, false);
        else if (id == Lock) Native.LockWorkStation();
    }

    static void Run(string args) =>
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), args) { UseShellExecute = false, CreateNoWindow = true });

    public static Window Open(string id, RECT anchor, Config c) =>
        id == SoundId ? new SoundPanel(anchor, c) : id == Tray ? new TrayPanel(anchor, c) : new PowerPanel(anchor, c, id);
}

/// <summary>A small window next to its icon; goes away on a click elsewhere, like the folder windows.</summary>
public abstract class Flyout : Window
{
    readonly RECT _anchor;
    readonly Config _c;
    bool _closing;
    /// <summary>A question is open above the window.</summary>
    protected bool Hold;
    protected readonly StackPanel Body = new();
    readonly DispatcherTimer _watch = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };

    protected Flyout(RECT anchor, Config c, double width)
    {
        _anchor = anchor; _c = c;
        Ui.Dress(this);
        Title = "zeithub.panny.panel";
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; Topmost = true; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
        Left = Top = -5000;
        Body.Width = width;
        var scroll = new ScrollViewer { Content = Body, MaxHeight = 560, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var card = new Border { Child = scroll, Background = Ui.Res("Card"), BorderBrush = Ui.Res("Stroke"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12, 14, 12) };
        Content = card;
        if (c.Speed > 0)
        {
            var time = TimeSpan.FromMilliseconds(200 / c.Speed);
            var move = new TranslateTransform();
            card.RenderTransform = move;
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time));
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(c.Edge == Edge.Top ? -14 : 14, 0, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        SourceInitialized += (_, _) => Native.AddExStyle(new WindowInteropHelper(this).Handle, Native.WS_EX_TOOLWINDOW);
        SizeChanged += (_, _) => Place();
        Loaded += (_, _) => { Place(); Native.SetForegroundWindow(new WindowInteropHelper(this).Handle); };
        Closing += (_, _) => { _closing = true; _watch.Stop(); };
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
            if (_closing || Hold) return;
            if (switched || press && !Native.Mine(Native.WindowFromPoint(Native.Cursor()))) Close();
        };
        _watch.Start();
        Deactivated += (_, _) => { if (!_closing && !Hold) Close(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    void Place()
    {
        double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)(ActualWidth * k), h = (int)(ActualHeight * k), g = (int)(10 * k), cx = (_anchor.Left + _anchor.Right) / 2, cy = (_anchor.Top + _anchor.Bottom) / 2;
        var (x, y) = _c.Edge switch
        {
            Edge.Bottom => (cx - w / 2, _anchor.Top - g - h),
            Edge.Top => (cx - w / 2, _anchor.Bottom + g),
            Edge.Left => (_anchor.Right + g, cy - h / 2),
            _ => (_anchor.Left - g - w, cy - h / 2)
        };
        var a = global::System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(cx, cy)).WorkingArea;
        x = Math.Clamp(x, a.Left + 4, Math.Max(a.Left + 4, a.Right - w - 4)); y = Math.Clamp(y, a.Top + 4, Math.Max(a.Top + 4, a.Bottom - h - 4));
        Native.SetWindowPos(new WindowInteropHelper(this).Handle, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    protected void Head(string text, bool first = false)
    {
        var t = Ui.Text(text, true, 12);
        t.Margin = new Thickness(4, first ? 0 : 12, 4, 4);
        Body.Children.Add(t);
    }

    /// <summary>A line that is one big button: a picture, a name and a mark at the end.</summary>
    protected Button Line(string text, ImageSource? pic, Action act, string mark = "")
    {
        var img = new Image { Width = 24, Height = 24, Source = pic, Margin = new Thickness(0, 0, 10, 0) };
        var name = Ui.Text(text); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
        var end = Ui.Text(mark, false, 13); end.Foreground = Ui.Res("Accent"); end.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(img, Dock.Left); DockPanel.SetDock(end, Dock.Right);
        var b = new Button { Style = (Style)Application.Current.Resources["Cell"], HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 6, 8, 6), Content = new DockPanel { Children = { img, end, name } } };
        System.Windows.Automation.AutomationProperties.SetName(b, text);
        b.Click += (_, _) => act();
        Body.Children.Add(b);
        return b;
    }

    protected Image ImageOf(Button b) => (Image)((DockPanel)b.Content).Children[0];
    protected double Px => VisualTreeHelper.GetDpi(this).DpiScaleX;

    protected static MenuItem Entry(string text, Action act) { var m = new MenuItem { Header = text.Replace("_", "__") }; m.Click += (_, _) => act(); return m; }

    protected void Go(string link) { Close(); WindowList.Launch(new DockItem { Path = link, Name = Title }); }
}

public sealed class PowerPanel : Flyout
{
    public PowerPanel(RECT anchor, Config c, string id) : base(anchor, c, Quick.Asks(id) ? 260 : 230)
    {
        if (id != Quick.Power) { Ask(id, null); return; }
        List();
    }

    void List()
    {
        Body.Children.Clear();
        foreach (var id in new[] { Quick.Lock, Quick.Sleep, Quick.SignOut, Quick.Restart, Quick.Off })
            Line(Quick.Title(id), Drawn.Get(Quick.Look(id, false)), () => { if (Quick.Asks(id)) Ask(id, List); else { Close(); Quick.Do(id); } });
    }

    void Ask(string id, Action? back)
    {
        Body.Children.Clear();
        var t = Ui.Text(id == Quick.Off ? Loc.T("Выключить компьютер?", "Shut down the computer?") : id == Quick.Restart ? Loc.T("Перезагрузить компьютер?", "Restart the computer?") : Loc.T("Выйти из учётной записи?", "Sign out?"), false, 14);
        t.FontWeight = FontWeights.SemiBold; t.Margin = new Thickness(4, 0, 4, 4);
        var n = Ui.Text(Loc.T("Открытые программы закроются. Сохраните работу.", "Open programs will be closed. Save your work."), true, 12);
        n.Margin = new Thickness(4, 0, 4, 12);
        var yes = Ui.Button(id == Quick.SignOut ? Loc.T("Выйти", "Sign out") : Quick.Title(id), () => { Close(); Quick.Do(id); }, true);
        var no = Ui.Button(Loc.T("Отмена", "Cancel"), () => { if (back != null) back(); else Close(); });
        no.Margin = new Thickness(8, 0, 0, 0);
        Body.Children.Add(t); Body.Children.Add(n);
        Body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { yes, no } });
        no.Focus(); // Enter by accident must not switch the computer off
    }
}

public sealed class SoundPanel : Flyout
{
    readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly List<Action> _sync = [];

    public SoundPanel(RECT anchor, Config c) : base(anchor, c, 320)
    {
        Build();
        // the volume keys and other programs change it too
        _follow.Tick += (_, _) => { if (Mouse.LeftButton != MouseButtonState.Pressed) _sync.ForEach(a => a()); };
        _follow.Start();
        Closed += (_, _) => _follow.Stop();
    }

    void Build()
    {
        Body.Children.Clear(); _sync.Clear();
        Side(false);
        var l = Sound.Programs();
        if (l.Count > 0) Head(Loc.T("Громкость программ", "Volume of programs"));
        foreach (var p in l)
        {
            var img = new Image();
            Icons.Load(new IconRequest(p.AppId != null && Native.Item("shell:AppsFolder\\" + p.AppId) != null ? "shell:AppsFolder\\" + p.AppId : p.Exe, Shape: IconShape.Tile, Light: App.IsLight), i => img.Source = i?.Get(22 * Px, true));
            Volume(p, img, p.Name);
        }
        Side(true);
        var all = Ui.Button(Loc.T("Параметры звука", "Sound settings"), () => Go("ms-settings:sound"));
        var mix = Ui.Button(Loc.T("Микшер", "Mixer"), () => Go("ms-settings:apps-volume"));
        mix.Margin = new Thickness(8, 0, 0, 0);
        Body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 14, 4, 0), Children = { all, mix } });
    }

    void Side(bool mic)
    {
        var devices = Sound.Devices(mic);
        if (devices.Count == 0) { if (!mic) Head(Loc.T("Устройств вывода нет", "No output devices"), true); return; }
        Head(mic ? Loc.T("Микрофон", "Microphone") : Loc.T("Вывод звука", "Output"), !mic);
        if (Sound.Volume(mic) is { } v) Volume(v, null, mic ? Loc.T("Громкость микрофона", "Microphone volume") : Loc.T("Громкость", "Volume"), mic);
        if (devices.Count > 1)
            foreach (var d in devices) Line(d.Name, null, () => { if (!d.Current) { Sound.Use(d.Id); Build(); } }, d.Current ? "✓" : "");
    }

    void Volume(IVolume v, Image? pic, string name, bool mic = false)
    {
        var img = pic ?? new Image();
        img.Width = img.Height = 24;
        var mute = new Button { Style = (Style)Application.Current.Resources["Cell"], Content = img, Padding = new Thickness(6), Margin = new Thickness(0, 0, 8, 0), ToolTip = pic == null ? Loc.T("Выключить звук", "Mute") : name + Loc.T(": выключить звук", ": mute") };
        System.Windows.Automation.AutomationProperties.SetName(mute, (string)mute.ToolTip);
        var bar = new Slider { Minimum = 0, Maximum = 100, SmallChange = 2, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(bar, name);
        var num = Ui.Text("", true, 12); num.Width = 32; num.TextAlignment = TextAlignment.Right; num.Margin = new Thickness(8, 0, 4, 0);
        bool busy = false;
        void Sync()
        {
            busy = true;
            bool off = v.Muted; int level = v.Level;
            if ((int)Math.Round(bar.Value) != level) bar.Value = level;
            num.Text = off ? "—" : level.ToString();
            if (pic == null) { var look = (mic ? "mic" : "sound") + (off ? "-off" : ""); if (!Equals(img.Tag, look)) { img.Tag = look; img.Source = Drawn.Get(look); } }
            img.Opacity = off && pic != null ? 0.35 : 1;
            busy = false;
        }
        bar.ValueChanged += (_, _) => { if (busy) return; if (v.Muted && bar.Value > 0) v.Muted = false; v.Level = (int)Math.Round(bar.Value); num.Text = v.Level.ToString(); };
        bar.PreviewMouseWheel += (_, e) => { e.Handled = true; v.Level += e.Delta > 0 ? 2 : -2; Sync(); };
        mute.Click += (_, _) => { v.Muted = !v.Muted; Sync(); };
        DockPanel.SetDock(mute, Dock.Left); DockPanel.SetDock(num, Dock.Right);
        FrameworkElement mid = bar;
        if (pic != null)
        {
            var title = Ui.Text(name, false, 12); title.TextWrapping = TextWrapping.NoWrap; title.TextTrimming = TextTrimming.CharacterEllipsis;
            mid = new StackPanel { Children = { title, bar } };
        }
        Body.Children.Add(new DockPanel { Children = { mute, num, mid }, Margin = new Thickness(0, 2, 0, 2) });
        Sync();
        _sync.Add(Sync);
    }
}

/// <summary>Who is running next to the clock, looked up now and then for the docks that show it.</summary>
static class BackgroundApps
{
    public static volatile List<TrayPanel.App> Now = [];
    static long _at = -100000;
    static int _busy;
    /// <summary>For tests: leave the list as it is.</summary>
    public static bool Hold;

    public static void Poll()
    {
        if (Hold || Environment.TickCount64 - _at < 3000 || Interlocked.Exchange(ref _busy, 1) == 1) return;
        Task.Run(() =>
        {
            try { Now = TrayPanel.Read(); }
            catch (Exception e) { App.Log(e); _at = Environment.TickCount64 + 60000; return; }
            finally { _at = Math.Max(_at, Environment.TickCount64); _busy = 0; }
        });
    }
}

/// <summary>Programs that sit next to the clock. Windows 11 does not let others show the real icons, but it keeps a list of who has one.</summary>
public sealed class TrayPanel : Flyout
{
    public sealed record App(string Exe, string? AppId, string Name, List<uint> Pids);

    public static List<App> Read()
    {
        var running = new Dictionary<string, App>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                if (p.Id == Environment.ProcessId) continue;
                var (exe, app) = Native.Process((uint)p.Id);
                if (exe == null) continue;
                if (!running.TryGetValue(exe, out var a)) running[exe] = a = new(exe, app, "", []);
                a.Pids.Add((uint)p.Id);
            }
        var res = new Dictionary<string, App>(StringComparer.OrdinalIgnoreCase);
        using var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
        foreach (var n in k?.GetSubKeyNames() ?? [])
        {
            using var s = k!.OpenSubKey(n);
            if (s?.GetValue("ExecutablePath") is not string path || path == "") continue;
            // known folders are written as {id}\rest
            if (path[0] == '{' && path.IndexOf('}') is > 0 and var e && Guid.TryParse(path[..(e + 1)], out var id)) path = Native.KnownFolder(id) + path[(e + 1)..];
            if (Path.GetFileName(path).ToLowerInvariant() is "explorer.exe" or "taskmgr.exe" or "dotnet.exe" or "zeithub.panny.exe" || !running.TryGetValue(path, out var a) || res.ContainsKey(path)) continue;
            res[path] = a with { Name = NameOf(path, a.AppId, s.GetValue("InitialTooltip") as string) };
        }
        return [.. res.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>The Start menu name, then the one inside the file; the hint of the icon only when the file has nothing better.</summary>
    internal static string NameOf(string exe, string? app, string? hint)
    {
        if (app != null && Native.DisplayName("shell:AppsFolder\\" + app) is { } start) return start;
        var stem = Path.GetFileNameWithoutExtension(exe);
        var name = Config.ExeName(exe) ?? stem;
        if (!name.Equals(stem, StringComparison.OrdinalIgnoreCase) || hint?.Trim() is not { Length: > 0 and < 40 } h || h.Contains('\n')) return name;
        // Windows keeps the first hint for ever: "Steam - syncing" is what it was doing then, not its name
        if (h.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return h[..name.Length];
        return System.Text.RegularExpressions.Regex.Replace(h, @"\s+v?\d+(\.\d+)+$", "") is { Length: > 0 } clean ? clean : name;
    }

    public TrayPanel(RECT anchor, Config c) : base(anchor, c, 300) => Fill();

    async void Fill()
    {
        Body.Children.Clear();
        Head(Loc.T("Работают в фоне", "Running in the background"), true);
        var l = await Task.Run(Read);
        if (l.Count == 0) Head(Loc.T("Здесь пусто", "Nothing here"));
        foreach (var a in l)
        {
            var b = Line(a.Name, null, () => { Close(); Open(a); });
            b.ToolTip = a.Exe;
            var img = ImageOf(b);
            Icons.Load(new IconRequest(Shell(a) ?? a.Exe, Shape: IconShape.Tile, Light: Panny.App.IsLight), i => img.Source = i?.Get(24 * Px, true));
            b.MouseRightButtonUp += (_, e) => { e.Handled = true; Menu(a); };
        }
        var real = Ui.Button(Loc.T("Значки Windows", "Windows icons"), () => { Close(); Native.OpenTray(); });
        real.ToolTip = Loc.T("Скрытые значки у часов, с их собственными меню", "The hidden icons next to the clock, with their own menus");
        real.HorizontalAlignment = HorizontalAlignment.Left; real.Margin = new Thickness(4, 12, 4, 0);
        Body.Children.Add(real);
    }

    static string? Shell(App a) => a.AppId != null && Native.Item("shell:AppsFolder\\" + a.AppId) != null ? "shell:AppsFolder\\" + a.AppId : null;

    /// <summary>Its window if there is one; otherwise start it again, and it shows the window it has hidden.</summary>
    internal static void Open(App a)
    {
        if (Path.GetFileName(a.Exe).Equals("SecurityHealthSystray.exe", StringComparison.OrdinalIgnoreCase)) { WindowList.Launch(new DockItem { Path = "windowsdefender:", Name = a.Name }); return; }
        if (WindowList.Signal(a.Exe, a.Pids)) return;
        if (WindowList.Get().FirstOrDefault(w => w.Exe != null && (string.Equals(w.Exe, a.Exe, StringComparison.OrdinalIgnoreCase) || Target.Helper(a.Exe, w.Exe))) is { } w) WindowList.Activate(w.Handle);
        else WindowList.Launch(new DockItem { Path = Shell(a) ?? a.Exe, Name = a.Name });
    }

    void Menu(App a)
    {
        var m = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        m.Items.Add(Entry(Loc.T("Открыть", "Open"), () => { Close(); Open(a); }));
        m.Items.Add(Entry(Loc.T("Показать в папке", "Show in folder"), () => { Close(); Process.Start("explorer.exe", $"/select,\"{a.Exe}\""); }));
        m.Items.Add(new Separator());
        m.Items.Add(Entry(Loc.T("Завершить…", "End…"), () => End(a)));
        m.IsOpen = true;
    }

    void End(App a)
    {
        Hold = true;
        bool ok = End(this, a);
        Hold = false;
        if (ok) Fill();
    }

    /// <summary>Ask, then end every process of the program; false when the user said no.</summary>
    internal static bool End(Window owner, App a)
    {
        var ok = Dialog.Ask(owner, Loc.T($"Завершить «{a.Name}»?", $"End \"{a.Name}\"?"), Loc.T("Несохранённое в этой программе пропадёт.", "Unsaved work in it will be lost."), Loc.T("Завершить", "End"));
        if (!ok) return false;
        foreach (var id in a.Pids)
            try
            {
                using var p = Process.GetProcessById((int)id);
                // the number may belong to another program by now
                if (string.Equals(Native.Process(id).exe, a.Exe, StringComparison.OrdinalIgnoreCase)) p.Kill();
            }
            catch (ArgumentException) { } // already gone
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception e) { Panny.App.Error(e.Message); break; } // runs as administrator
        return true;
    }
}
