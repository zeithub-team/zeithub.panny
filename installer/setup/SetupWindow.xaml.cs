using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static PannySetup.Setup;

namespace PannySetup;

/// <summary>The window of the setup, in the look of the zeithub.otto one: slides on the left, the choices on the right.</summary>
public partial class SetupWindow : Window
{
    enum Step { Options, Working, Done }

    readonly (string icon, string title, string text, string[] tags)[] _slides =
    [
        ("\uE71D", T("Док для твоих программ", "A dock for your programs"), T("Запускает, переключает и сворачивает окна одним кликом. Прячется под окнами и не мешает играм на весь экран.", "Starts, switches and minimizes windows with one click. Hides under windows and leaves full-screen games alone."), [T("Окна", "Windows"), T("Несколько доков", "Several docks"), T("Горячая клавиша", "Hotkey")]),
        ("\uE8B7", T("Программы по папкам", "Programs in folders"), T("Игры, интернет, разработка и остальное раскладываются по категориям сами. Папки открываются прямо в доке.", "Games, internet, development and the rest sort themselves into categories. Folders open inside the dock."), [T("Игры", "Games"), T("Интернет", "Internet"), T("Рабочий стол", "Desktop")]),
        ("\uE790", T("29 стилей", "29 styles"), T("Тёмный и светлый вид, стекло, неон, полка и другие. Подходят скины RocketDock и свои наборы значков.", "Dark and light, glass, neon, shelf and more. RocketDock skins and icon packs work too."), [T("Темы", "Themes"), T("Значки", "Icons"), "RocketDock"]),
        ("\uE767", T("Звук, фон и питание", "Sound, background, power"), T("Громкость программ, фоновые программы и выключение компьютера, без нижней панели Windows.", "Volume of programs, background programs and shutting down, without the Windows taskbar."), [T("Громкость", "Volume"), T("Фон", "Background"), T("Питание", "Power")]),
    ];

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly bool _updating = Installed;
    string _dir = DefaultDir;
    int _slide;
    Step _step;

    public SetupWindow()
    {
        InitializeComponent();
        var o = new Options();
        VersionText.Text = T("версия ", "version ") + Setup.Version + " · zeithub.team";
        PathText.Text = _dir;
        FolderLabel.Text = T("ПАПКА УСТАНОВКИ", "INSTALL FOLDER");
        BrowseBtn.Content = T("Изменить", "Change");
        BrowseBtn.IsEnabled = !_updating; // a second copy in another folder would only confuse
        FillBox.Content = HasConfig ? T("Дополнить док программами", "Add programs to the dock") : T("Собрать док автоматически", "Fill the dock for me");
        FillHint.Text = HasConfig ? T("Ярлыки рабочего стола и папки по категориям; то, что уже в доке, останется", "Desktop shortcuts and folders by category; what is in the dock stays")
            : T("Ярлыки рабочего стола и программы, разложенные по папкам", "Desktop shortcuts and your programs sorted into folders");
        AutoBox.Content = T("Запускать вместе с Windows", "Start with Windows");
        DesktopBox.Content = T("Ярлык на рабочем столе", "Desktop shortcut");
        LaunchBox.Content = T("Открыть после установки", "Open after installing");
        FillBox.IsChecked = o.Fill; AutoBox.IsChecked = o.AutoStart; DesktopBox.IsChecked = o.Desktop;

        for (int i = 0; i < _slides.Length; i++)
        {
            int n = i;
            var dot = new Border { Height = 6, Width = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand };
            dot.MouseLeftButtonDown += (_, e) => { e.Handled = true; ShowSlide(n); _timer.Stop(); _timer.Start(); };
            Dots.Children.Add(dot);
        }
        ShowSlide(0, false);
        _timer.Tick += (_, _) => ShowSlide((_slide + 1) % _slides.Length);
        _timer.Start();
        GoTo(Step.Options);
    }

