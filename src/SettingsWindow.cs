using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Panny;

static class Ui
{
    public static Brush Res(string k) => (Brush)Application.Current.Resources[k];

    public static void Dress(Window w)
    {
        w.Style = (Style)Application.Current.Resources["Page"];
        w.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/panny.ico"));
        w.SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(w).Handle;
            Native.Dwm(h, 20, App.IsLight ? 0 : 1);
            Native.Dwm(h, 35, App.IsLight ? 0xF7F5F4 : 0x110F0D); // title bar in the colour of the page
        };
    }

    public static TextBlock Text(string s, bool muted = false, double size = 13) => new() { Text = s, FontSize = size, Foreground = Res(muted ? "Muted" : "Text"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    public static Button Button(string s, Action a, bool primary = false)
    {
        var b = new Button { Content = s };
        if (primary) b.Style = (Style)Application.Current.Resources["Primary"];
        b.Click += (_, _) => a();
        return b;
    }
}

public sealed class SettingsWindow : Window
{
    readonly DockWindow _dock;
    readonly Config _c;
    readonly StackPanel _page = new() { Margin = new Thickness(22, 4, 16, 22) };
    readonly StackPanel _nav = new() { Margin = new Thickness(10, 12, 10, 12) };
    readonly ScrollViewer _scroll;
    readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(400) };
    /// <summary>The samples follow a slider when it stops: a rebuild would take it out of the hand.</summary>
    readonly DispatcherTimer _samples = new() { Interval = TimeSpan.FromMilliseconds(500) };
    StackPanel _card = null!;
    static int _tab; // survives a language or theme change

    static string T(string ru, string en) => Loc.T(ru, en);
    public static (FolderView, string)[] FolderViews =>
        [(FolderView.Grid, T("Плитки", "Tiles")), (FolderView.Menu, T("Меню", "Menu")), (FolderView.Fan, T("Веер", "Fan")), (FolderView.List, T("Список", "List")), (FolderView.Accordion, T("Гармошка", "Accordion")), (FolderView.Explorer, T("Проводник", "Explorer"))];

    public static (HideMode, string)[] HideModes => [(HideMode.Never, T("Не прятать", "Never")), (HideMode.Dodge, T("Под окнами", "Under windows")), (HideMode.Auto, T("Всегда", "Always"))];
    public static (Layer, string)[] Layers => [(Layer.Above, T("Поверх окон", "Above windows")), (Layer.Desktop, T("На рабочем столе", "On the desktop")), (Layer.Reserved, T("Занимает место", "Own space"))];
    public static (Edge, string)[] Edges => [(Edge.Bottom, T("Снизу", "Bottom")), (Edge.Top, T("Сверху", "Top")), (Edge.Left, T("Слева", "Left")), (Edge.Right, T("Справа", "Right"))];
    public static (ThemeMode, string)[] Themes => [(ThemeMode.Auto, T("Как в Windows", "Same as Windows")), (ThemeMode.Dark, T("Тёмная", "Dark")), (ThemeMode.Light, T("Светлая", "Light"))];

    public (string name, Action build)[] Tabs { get; }

    public SettingsWindow(DockWindow dock)
    {
        _dock = dock; _c = dock.Cfg;
        Ui.Dress(this);
        Title = "zeithub.panny"; Width = 780; Height = 660; MinWidth = 780; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Tabs = [(T("Общие", "General"), General), (T("Стиль", "Style"), Look), (T("Запущенные", "Open programs"), OpenTab), (T("Иконки", "Icons"), IconsTab), (T("Папки", "Folders"), Folders), (T("Анимация", "Animation"), Motion), (T("Док и место", "Dock and place"), Place), (T("Прятание", "Hiding"), Hiding), (T("Поведение", "Behaviour"), Behaviour), (T("Элементы", "Items"), Items)];
        var nav = _nav;
        for (int i = 0; i < Tabs.Length; i++)
        {
            int n = i;
            var r = new RadioButton { Content = Tabs[i].name, Style = (Style)Application.Current.Resources["Nav"], GroupName = "tabs", IsChecked = i == _tab };
            r.Checked += (_, _) => { _tab = n; Show(n); _scroll!.ScrollToTop(); };
            nav.Children.Add(r);
            // everything below is about one dock, the one chosen in the list
            if (i == 0) nav.Children.Add(new TextBlock { Text = T("Только док «", "Only the dock \"") + App.NameOf(_dock) + T("»", "\""), FontSize = 12, Foreground = Ui.Res("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(12, 12, 8, 6) });
        }
        var reset = Ui.Button(T("Сбросить настройки", "Reset settings"), Reset);
        reset.Margin = new Thickness(10); reset.FontSize = 12; reset.Padding = new Thickness(8, 7, 8, 7);
        DockPanel.SetDock(reset, Dock.Bottom);
        var side = new Border { Width = 180, Background = Ui.Res("Side"), Child = new DockPanel { Children = { reset } } };
        var docks = DockList();
        DockPanel.SetDock(docks, Dock.Bottom);
        ((DockPanel)side.Child).Children.Add(docks);
        ((DockPanel)side.Child).Children.Add(nav);
        _scroll = new ScrollViewer { Content = _page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        DockPanel.SetDock(side, Dock.Left);
        Content = new DockPanel { Children = { side, _scroll } };
        _samples.Tick += (_, _) => { if (System.Windows.Input.Mouse.LeftButton == System.Windows.Input.MouseButtonState.Pressed) return; _samples.Stop(); if (IsLoaded) Rebuild(); };
        _save.Tick += (_, _) => { _save.Stop(); _c.Save(); };
        Closed += (_, _) => { _samples.Stop(); _save.Stop(); _c.Save(); };
        Show(_tab);
    }

    /// <summary>Which dock these settings are for.</summary>
    StackPanel DockList()
    {
        var p = new StackPanel { Margin = new Thickness(10, 0, 10, 0) };
        p.Children.Add(new TextBlock { Text = T("Доки", "Docks"), FontSize = 12, Foreground = Ui.Res("Muted"), Margin = new Thickness(12, 0, 0, 6) });
        foreach (var c in App.Configs)
        {
            if (App.Docks.FirstOrDefault(x => x.Cfg == c) is not { } d)
            {
                var off = new RadioButton { Content = new TextBlock { Text = c.Title + T(" (закрыт)", " (closed)"), TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.6 }, ToolTip = T("Нажми, чтобы открыть снова", "Click to open it again"), Style = (Style)Application.Current.Resources["Nav"], GroupName = "docks" };
                off.Click += (_, _) => App.OpenSettings(App.OpenDock(c));
                p.Children.Add(off);
                continue;
            }
            var r = new RadioButton { Content = new TextBlock { Text = App.NameOf(d), TextTrimming = TextTrimming.CharacterEllipsis }, Style = (Style)Application.Current.Resources["Nav"], GroupName = "docks", IsChecked = d == _dock };
            r.Click += (_, _) => { if (d != _dock) App.OpenSettings(d); };
            p.Children.Add(r);
        }
        var add = Ui.Button(T("+ Новый док", "+ New dock"), () => App.AddDock(_dock));
        add.FontSize = 12; add.Margin = new Thickness(0, 6, 0, 0);
        p.Children.Add(add);
        if (!App.Configs.Any(c => c is { Running: true, Items.Count: 0 }))
        {
            var run = Ui.Button(T("+ Док запущенных", "+ Running dock"), () => App.AddDock(_dock, true));
            run.FontSize = 12; run.Margin = new Thickness(0, 6, 0, 0); run.ToolTip = T("Отдельный док, где видны только открытые программы", "A separate dock with nothing but the open programs");
            p.Children.Add(run);
        }
        return p;
    }

    void Changed() { App.Share(_dock); App.ThemeChanged(_c); _dock.Apply(); _save.Stop(); _save.Start(); }

    public StackPanel Show(int tab) { _page.Children.Clear(); Tabs[tab].build(); return _page; }

    public void Rebuild()
    {
        double y = _scroll.VerticalOffset;
        Show(_tab);
        _scroll.ScrollToVerticalOffset(y);
    }

    void Reset()
    {
        if (!Dialog.Ask(this, T("Вернуть исходные настройки?", "Reset all settings?"), T("Элементы дока останутся.", "The items of the dock stay."), T("Сбросить", "Reset"))) return;
        _c.Reset();
        Changed();
        if (IsLoaded) Rebuild();
    }

    /// <summary>What is the same for every dock.</summary>
    void General()
    {
        UpdateCard();
        Section(T("Вид", "Look"));
        Choice(T("Тёмная или светлая", "Dark or light"), Themes, () => _c.Theme, v => _c.Theme = v, true);
        Choice(T("Язык", "Language"), [("", T("Авто", "Auto")), ("ru", "Русский"), ("en", "English")], () => _c.Lang, v => { _c.Lang = v; Loc.Set(v); DesktopMenu.Set(_c.DesktopMenu); App.Share(_dock); Dispatcher.BeginInvoke(() => App.ReopenSettings()); });
        Section(T("Программа", "Program"));
        Toggle(T("Запускать вместе с Windows", "Start with Windows"), null, () => Config.AutoStart, v => Config.AutoStart = v);
        Toggle(T("Пункт в меню рабочего стола", "Entry in the desktop menu"), T("Правая кнопка на рабочем столе; в Windows 11 — под «Показать дополнительные параметры»", "Right click on the desktop; in Windows 11 it is under \"Show more options\""), () => _c.DesktopMenu, v => { _c.DesktopMenu = v; DesktopMenu.Set(v); });
        Toggle(T("Открывать программы на весь экран", "Open programs maximized"), T("Когда они запускаются из дока", "When they are started from the dock"), () => _c.Maximize, v => _c.Maximize = v);
        Section(T("Клавиши", "Keyboard"));
        Choice(T("Спрятать / показать", "Hide / show"), [.. DockWindow.Hotkeys.Select(k => (k.keys, k.keys == "" ? T("Нет", "None") : k.keys))], () => _c.Hotkey, v => _c.Hotkey = v, true);
        if (!_dock.HotkeyWorks) Hint(T("Это сочетание занято другой программой, выбери другое.", "Another program already uses this combination, choose another one."));
        Section(T("Рабочий стол", "Desktop"));
        Toggle(T("Скрыть значки рабочего стола", "Hide the desktop icons"), T("Файлы остаются на месте, меню «Рабочий стол» в доке их показывает", "The files stay where they are, the Desktop menu in the dock shows them"), () => _c.HideDesktop, v => { _c.HideDesktop = v; if (v) _dock.AddDesktop(); });
    }

    void Look()
    {
        Section(T("Стиль панели", "Panel style"));
        var tiles = new WrapPanel { Margin = new Thickness(0, 12, -8, 4) };
        var all = DockStyle.All(_c.Light);
        foreach (var s in all) tiles.Children.Add(Tile(s));
        _card.Children.Add(tiles);
        Buttons(Ui.Button(T("Добавить скин RocketDock…", "Add a RocketDock skin…"), ImportSkin));
        Section(T("Подстройка", "Fine tuning"));
        Slide(T("Непрозрачность", "Opacity"), 0, 1, 0.01, () => _c.Opacity, v => _c.Opacity = v, v => $"{v * 100:0}%");
        // only where it does something
        if (all.FirstOrDefault(s => s.Id == _c.Style) is { Round: < 0, Glass: false, SkinDir: null, Form: Form.Panel or Form.Islands or Form.Cells })
            Slide(T("Скругление", "Corner radius"), 0, 40, 1, () => _c.Radius, v => _c.Radius = v);
        Slide(T("Поля панели", "Panel padding"), 4, 30, 1, () => _c.Padding, v => _c.Padding = v);
        Slide(T("Расстояние между иконками", "Space between icons"), 0, 40, 1, () => _c.Spacing, v => _c.Spacing = v);
    }

    /// <summary>Which version this is, and the way to a newer one.</summary>
    void UpdateCard()
    {
        Section(T("Обновления", "Updates"));
        var state = Ui.Text("", true, 12);
        var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 12, 6), Children = { Ui.Text(T("Версия ", "Version ") + Updater.Current), state } };
        var news = Ui.Button(T("Что нового", "What's new"), Updater.OpenPage);
        var check = Ui.Button(T("Проверить", "Check"), () => _ = Updater.Check());
        var get = Ui.Button(Updater.Installed ? T("Обновить", "Update") : T("Скачать", "Download"), () => _ = Updater.Install(), true);
        news.Margin = check.Margin = new Thickness(0, 0, 8, 0);
        void Draw()
        {
            state.Text = Updater.Status; state.Visibility = Updater.Status == "" ? Visibility.Collapsed : Visibility.Visible;
            check.IsEnabled = get.IsEnabled = !Updater.Busy;
            news.Visibility = get.Visibility = Updater.Found != null ? Visibility.Visible : Visibility.Collapsed;
            check.Visibility = Updater.Found == null ? Visibility.Visible : Visibility.Collapsed;
        }
        Draw();
        // only while this page is on screen
        t.Loaded += (_, _) => { Updater.Changed -= Draw; Updater.Changed += Draw; Draw(); };
        t.Unloaded += (_, _) => Updater.Changed -= Draw;
        Row(t, new StackPanel { Orientation = Orientation.Horizontal, Children = { news, check, get } });
        Choice(T("Новые версии", "New versions"), [(Panny.Updates.Auto, T("Ставить самой", "Install by itself")), (Panny.Updates.Tell, T("Только сообщать", "Only tell")), (Panny.Updates.Off, T("Выключено", "Off"))], () => _c.Updates, v => _c.Updates = v, true);
        if (_c.Updates == Panny.Updates.Auto)
        {
            var hint = Ui.Text(T("Ставится, когда ты не за компьютером хотя бы 3 минуты. Доки и настройки остаются.", "Installed when you have been away for at least 3 minutes. Docks and settings stay."), true, 12);
            hint.Margin = new Thickness(0, 0, 0, 10); _card.Children.Add(hint);
        }
    }

    public void GoUpdates()
    {
        int n = Array.FindIndex(Tabs, x => x.build == General);
        _nav.Children.OfType<RadioButton>().ElementAt(n).IsChecked = true;
        Activate();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _page.Children.OfType<TextBlock>().FirstOrDefault(x => x.Text == T("Обновления", "Updates"))?.BringIntoView());
    }

    static readonly string[] Palette = ["#00F5A0", "#2EC5FF", "#4C8DFF", "#9C82FF", "#FF5FA8", "#FF5A5A", "#FF9A3D", "#FFD54A", "#FFFFFF"];

    /// <summary>How open programs and the active one look in the dock.</summary>
    void OpenTab()
    {
        void Later() => Dispatcher.BeginInvoke(() => { if (IsLoaded) Rebuild(); });
        Section(T("Как отмечать запущенные программы", "How open programs are marked"));
        var tiles = new WrapPanel { Margin = new Thickness(0, 12, -8, 4) };
        foreach (var (look, name) in OpenMarks.All)
        {
            var p = new StackPanel();
            p.Children.Add(new Border { Height = 78, Margin = new Thickness(6, 6, 6, 0), CornerRadius = new CornerRadius(6), Background = Wall(), Child = new OpenPreview(_c, look), ClipToBounds = true });
            p.Children.Add(new TextBlock { Text = name, FontSize = 12, Margin = new Thickness(8, 5, 8, 7), TextTrimming = TextTrimming.CharacterEllipsis });
            var r = new RadioButton { Content = p, Style = (Style)Application.Current.Resources["StyleTile"], GroupName = "open", IsChecked = _c.OpenLook == look };
            System.Windows.Automation.AutomationProperties.SetName(r, name);
            r.Click += (_, _) => { _c.OpenLook = look; Changed(); Later(); };
            tiles.Children.Add(r);
        }
        _card.Children.Add(tiles);
        if (App.Docks.Count > 1)
            Buttons(Ui.Button(T("Сделать так во всех доках", "Use in all docks"), () =>
            {
                foreach (var d in App.Docks.Where(d => d != _dock))
                {
                    (d.Cfg.OpenLook, d.Cfg.OpenPaint, d.Cfg.OpenColor, d.Cfg.OpenPower, d.Cfg.OpenFade, d.Cfg.Glow, d.Cfg.Mark) = (_c.OpenLook, _c.OpenPaint, _c.OpenColor, _c.OpenPower, _c.OpenFade, _c.Glow, _c.Mark);
                    d.Cfg.Save(); d.Apply();
                }
            }));
        if (_c.OpenLook != OpenLook.None) Section(T("Подстройка", "Fine tuning"));
        if (_c.OpenLook == OpenLook.Classic)
        {
            Toggle(T("Подсвечивать открытые программы", "Light up open programs"), T("Активная выделяется ярче", "The active one is brighter"), () => _c.Glow, v => { _c.Glow = v; Later(); });
            Choice(T("Отметка", "Mark"), [(Mark.Dot, T("Точка", "Dot")), (Mark.Bar, T("Черта", "Bar")), (Mark.None, T("Нет", "None"))], () => _c.Mark, v => _c.Mark = v, true);
        }
        else if (_c.OpenLook != OpenLook.None)
        {
            // the colour dash is about the colour of the icon, there is nothing to choose
            if (_c.OpenLook != OpenLook.ColorBar)
                Choice(T("Цвет", "Colour"), [(OpenPaint.Auto, T("Как в образце", "Suits the look")), (OpenPaint.Panel, T("Как у панели", "From the panel")), (OpenPaint.Icon, T("С иконки", "From the icon")), (OpenPaint.Own, T("Свой", "Own"))], () => _c.OpenPaint, v => _c.OpenPaint = v, true);
            if (_c.OpenPaint == OpenPaint.Own && _c.OpenLook != OpenLook.ColorBar) Colours(Later);
            Slide(T("Яркость", "Strength"), 0.3, 1, 0.05, () => _c.OpenPower, v => { _c.OpenPower = v; _samples.Stop(); _samples.Start(); }, v => $"{v * 100:0}%");
            Toggle(T("Плавный переход", "Smooth change"), T("Отметка перетекает, когда меняется активная программа", "The mark flows when another program becomes active"), () => _c.OpenFade, v => { _c.OpenFade = v; Later(); });
        }
        Section(T("Что показывать", "What to show"));
        Toggle(T("Показывать запущенные программы", "Show running programs"), T("Даже если они не закреплены в доке", "Even when they are not kept in the dock"), () => _c.Running, v => { _c.Running = v; Later(); });
        if (!_c.Running) return;
        Choice(T("Фоновые программы", "Background programs"), [(1, T("Отдельно", "Apart")), (2, T("Как окна", "Like windows")), (0, T("Не показывать", "Hide"))],
            () => !_c.Background ? 0 : _c.BackApart ? 1 : 2, v => { _c.Background = v > 0; if (v > 0) _c.BackApart = v == 1; }, true);
        Hint(T("Это программы без окна, только со значком у часов. «Отдельно»: в конце дока за чертой, мельче и без отметки.", "Programs without a window, with only an icon next to the clock. Apart: at the end of the dock behind a line, smaller and without a mark."));
        if (_c.Background && _c.NoBackground.Count > 0)
            Buttons(Ui.Button(T($"Вернуть скрытые: {_c.NoBackground.Count}", $"Bring back hidden ones: {_c.NoBackground.Count}"), () => { _c.NoBackground = []; Changed(); Later(); }));
    }

    /// <summary>Own colour: ready ones and a field for any other.</summary>
    void Colours(Action later)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        void Set(string v) { _c.OpenColor = v; Changed(); later(); }
        foreach (var x in Palette)
        {
            bool now = string.Equals(x, _c.OpenColor, StringComparison.OrdinalIgnoreCase);
            var dot = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(OpenMarks.Parse(x, Colors.White)), BorderBrush = Ui.Res(now ? "Text" : "Off"), BorderThickness = new Thickness(now ? 2.5 : 1), Cursor = System.Windows.Input.Cursors.Hand };
            var b = new Button { Content = dot, Padding = new Thickness(2), Margin = new Thickness(0, 0, 3, 0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), ToolTip = x };
            System.Windows.Automation.AutomationProperties.SetName(b, x);
            b.Click += (_, _) => Set(x);
            p.Children.Add(b);
        }
        var t = new TextBox { Text = _c.OpenColor, Width = 84, Margin = new Thickness(8, 0, 0, 0), MaxLength = 7, ToolTip = T("Любой цвет: #RRGGBB", "Any colour: #RRGGBB") };
        System.Windows.Automation.AutomationProperties.SetName(t, T("Код цвета", "Colour code"));
        void Take()
        {
            var v = "#" + t.Text.Trim().TrimStart('#').ToUpperInvariant();
            if (v == _c.OpenColor) return;
            if (System.Text.RegularExpressions.Regex.IsMatch(v, "^#[0-9A-F]{6}$")) Set(v); else t.Text = _c.OpenColor;
        }
        t.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Take(); };
        t.LostKeyboardFocus += (_, _) => Take();
        p.Children.Add(t);
        Row(Ui.Text(T("Свой цвет", "Own colour")), p);
    }

    Brush Wall() => _c.Light ? new LinearGradientBrush(Color.FromRgb(0xA9, 0xC6, 0xDC), Color.FromRgb(0xDC, 0xC3, 0xD0), 45) : new LinearGradientBrush(Color.FromRgb(0x3E, 0x5E, 0x7A), Color.FromRgb(0x72, 0x58, 0x70), 45);

    void IconsTab()
    {
        Section(T("Вид", "Look"));
        Choice(T("Форма", "Shape"), [(IconShape.Tile, T("Плитка", "Tile")), (IconShape.Circle, T("Круг", "Circle")), (IconShape.None, T("Как есть", "As they are"))], () => _c.Shape, v => _c.Shape = v, true);
        if (_c.Shape == IconShape.None)
            Toggle(T("Выравнивать размер", "Even out sizes"), T("Убирает пустые поля вокруг картинок", "Trims the empty margins around pictures"), () => _c.EvenIcons, v => _c.EvenIcons = v);
        Toggle(T("Свои картинки папок и корзины", "Own folder and bin pictures"), T("Вместо стандартных из Windows", "Instead of the Windows ones"), () => _c.OwnIcons, v => _c.OwnIcons = v);
        Slide(T("Размер", "Size"), 24, 128, 2, () => _c.IconSize, v => _c.IconSize = v);
        Toggle(T("Подписи при наведении", "Labels on hover"), null, () => _c.Labels, v => _c.Labels = v);
        Slide(T("Размер подписей", "Label size"), 9, 22, 0.5, () => _c.LabelSize, v => _c.LabelSize = v, v => $"{v:0.#}");
        Section(T("Набор иконок", "Icon pack"));
        var packs = IconPack.All();
        if (packs.Count > 0) Choice(T("Набор", "Pack"), [("", T("Системные", "System")), .. packs.Select(p => (p, p))], () => _c.Pack, v => _c.Pack = v);
        var hint = Ui.Text(T("Папка или zip с картинками PNG и ICO, названными как программы: chrome.png, thunderbird.png, folder.png, trash.png. Чего в наборе нет, останется системным.",
            "A folder or zip of PNG and ICO pictures named after programs: chrome.png, thunderbird.png, folder.png, trash.png. Whatever is missing stays as it is."), true, 12);
        hint.Margin = new Thickness(0, 10, 0, 8);
        _card.Children.Add(hint);
        Buttons(Ui.Button(T("Добавить zip…", "Add a zip…"), () => { var d = new Microsoft.Win32.OpenFileDialog { Filter = "Zip|*.zip" }; if (d.ShowDialog(this) == true) ImportPack(d.FileName); }),
            Ui.Button(T("Добавить папку…", "Add a folder…"), () => { var d = new Microsoft.Win32.OpenFolderDialog(); if (d.ShowDialog(this) == true) ImportPack(d.FolderName); }));
    }

    void Folders()
    {
        Section(T("Папки в доке", "Folders in the dock"));
        Choice(T("Раскрывать", "Open as"), FolderViews, () => _c.FolderView, v => _c.FolderView = v, true);
        var hint = Ui.Text(_c.FolderView switch
        {
            FolderView.Grid => T("Окно с крупными иконками над доком, по подпапкам можно ходить.", "A window of large icons above the dock; you can walk into subfolders."),
            FolderView.Menu => T("Как меню «Пуск»: программы, папки и файлы по разделам, сверху поиск.", "Like a start menu: programs, folders and files in sections, with search."),
            FolderView.Fan => T("Первые 9 файлов дугой вверх от папки. Если док сбоку, вместо веера будут плитки.", "The first 9 files in an arc above the folder. On a side edge tiles are used instead."),
            FolderView.List => T("Строки с именами, подпапки разворачиваются на месте.", "Rows with names; subfolders unfold in place."),
            FolderView.Accordion => T("Содержимое выезжает прямо в доке рядом с папкой, до 12 иконок.", "The contents slide out inside the dock next to the folder, up to 12 icons."),
            _ => T("Обычное окно Проводника.", "A normal Explorer window.")
        }, true, 12);
        hint.Margin = new Thickness(0, 2, 0, 10);
        _card.Children.Add(hint);
        Choice(T("Иконка папки", "Folder icon"), [(FolderLook.Folder, T("Папка", "Folder")), (FolderLook.Preview, T("Стопка файлов", "Pile of files"))], () => _c.FolderLook, v => _c.FolderLook = v);
        Choice(T("Порядок", "Order"), [(FolderSort.Name, T("По имени", "Name")), (FolderSort.Date, T("Сначала новые", "Newest first")), (FolderSort.Type, T("По типу", "Type"))], () => _c.FolderSort, v => _c.FolderSort = v);
        var own = Ui.Text(T("Для одной папки вид можно задать отдельно: правый клик по ней → «Как раскрывать».", "One folder can have its own way: right-click it, then \"Open as\"."), true, 12);
        own.Margin = new Thickness(0, 6, 0, 10);
        _card.Children.Add(own);
    }

    static string Pace(double v) => v == 0 ? T("выкл", "off") : $"×{v:0.0}";
    static string Sec(double v) => v == 0 ? T("сразу", "at once") : T($"{v:0.0#} с", $"{v:0.0#} s");

    void Motion()
    {
        Section(T("Скорость", "Speed"));
        Slide(T("Анимация", "Animation"), 0, 3, 0.1, () => _c.Speed, v => _c.Speed = v, Pace);
        Section(T("Увеличение", "Magnification"));
        Slide(T("Сила", "Strength"), 1, 3, 0.05, () => _c.Zoom, v => _c.Zoom = v, v => v == 1 ? T("нет", "off") : $"×{v:0.##}");
        Slide(T("Ширина волны", "Wave width"), 1, 5, 0.1, () => _c.Range, v => _c.Range = v, v => $"{v:0.#}");
        Section(T("Запуск", "Launch"));
        Toggle(T("Иконка подпрыгивает", "The icon bounces"), null, () => _c.Bounce, v => _c.Bounce = v);
    }

    void Place()
    {
        Section(T("Этот док", "This dock"));
        var name = new TextBox { Text = App.NameOf(_dock), Width = 220 };
        System.Windows.Automation.AutomationProperties.SetName(name, T("Название", "Name"));
        name.LostKeyboardFocus += (_, _) => { if (name.Text.Trim() != App.NameOf(_dock)) { _c.Name = name.Text.Trim(); Changed(); Dispatcher.BeginInvoke(() => { if (IsLoaded) App.ReopenSettings(); }); } };
        Row(Ui.Text(T("Название", "Name")), name);
        if (App.Docks.Count > 1) Buttons(Ui.Button(T("Закрыть этот док", "Close this dock"), () => App.CloseDock(_c)));
        if (App.CanRemove) Buttons(Ui.Button(T("Удалить этот док…", "Delete this dock…"), () => App.RemoveDock(_dock)));
        Section(T("Поверх окон или под ними", "Above or below windows"));
        Choice(T("Где держать док", "Keep the dock"), Layers, () => _c.Layer, v => _c.Layer = v, true);
        if (_c.Reserve) Hint(T("Как панель задач: развёрнутые окна заканчиваются у дока, поэтому он всегда на виду.", "Like the taskbar: maximized windows end at the dock, so it is always in sight."));
        else if (_c.OnTop) Hint(T("Всегда поверх остальных окон. Когда уступать им место, решает раздел «Прятание».", "Always above other windows. When it steps aside for them is set in Hiding."));
        else Hint(T("Окна закрывают док. Чтобы он всплыл, прижми курсор к краю экрана.", "Windows cover the dock. Push the cursor against the screen edge to bring it up."));
        Section(T("Где стоит док", "Where the dock sits"));
        Choice(T("Край экрана", "Screen edge"), Edges, () => _c.Edge, v => _c.Edge = v);
        var screens = System.Windows.Forms.Screen.AllScreens;
        if (screens.Length > 1)
            Choice(T("Монитор", "Monitor"), [.. screens.Select((s, i) => (s.DeviceName, $"{i + 1}"))], () => screens.Any(s => s.DeviceName == _c.Monitor) ? _c.Monitor : System.Windows.Forms.Screen.PrimaryScreen!.DeviceName, v => _c.Monitor = v);
        Slide(T("Отступ от края", "Distance from edge"), 0, 60, 1, () => _c.Gap, v => _c.Gap = v);
        Slide(T("Сдвиг вдоль края", "Shift along the edge"), -100, 100, 5, () => _c.Offset, v => _c.Offset = v, v => $"{v:0}%");
    }

    void Hiding()
    {
        Section(T("Когда прятать", "When to hide"));
        if (!_c.Reserve)
        // below the windows there is nothing to step aside from
        Choice(T("Прятать док", "Hide the dock"), _c.OnTop ? HideModes : [.. HideModes.Where(m => m.Item1 != HideMode.Dodge)], () => !_c.OnTop && _c.Hide == HideMode.Dodge ? HideMode.Never : _c.Hide, v => _c.Hide = v, true);
        if (_c.Layer == Layer.Above && _c.Hide == HideMode.Dodge)
            Choice(T("Уступать место", "Step aside for"), [(DodgeWhat.Any, T("Любому окну", "Any window")), (DodgeWhat.Active, T("Активному", "The active one")), (DodgeWhat.Maximized, T("Развёрнутому", "Maximized"))], () => _c.Dodge, v => _c.Dodge = v);
        Toggle(T("Прятать в полноэкранных играх и видео", "Hide in full-screen games and video"), null, () => _c.HideFullscreen, v => _c.HideFullscreen = v);
        if (!_c.Reserve) Section(T("Как прятать", "How to hide"));
        if (!_c.Reserve)
        {
        Slide(T("Ждать перед прятанием", "Wait before hiding"), 0, 3, 0.05, () => _c.HideDelay, v => _c.HideDelay = v, Sec);
        Slide(T("Ждать перед появлением", "Wait before showing"), 0, 2, 0.05, () => _c.RevealDelay, v => _c.RevealDelay = v, Sec);
        Slide(T("Скорость", "Speed"), 0, 3, 0.1, () => _c.HideSpeed, v => _c.HideSpeed = v, Pace);
        }
    }

    void Hint(string s)
    {
        var t = Ui.Text(s, true, 12);
        t.Margin = new Thickness(0, 2, 0, 10);
        _card.Children.Add(t);
    }

    void Behaviour()
    {
        Section(T("Мышь", "Mouse"));
        Toggle(T("Клик по активной программе сворачивает её", "Clicking the active program minimizes it"), null, () => _c.ClickMinimizes, v => _c.ClickMinimizes = v);
        Choice(T("Средняя кнопка", "Middle button"), [(MiddleClick.NewWindow, T("Новое окно", "New window")), (MiddleClick.Close, T("Закрыть", "Close")), (MiddleClick.None, T("Ничего", "Nothing"))], () => _c.Middle, v => _c.Middle = v);
        Toggle(T("Колесо листает окна программы", "The wheel goes through a program's windows"), null, () => _c.Wheel, v => _c.Wheel = v);
        Section(T("Элементы", "Items"));
        Toggle(T("Запретить перетаскивание", "Lock the items"), null, () => _c.Locked, v => _c.Locked = v);
    }

    void Items()
    {
        Section(T("Что лежит в доке", "What is in the dock"));
        var l = _dock.Pinned;
        foreach (var s in l)
        {
            var img = new Image { Width = 26, Height = 26, Source = s.Icon?.Get(26 * VisualTreeHelper.GetDpi(this).DpiScaleX, true), Margin = new Thickness(0, 0, 12, 0) };
            var name = Ui.Text(s.Item.Kind == ItemKind.Separator ? T("Разделитель", "Separator") : s.Item.Name, s.Item.Kind == ItemKind.Separator);
            var left = new DockPanel { Children = { img, name } };
            var right = new StackPanel { Orientation = Orientation.Horizontal };
            void Small(string text, string tip, Action a, bool on = true)
            {
                var b = Ui.Button(text, () => { a(); Rebuild(); });
                b.Padding = new Thickness(9, 4, 9, 4); b.Margin = new Thickness(6, 0, 0, 0); b.ToolTip = tip; b.IsEnabled = on;
                System.Windows.Automation.AutomationProperties.SetName(b, tip);
                right.Children.Add(b);
            }
            Small("↑", T("Выше", "Up"), () => _dock.MoveItem(s, -1), s != l[0]);
            Small("↓", T("Ниже", "Down"), () => _dock.MoveItem(s, 1), s != l[^1]);
            if (s.Item.Kind != ItemKind.Separator) Small("✎", T("Изменить", "Edit"), () => _dock.Edit(s));
            Small("✕", T("Убрать", "Remove"), () => _dock.RemoveItem(s));
            Row(left, right);
        }
        var add = Ui.Button(T("Добавить…", "Add…"), () => { }, true);
        add.Click += (_, _) =>
        {
            var m = new ContextMenu { PlacementTarget = add, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            _dock.AddMenu(m.Items);
            foreach (var i in m.Items.OfType<MenuItem>().SelectMany(x => x.HasItems ? x.Items.OfType<MenuItem>() : [x])) i.Click += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, Rebuild);
            m.IsOpen = true;
        };
        Buttons(add);
        Section(T("Звук, фон и питание", "Sound, background and power"));
        void Own(string id, string? hint) => Toggle(Quick.Title(id), hint, () => _dock.HasQuick(id), v => { _dock.SetQuick(id, v); Dispatcher.BeginInvoke(DispatcherPriority.Background, Rebuild); });
        Own(Quick.SoundId, T("Громкость, устройства, программы и микрофон; колесо над значком меняет громкость", "Volume, devices, programs and the microphone; the wheel over the icon changes the volume"));
        Own(Quick.Tray, T("Программы, которые прячутся у часов", "Programs that hide next to the clock"));
        Own(Quick.Power, T("Всё сразу: блокировка, сон, выход, перезагрузка, выключение", "All at once: lock, sleep, sign out, restart, shut down"));
        Own(Quick.Off, null); Own(Quick.Restart, null); Own(Quick.Sleep, null);
    }

    void Buttons(params Button[] b)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 12) };
        foreach (var x in b) { x.Margin = new Thickness(0, 0, 8, 0); p.Children.Add(x); }
        _card.Children.Add(p);
    }

    void Section(string title)
    {
        _page.Children.Add(new TextBlock { Text = title, FontSize = 15, Foreground = Ui.Res("Text"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 16, 0, 8) });
        _card = new StackPanel();
        _page.Children.Add(new Border { Background = Ui.Res("Card"), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 4, 16, 4), Child = _card });
    }

    Grid Row(FrameworkElement left, FrameworkElement right, double leftWidth = double.NaN)
    {
        var g = new Grid { MinHeight = 42 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = double.IsNaN(leftWidth) ? new GridLength(1, GridUnitType.Star) : new GridLength(leftWidth) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = double.IsNaN(leftWidth) ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
        right.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(right, 1);
        g.Children.Add(left); g.Children.Add(right);
        _card.Children.Add(g);
        return g;
    }

    void Slide(string title, double min, double max, double step, Func<double> get, Action<double> set, Func<double, string>? show = null)
    {
        show ??= v => $"{v:0}";
        var value = Ui.Text(show(get()), true);
        value.Width = 48; value.TextAlignment = TextAlignment.Right;
        var s = new Slider { Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step * 4, Value = get(), VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(s, title);
        s.ValueChanged += (_, e) => { var v = Math.Round(e.NewValue, 3); set(v); value.Text = show(v); Changed(); };
        var p = new DockPanel();
        DockPanel.SetDock(value, Dock.Right);
        p.Children.Add(value); p.Children.Add(s);
        Row(Ui.Text(title), p, 200);
    }

    void Toggle(string title, string? hint, Func<bool> get, Action<bool> set)
    {
        var c = new CheckBox { Style = (Style)Application.Current.Resources["Switch"], IsChecked = get() };
        System.Windows.Automation.AutomationProperties.SetName(c, title);
        c.Click += (_, _) => { set(c.IsChecked == true); Changed(); };
        var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 12, 6) };
        t.Children.Add(Ui.Text(title));
        if (hint != null) t.Children.Add(Ui.Text(hint, true, 12));
        Row(t, c);
    }

    void Choice<T>(string title, (T value, string text)[] options, Func<T> get, Action<T> set, bool rebuild = false)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (v, text) in options)
        {
            var r = new RadioButton { Content = text, Style = (Style)Application.Current.Resources["Segment"], GroupName = title, IsChecked = Equals(v, get()) };
            r.Click += (_, _) => { set(v); Changed(); if (rebuild) Dispatcher.BeginInvoke(() => { if (IsLoaded) Rebuild(); }); };
            p.Children.Add(r);
        }
        Row(Ui.Text(title), new Border { Background = Ui.Res("Bg"), CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Margin = new Thickness(0, 5, 0, 5), Child = p });
    }

    RadioButton Tile(DockStyle s)
    {
        var p = new StackPanel();
        p.Children.Add(new Border { Height = 58, Margin = new Thickness(6, 6, 6, 0), CornerRadius = new CornerRadius(6), Background = Wall(), Child = new StylePreview(DockStyle.Load(s.Id, Edge.Bottom, _c.Light)), ClipToBounds = true });
        p.Children.Add(new TextBlock { Text = s.Name, FontSize = 12, Margin = new Thickness(8, 5, 8, 7), TextTrimming = TextTrimming.CharacterEllipsis });
        var r = new RadioButton { Content = p, Style = (Style)Application.Current.Resources["StyleTile"], GroupName = "style", IsChecked = _c.Style == s.Id };
        r.Click += (_, _) => { _c.Style = s.Id; Changed(); Dispatcher.BeginInvoke(Rebuild); };
        return r;
    }

    void ImportPack(string source)
    {
        try { _c.Pack = IconPack.Import(source); _dock.ReloadIcons(); Changed(); Rebuild(); }
        catch (Exception e) { App.Log(e); App.Error(e.Message); }
    }

    void ImportSkin()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Filter = Loc.T("Скин RocketDock", "RocketDock skin") + "|*.zip;*.ini" };
        if (d.ShowDialog(this) != true) return;
        try
        {
            var id = DockStyle.Import(d.FileName);
            _c.Style = id; _c.Opacity = 1;
            Changed();
            Rebuild();
        }
        catch (Exception e) { App.Log(e); App.Error(e.Message); }
    }
}

