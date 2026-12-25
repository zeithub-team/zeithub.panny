using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace Panny;

public enum Edge { Bottom, Top, Left, Right }
public enum HideMode { Never, Dodge, Auto }
/// <summary>Which windows make the dock step aside.</summary>
public enum DodgeWhat { Any, Active, Maximized }
public enum Layer { Above, Desktop, Reserved }
public enum MiddleClick { NewWindow, Close, None }
public enum ThemeMode { Auto, Dark, Light }
/// <summary>Auto: installed while nobody is at the computer.</summary>
public enum Updates { Auto, Tell, Off }
public enum Mark { Dot, Bar, None }
public enum ItemKind { App, Separator, RecycleBin }

public class DockItem
{
    public ItemKind Kind { get; set; }
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Args { get; set; } = "";
    /// <summary>Custom picture; empty means the system icon.</summary>
    public string Icon { get; set; } = "";
    /// <summary>For folders: null follows the common setting.</summary>
    public FolderView? View { get; set; }
}

public class Config
{
    public string Name { get; set; } = "";
    /// <summary>config.json for the first dock, dock-N.json for the others.</summary>
    [JsonIgnore] public string FilePath { get; private set; } = "";
    /// <summary>Room taken by docks that sit at the same place, closer to the edge.</summary>
    [JsonIgnore] public double Stack { get; set; }
    [JsonIgnore] public double Base => Gap + Stack;
    [JsonIgnore] public double Depth => 2 * Padding + IconSize;

    /// <summary>Closed for now; the items and settings stay, and it can be opened again.</summary>
    public bool Closed { get; set; }
    /// <summary>Programs the user has put into another category. Replaced, never changed in place: docks compare it to see what is new.</summary>
    public Dictionary<string, string> Categories { get; set; } = [];
    /// <summary>Folders the user has arranged by hand: folder, then paths in their order. Replaced, never changed in place.</summary>
    public Dictionary<string, List<string>> Order { get; set; } = [];
    [JsonIgnore] public bool First => FilePath == File_;
    [JsonIgnore] public string Title => Name != "" ? Name : Loc.T("Док ", "Dock ") + (First ? "1" : System.IO.Path.GetFileNameWithoutExtension(FilePath).Replace("dock-", ""));

    /// <summary>These belong to the whole program, not to one dock.</summary>
    static readonly string[] Shared = [nameof(Theme), nameof(Lang), nameof(HideDesktop), nameof(Hotkey), nameof(Categories), nameof(Order), nameof(Maximize), nameof(DesktopMenu), nameof(Updates)];

    /// <summary>Take the common settings of another dock; true when something was different.</summary>
    public bool Follow(Config other)
    {
        bool changed = false;
        foreach (var p in Shared.Select(n => typeof(Config).GetProperty(n)!))
            if (!Equals(p.GetValue(this), p.GetValue(other))) { p.SetValue(this, p.GetValue(other)); changed = true; }
        return changed;
    }

    /// <summary>All docks, the main one first.</summary>
    public static List<Config> LoadAll()
    {
        var all = new List<Config> { Load() };
        foreach (var f in Directory.GetFiles(Dir, "dock-*.json").OrderBy(f => f.Length).ThenBy(f => f))
            try
            {
                var c = JsonSerializer.Deserialize<Config>(File.ReadAllText(f), Json)!;
                c.FilePath = f; c.Clamp(); c.Follow(all[0]);
                all.Add(c);
            }
            catch (Exception e) when (e is JsonException or NullReferenceException) { App.Log(e); File.Copy(f, f + ".bad", true); }
        return all;
    }