    void GoTo(Step step)
    {
        _step = step;
        OptionsPanel.Visibility = step == Step.Options ? Visibility.Visible : Visibility.Collapsed;
        ProgressPanel.Visibility = step == Step.Options ? Visibility.Collapsed : Visibility.Visible;
        (StepTitle.Text, StepHint.Text, MainBtn.Content) = step switch
        {
            Step.Options => (_updating ? T("Обновление", "Update") : T("Установка", "Install"),
                _updating ? T("Док уже установлен: программа обновится, доки и настройки останутся.", "The dock is already installed: it is updated, your docks and settings stay.") : T("Права администратора не нужны.", "No administrator rights needed."),
                (object)(_updating ? T("Обновить", "Update") : T("Установить", "Install"))),
            Step.Working => (_updating ? T("Обновляю", "Updating") : T("Устанавливаю", "Installing"), "", T("Подожди…", "Please wait…")),
            _ => (T("Готово", "Done"), "", LaunchBox.IsChecked == true ? T("Открыть док", "Open the dock") : T("Закрыть", "Close")),
        };
        MainBtn.IsEnabled = step != Step.Working;
    }

    // slides in from the right; the active dot stretches into a pill
    void ShowSlide(int i, bool animate = true)
    {
        _slide = i;
        (SlideIcon.Text, SlideTitle.Text, SlideText.Text, var tags) = _slides[i];
        SlideTags.Children.Clear();
        foreach (var tag in tags)
            SlideTags.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 8), BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.FromArgb(0x1A, 0, 0xF5, 0xA0)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0, 0xF5, 0xA0)),
                Child = new TextBlock { Text = tag, FontSize = 12 },
            });
        for (int d = 0; d < Dots.Children.Count; d++)
        {
            var dot = (Border)Dots.Children[d];
            dot.Background = (Brush)FindResource(d == i ? "Mint" : "Stroke");
            dot.BeginAnimation(WidthProperty, new DoubleAnimation(d == i ? 26 : 6, TimeSpan.FromMilliseconds(250)));
        }
        if (!animate) return;
        Slide.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(450)));
        SlideShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(30, 0, TimeSpan.FromMilliseconds(450)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    void Browse_Click(object s, RoutedEventArgs e)
    {
        using var d = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = Path.GetDirectoryName(_dir) };
        if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) PathText.Text = _dir = Path.Combine(d.SelectedPath, "zeithub.panny");
    }

    async void Main_Click(object s, RoutedEventArgs e)
    {
        if (_step == Step.Done) { if (LaunchBox.IsChecked == true) Start(_dir); Close(); return; }
        if (_step == Step.Working) return;
        var o = new Options { Dir = _dir, Fill = FillBox.IsChecked == true, AutoStart = AutoBox.IsChecked == true, Desktop = DesktopBox.IsChecked == true };
        GoTo(Step.Working);
        try
        {
            await Task.Run(() => Install(o, (t, p, d) => Dispatcher.Invoke(() => Status(t, p, d))));
            GoTo(Step.Done);
            Status(T("Готово!", "Done!"), 1, T("Док установлен. Он есть и в меню «Пуск».", "The dock is installed. You will find it in the Start menu too."));
        }
        catch (Exception x)
        {
            GoTo(Step.Options);
            StepHint.Text = T("Не получилось: ", "Installation failed: ") + x.Message;
            MainBtn.Content = T("Повторить", "Try again");
        }
    }

    void Status(string title, double progress, string detail)
    {
        StatusText.Text = title;
        PercentText.Text = $"{progress * 100:0}%";
        DetailText.Text = detail;
        Bar.BeginAnimation(WidthProperty, new DoubleAnimation(((FrameworkElement)Bar.Parent).ActualWidth * progress, TimeSpan.FromMilliseconds(200)));
    }

    void Close_Click(object s, RoutedEventArgs e) { if (_step != Step.Working) Close(); }

    void Drag(object s, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); }
}