sealed class StylePreview(DockStyle style) : FrameworkElement
{
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, px = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var body = new Rect(12, h - 36, w - 24, 26);
        if (style.Glass) dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(150, style.Fill[0].R, style.Fill[0].G, style.Fill[0].B)), null, body, 6, 6);
        style.Shadow = false;
        var icons = Enumerable.Range(0, 3).Select(i => { double z = i == 1 ? 20 : 15; return new Rect(w / 2 + (i - 1) * 23 - z / 2, h - 15 - z, z, z); }).ToList();
        List<Rect>? parts = style.Form switch
        {
            Form.Cells => [.. icons.Select(r => { r.Inflate(3, 3); return r; })],
            Form.Islands => [new Rect(12, body.Y, w - 24 - 36, 26), new Rect(w - 44, body.Y, 32, 26)],
            _ => null
        };
        if (style.Form == Form.Islands) icons = [.. icons.Select((r, i) => { r.X += i == 2 ? 8 : -10; return r; })];
        style.DrawBody(dc, body, 8, 0.9, px, Edge.Bottom, parts);
        Color[] c = [Color.FromRgb(0x2E, 0xC5, 0xFF), Color.FromRgb(0xFF, 0xC2, 0x4D), Color.FromRgb(0x2E, 0xE5, 0x9D)];
        for (int i = 0; i < 3; i++) dc.DrawRoundedRectangle(new SolidColorBrush(c[i]), null, icons[i], 4, 4);
    }
}