    /// <summary>A new dock that looks like this one, at a free edge, with a couple of folders to start from.</summary>
    public Config Another(Edge edge)
    {
        var c = JsonSerializer.Deserialize<Config>(JsonSerializer.Serialize(this, Json), Json)!;
        int n = 2;
        while (File.Exists(System.IO.Path.Combine(Dir, $"dock-{n}.json"))) n++;
        c.FilePath = System.IO.Path.Combine(Dir, $"dock-{n}.json");
        c.Name = ""; c.Edge = edge; c.Offset = 0; c.Running = false; c.Reserve = false;
        c.Items = [];
        foreach (var d in new[] { System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) })
            if (Directory.Exists(d)) c.Items.Add(FromPath(d));
        c.Save();
        return c;
    }

    public void Delete()
    {
        foreach (var i in Items) if (!App.Configs.Any(c => c != this && c.Items.Any(x => x.Path == i.Path))) Forget(i);
        File.Delete(FilePath);
    }

    /// <summary>The first dock is gone, and its file is the one everything starts from.</summary>
    public void BecomeFirst()
    {
        File.Move(FilePath, File_, true);
        FilePath = File_;
        Closed = false;
        Save();
    }

    public Edge Edge { get; set; } = Edge.Bottom;
    public string Monitor { get; set; } = "";
    public HideMode Hide { get; set; } = HideMode.Dodge;
    public double IconSize { get; set; } = 48;
    public double Zoom { get; set; } = 1.7;
    public double Range { get; set; } = 2.6;
    public double Spacing { get; set; } = 8;
    public double Padding { get; set; } = 10;
    public double Gap { get; set; } = 8;
    public double Offset { get; set; } = 0;
    public double Opacity { get; set; } = 0.8;
    public double Radius { get; set; } = 18;
    public string Style { get; set; } = "graphite";
    public bool Labels { get; set; } = true;
    public bool Running { get; set; } = true;
    /// <summary>With the open programs also those that only sit next to the clock.</summary>
    public bool Background { get; set; } = true;
    /// <summary>They stand at the end behind a line, smaller and without a mark: nobody takes them for windows.</summary>
    public bool BackApart { get; set; } = true;
    /// <summary>Background programs the user does not want to see in this dock.</summary>
    public List<string> NoBackground { get; set; } = [];
    /// <summary>Programs started from the dock open maximized.</summary>
    public bool Maximize { get; set; } = true;
    /// <summary>A lit plate under everything that is open, brighter under the active program.</summary>
    public bool Glow { get; set; } = true;
    public Mark Mark { get; set; } = Mark.Dot;
    /// <summary>How open programs are marked; Glow and Mark above belong to the classic look.</summary>
    public OpenLook OpenLook { get; set; } = OpenLook.Classic;
    public OpenPaint OpenPaint { get; set; } = OpenPaint.Auto;
    public string OpenColor { get; set; } = "#00F5A0";
    /// <summary>Strength of the marks, 0.3..1.</summary>
    public double OpenPower { get; set; } = 1;
    /// <summary>The mark flows from one program to the other instead of jumping.</summary>
    public bool OpenFade { get; set; } = true;

    /// <summary>This dock in small, for a sample in the settings.</summary>
    public Config Sample(OpenLook look, double icon) => new()
    {
        Edge = Edge.Bottom, IconSize = icon, Zoom = 1, Spacing = 9, Padding = 8, Gap = 20, Radius = Math.Min(Radius, 11), Opacity = Math.Max(Opacity, 0.6), Style = Style, Theme = Theme, Shape = IconShape.Tile,
        Labels = false, OpenLook = look, OpenPaint = OpenPaint, OpenColor = OpenColor, OpenPower = OpenPower, OpenFade = OpenFade, Glow = Glow, Mark = Mark, Speed = Speed
    };
    /// <summary>Desktop icons are switched off while the dock runs; the files are not touched.</summary>
    public bool HideDesktop { get; set; }
    /// <summary>An entry in the right-click menu of the desktop.</summary>
    public bool DesktopMenu { get; set; } = true;
    public Updates Updates { get; set; } = Updates.Auto;
    public ThemeMode Theme { get; set; } = ThemeMode.Auto;
    public IconShape Shape { get; set; } = IconShape.Tile;
    /// <summary>Our own folder, file manager and bin pictures instead of the system ones.</summary>
    public bool OwnIcons { get; set; } = true;
    public string Pack { get; set; } = "";
    /// <summary>1 is the normal pace, 0 means no animation at all.</summary>
    public double Speed { get; set; } = 1.4;
    public double HideSpeed { get; set; } = 1.2;
    public double HideDelay { get; set; } = 0.35;
    public DodgeWhat Dodge { get; set; } = DodgeWhat.Any;
    public bool HideFullscreen { get; set; } = true;
    /// <summary>Seconds the cursor must rest against the edge before a hidden dock comes out.</summary>
    public double RevealDelay { get; set; }
    /// <summary>False puts the dock on the desktop, below all windows.</summary>
    public bool OnTop { get; set; } = true;
    /// <summary>The dock has its own strip of the screen, like the taskbar: maximized windows end where it begins.</summary>
    public bool Reserve { get; set; }
    [JsonIgnore] public Layer Layer
    {
        get => Reserve ? Layer.Reserved : OnTop ? Layer.Above : Layer.Desktop;
        set { Reserve = value == Layer.Reserved; OnTop = value != Layer.Desktop; }
    }
    public string Hotkey { get; set; } = "";
    public MiddleClick Middle { get; set; } = MiddleClick.NewWindow;
    /// <summary>A click on the program in front minimizes it.</summary>
    public bool ClickMinimizes { get; set; } = true;
    public bool Wheel { get; set; } = true;
    public double LabelSize { get; set; } = 12.5;
    public bool Bounce { get; set; } = true;
    /// <summary>How a folder opens; an item can have its own way.</summary>
    public FolderView FolderView { get; set; } = FolderView.Grid;
    public FolderSort FolderSort { get; set; } = FolderSort.Name;
    public FolderLook FolderLook { get; set; } = FolderLook.Folder;
    public bool EvenIcons { get; set; } = true;
    public bool Locked { get; set; }
    public string Lang { get; set; } = "";
    public List<DockItem> Items { get; set; } = [];

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    public static string Dir { get; set; } = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "zeithub.panny");
    static string File_ => System.IO.Path.Combine(Dir, "config.json");
    public static string SkinsDir => System.IO.Path.Combine(Dir, "Skins");
    static string ShortcutsDir => System.IO.Path.Combine(Dir, "Shortcuts");

    public static Config Load()
    {
        Directory.CreateDirectory(Dir);
        if (File.Exists(File_))
        {
            try
            {
                var c = JsonSerializer.Deserialize<Config>(File.ReadAllText(File_), Json)!;
                c.FilePath = File_;
                c.Clamp();
                return c;
            }
            catch (Exception e) when (e is JsonException or NullReferenceException) { File.Copy(File_, File_ + ".bad", true); }
        }
        var n = new Config { FilePath = File_ };
        n.FirstItems();
        n.Save();
        return n;
    }

    void Clamp()
    {
        IconSize = Math.Clamp(IconSize, 24, 128); Zoom = Math.Clamp(Zoom, 1, 3); Range = Math.Clamp(Range, 1, 5);
        Spacing = Math.Clamp(Spacing, 0, 40); Padding = Math.Clamp(Padding, 4, 30); Gap = Math.Clamp(Gap, 0, 60);
        Offset = Math.Clamp(Offset, -100, 100); Opacity = Math.Clamp(Opacity, 0, 1); Radius = Math.Clamp(Radius, 0, 40);
        Speed = Math.Clamp(Speed, 0, 3); HideSpeed = Math.Clamp(HideSpeed, 0, 3); HideDelay = Math.Clamp(HideDelay, 0, 3); RevealDelay = Math.Clamp(RevealDelay, 0, 2); LabelSize = Math.Clamp(LabelSize, 9, 22);
        OpenPower = Math.Clamp(OpenPower, 0.3, 1); OpenColor ??= ""; NoBackground ??= [];
        Items ??= [];
    }

    public void Save()
    {
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, FilePath, true);
    }

    /// <summary>First start: the same programs the user keeps on the Windows taskbar, plus the bin.</summary>
    void FirstItems()
    {
        var pinned = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        if (Directory.Exists(pinned))
            foreach (var f in Directory.GetFiles(pinned, "*.lnk").OrderBy(f => File.GetCreationTimeUtc(f))) Items.Add(FromPath(f));
        if (Items.Count == 0)
            Items.Add(new DockItem { Name = Loc.T("Проводник", "File Explorer"), Path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe") });
        Items.Add(new DockItem { Kind = ItemKind.Separator });
        Items.Add(Bin());
    }

    public static DockItem Bin() => new() { Kind = ItemKind.RecycleBin, Name = Loc.T("Корзина", "Recycle Bin"), Path = "shell:RecycleBinFolder" };

    public static DockItem FromPath(string path)
    {
        string? name = null;
        if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(path, UriKind.Absolute, out var u)) name = u.Host;
        else if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = ExeName(path);
        name ??= Native.DisplayName(path) ?? System.IO.Path.GetFileNameWithoutExtension(path);
        if (name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        // keep our own copy of a shortcut: the original may be deleted from the desktop later
        var kind = System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (kind is ".lnk" or ".url" && File.Exists(path))
        {
            Directory.CreateDirectory(ShortcutsDir);
            var stem = System.IO.Path.GetFileNameWithoutExtension(path);
            var copy = System.IO.Path.Combine(ShortcutsDir, stem + kind);
            for (int i = 2; File.Exists(copy); i++) copy = System.IO.Path.Combine(ShortcutsDir, $"{stem} {i}{kind}");
            File.Copy(path, copy);
            path = copy;
        }
        return new DockItem { Name = name, Path = path };
    }

    public static string? ExeName(string exe)
    {
        try
        {
            var d = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileDescription?.Trim();
            return string.IsNullOrEmpty(d) ? System.IO.Path.GetFileNameWithoutExtension(exe) : d;
        }
        catch (IOException) { return null; }
    }

    /// <summary>Delete the private shortcut copy of an item that left the dock.</summary>
    public static void Forget(DockItem i)
    {
        if (i.Path.StartsWith(ShortcutsDir, StringComparison.OrdinalIgnoreCase))
            try { File.Delete(i.Path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool AutoStart
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("zeithub.panny") is string s && s.Contains(Environment.ProcessPath!, StringComparison.OrdinalIgnoreCase); }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("zeithub.panny", $"\"{Environment.ProcessPath}\""); else k.DeleteValue("zeithub.panny", false);
        }
    }

    [JsonIgnore] public bool Light => Theme == ThemeMode.Light || Theme == ThemeMode.Auto && SystemLight;

    /// <summary>Everything back to defaults except the items and the language.</summary>
    public void Reset()
    {
        var d = new Config();
        foreach (var p in typeof(Config).GetProperties().Where(p => p.CanWrite && p.GetMethod is { IsStatic: false } && p.Name is not (nameof(Items) or nameof(Lang) or nameof(Name) or nameof(FilePath) or nameof(Stack) or nameof(Closed) or nameof(Categories) or nameof(Order) or nameof(Layer) or nameof(Edge) or nameof(Monitor)))) p.SetValue(this, p.GetValue(d));
    }

    public static bool SystemLight
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return k?.GetValue("SystemUsesLightTheme") is 1; }
    }
}

public static class Loc
{
    static bool _ru = Detect("");
    static bool Detect(string lang) => lang switch
    {
        "ru" => true,
        "en" => false,
        _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru"
             || System.Windows.Forms.InputLanguage.InstalledInputLanguages.Cast<System.Windows.Forms.InputLanguage>().Any(l => l.Culture.TwoLetterISOLanguageName == "ru")
    };
    public static void Set(string lang) => _ru = Detect(lang);
    public static string T(string ru, string en) => _ru ? ru : en;
}