/// <summary>Everything from the Start menu, with search.</summary>
public sealed class AppPicker : Window
{
    public List<DockItem> Picked = [];
    readonly ListBox _list = new() { Background = Brushes.Transparent, BorderThickness = new Thickness(0), SelectionMode = SelectionMode.Extended };
    readonly TextBox _find = new() { Margin = new Thickness(0, 0, 0, 10) };
    List<(string name, string path)> _all = [];
    readonly Dictionary<string, ImageSource?> _icons = [];

    public AppPicker()
    {
        Ui.Dress(this);
        Title = Loc.T("Добавить программу", "Add a program"); Width = 420; Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        System.Windows.Automation.AutomationProperties.SetName(_find, Loc.T("Поиск", "Search"));
        var add = Ui.Button(Loc.T("Добавить", "Add"), Done, true);
        add.IsDefault = true; add.HorizontalAlignment = HorizontalAlignment.Right; add.Margin = new Thickness(0, 12, 0, 0);
        var p = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(_find, Dock.Top); DockPanel.SetDock(add, Dock.Bottom);
        p.Children.Add(_find); p.Children.Add(add); p.Children.Add(_list);
        Content = p;
        _find.TextChanged += (_, _) => Fill();
        _list.MouseDoubleClick += (_, _) => Done();
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        Loaded += (_, _) =>
        {
            Activate(); _find.Focus();
            var t = new Thread(() =>
            {
                try { var l = Read(); Dispatcher.BeginInvoke(() => { _all = l; Fill(); }); }
                catch (Exception e) { App.Log(e); }
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        };
    }

    static List<(string, string)> Read()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
        var l = new List<(string, string)>();
        foreach (dynamic i in shell.NameSpace("shell:AppsFolder").Items()) l.Add(((string)i.Name, "shell:AppsFolder\\" + (string)i.Path));
        return [.. l.OrderBy(x => x.Item1, StringComparer.CurrentCultureIgnoreCase)];
    }

    void Fill()
    {
        _list.Items.Clear();
        foreach (var (name, path) in _all.Where(a => a.name.Contains(_find.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)))
        {
            var img = new Image { Width = 28, Height = 28, Margin = new Thickness(0, 0, 12, 0) };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { img, Ui.Text(name) } };
            // only rows that are really on screen ask for their icon
            img.Loaded += (_, _) =>
            {
                if (_icons.TryGetValue(path, out var have)) { img.Source = have; return; }
                Icons.Load(new IconRequest(path), s => img.Source = _icons[path] = s?.Get(56, true));
            };
            _list.Items.Add(new ListBoxItem { Content = row, Tag = new DockItem { Name = name, Path = path } });
        }
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    void Done()
    {
        Picked = [.. _list.SelectedItems.Cast<ListBoxItem>().Select(i => (DockItem)i.Tag)];
        if (Picked.Count > 0) DialogResult = true;
    }
}

public sealed class ItemDialog : Window
{
    public ItemDialog(DockItem i)
    {
        Ui.Dress(this);
        Title = i.Name; Width = 460; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var p = new StackPanel { Margin = new Thickness(18, 6, 18, 18) };
        TextBox Field(string label, string value, string? browse = null)
        {
            p.Children.Add(new TextBlock { Text = label, Foreground = Ui.Res("Muted"), Margin = new Thickness(2, 10, 0, 5) });
            var t = new TextBox { Text = value };
            System.Windows.Automation.AutomationProperties.SetName(t, label);
            var d = new DockPanel();
            if (browse != null)
            {
                var b = Ui.Button(Loc.T("Выбрать…", "Browse…"), () =>
                {
                    var f = new Microsoft.Win32.OpenFileDialog { Filter = browse, DereferenceLinks = false };
                    if (f.ShowDialog(this) == true) t.Text = f.FileName;
                });
                b.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(b, Dock.Right);
                d.Children.Add(b);
            }
            d.Children.Add(t);
            p.Children.Add(d);
            return t;
        }
        var name = Field(Loc.T("Название", "Name"), i.Name);
        TextBox? path = null, args = null;
        if (i.Kind == ItemKind.App)
        {
            path = Field(Loc.T("Программа, файл, папка или ссылка", "Program, file, folder or link"), i.Path, Loc.T("Все файлы", "All files") + "|*.*");
            args = Field(Loc.T("Параметры запуска", "Arguments"), i.Args);
        }
        var icon = Field(Loc.T("Своя иконка (пусто — системная)", "Custom icon (empty for the system one)"), i.Icon, Loc.T("Картинки и программы", "Pictures and programs") + "|*.png;*.ico;*.jpg;*.exe");
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = Ui.Button(Loc.T("Отмена", "Cancel"), Close);
        cancel.IsCancel = true; cancel.Margin = new Thickness(0, 0, 8, 0);
        var ok = Ui.Button(Loc.T("Сохранить", "Save"), () =>
        {
            i.Name = name.Text.Trim(); i.Icon = icon.Text.Trim().Trim('"');
            if (path != null) { if (path.Text.Trim() != "") i.Path = path.Text.Trim().Trim('"'); i.Args = args!.Text.Trim(); }
            DialogResult = true;
        }, true);
        ok.IsDefault = true;
        row.Children.Add(cancel); row.Children.Add(ok);
        p.Children.Add(row);
        Content = p;
        Loaded += (_, _) => { Activate(); name.Focus(); name.SelectAll(); };
    }
}
