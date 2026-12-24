using System.Text.RegularExpressions;

namespace Panny;

/// <summary>
/// Installed programs (what the Start menu lists) sorted into folders that exist only in the dock:
/// "panny:apps" holds the categories, "panny:apps/games" the programs of one of them.
/// </summary>
static class Programs
{
    public const string Root = "panny:apps", Everything = "panny:apps/*";
    const string Extra = "extra", Other = "other";

    sealed record Item(string Name, string Path, string Id, string Target, bool Dead, bool NoIcon);

    /// <summary>In the order they are shown.</summary>
    public static (string key, string title)[] Categories =>
    [
        ("chat", Loc.T("Общение и почта", "Chat and mail")), ("net", Loc.T("Интернет", "Internet")), ("games", Loc.T("Игры", "Games")), ("ai", Loc.T("Нейросети", "AI")), ("dev", Loc.T("Разработка", "Development")),
        ("media", Loc.T("Графика, звук, видео", "Graphics, sound, video")), ("office", Loc.T("Работа и заметки", "Work and notes")), ("own", "zeithub"),
        ("hardware", Loc.T("Железо и драйверы", "Hardware and drivers")), ("system", Loc.T("Система Windows", "Windows system")), (Other, Loc.T("Прочее", "Other")), (Extra, Loc.T("Справка, установка, удаление", "Help, setup, uninstall"))
    ];

    static Regex R(string s) => new(s, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // looked up in "name|id|target", the first match wins
    static readonly (string key, Regex rule)[] Rules =
    [
        (Extra, R(@"^(uninstall|удалить|деинсталл|setup - |install |add a new )|\|https?://|\.(html?|chm|txt|url|pdf|rtf)$|\\(uninst\w*|unins\d+)\.exe$|documentation|manuals?\b|directory\||sample|example scripts")),
        ("own", R(@"zeithub|grunner")),
        ("games", R(@"steam://|epicgames|epic games|\\steamapps\\|\\steam\.exe|riot (games|client)|клиент riot|xbox|gamingapp|solitaire|ubisoft|gog galaxy|battle\.net|\bea (app|desktop)|minecraft|roblox|wargaming|lesta|faceit|playnite")),
        ("ai", R(@"chatgpt|openai|\bclaude|gemini|ollama|comfy|copilot|lm studio|perplexity|midjourney|stability|aippt|\bcursor\b")),
        ("dev", R(@"visual ?studio|\bgit\b|github|gitlab|docker|node\.?js|python|pydoc|\bidle\b|inno ?setup|\bwsl\b|hyper-v|powershell|\\cmd\.exe|command prompt|terminal|терминал|wireshark|bitvise|putty|winscp|dev ?home|jetbrains|intellij|pycharm|webstorm|rider|postman|insomnia|android studio|unity|unreal|sublime|notepad\+\+|dbeaver|heidisql|virtualbox|vmware")),
        ("chat", R(@"telegram|whatsapp|discord|thunderbird|outlook|windowscommunicationsapps|the ?bat!|skype|\bzoom\b|\bteams\b|msteams|viber|slack|\bsignal\b|teamspeak|element|вконтакте|vk ?messenger|почта|\bmail\b")),
        ("net", R(@"chrome|msedge|firefox|\bopera\b|brave|vivaldi|browser|браузер|teamviewer|anydesk|rustdesk|vpn|wireguard|cloudflare|torrent|speedtest|remotedesktop|yourphone|quickassist|dropbox|onedrive|google drive|яндекс\.?диск")),
        ("media", R(@"blender|figma|\bobs\b|obs-studio|obs64|spotify|music|музык|mediaplayer|clipchamp|nvidia broadcast|adobe|photoshop|gimp|krita|inkscape|canva|davinci|\bvlc\b|audacity|equalizerapo|reaper|ableton|fl studio|\bpaint\b|windowscamera|soundrecorder|screensketch|sharex|handbrake|windows\.photos|фотографии")),
        ("office", R(@"notepad|\bpdf|acrobat|\.todos|to do\b|todoist|stickynotes|calculator|winword|excel|powerpnt|onenote|libreoffice|windowsalarms|awezip|winrar|7-zip|notion|obsidian|evernote|bingweather|bingnews|powerautomate|trello")),
        ("hardware", R(@"aida64|radeon|\bamd\b|nvidia|\bmsi\b|msicenter|crystaldisk|gpu-z|cpu-z|hwinfo|hwmonitor|afterburner|attack shark|mg355|yunzii|logitech|logi options|razer|corsair|steelseries|realtek|hdrcalibration|driver|драйвер|intel")),
        ("system", R(@"\|[a-z]:\\windows\\|\|\{(1AC14E77|D65231B0|F38BF404)|microsoft\.windows|microsoftwindows|windowsstore|sechealth|gethelp|feedbackhub|immersivecontrolpanel")),
    ];

    static readonly object Lock = new();
    static List<Item>? _cache;
    static long _at;
    static bool _busy;

    /// <summary>A folder that exists only in the dock.</summary>
    public static bool Is(string? path) => path != null && path.StartsWith("panny:", StringComparison.Ordinal) && !Quick.Is(path);
    public static string Folder(string key) => Root + "/" + key;
    public static string Title(string path) => path == Running.Path ? Running.Title : Categories.FirstOrDefault(c => path == Folder(c.key)).title ?? Loc.T("Все программы", "All programs");

    static Dictionary<string, string> Moved => App.Configs.FirstOrDefault()?.Categories ?? [];

    static string KeyOf(Item i, Dictionary<string, string> moved)
    {
        if (moved.TryGetValue(i.Path, out var k)) return k;
        if (i.Dead) return Extra;
        var all = $"{i.Name}|{i.Id}|{i.Target}";
        return Rules.FirstOrDefault(r => r.rule.IsMatch(all)).key ?? Other;
    }

    public static string KeyOf(string path) => All().FirstOrDefault(i => i.Path == path) is { } i ? KeyOf(i, Moved) : "";

    public static List<Entry> Read(string path)
    {
        if (path == Running.Path) return Running.Now;
        var moved = Moved;
        var all = All().ToLookup(i => KeyOf(i, moved));
        IEnumerable<Entry> Of(string key, string section) => Entry.Arrange(Folder(key), all[key].Select(i => new Entry(i.Path, false, i.Name, section)));
        var folders = Entry.Arrange(Root, Categories.Where(c => all[c.key].Any()).Select(c => new Entry(Folder(c.key), true, c.title)));
        if (path == Root) return folders;
        if (path == Everything) return [.. folders.SelectMany(f => Of(f.Path[(Root.Length + 1)..], f.Name))];
        return [.. Of(path[(Root.Length + 1)..], "")];
    }

    /// <summary>Answers from memory at once and looks for newly installed programs behind the scenes.</summary>
    static List<Item> All()
    {
        lock (Lock)
        {
            if (_cache == null) { _cache = Scan(); _at = Environment.TickCount64; }
            else if (!_busy && Environment.TickCount64 - _at > 10000)
            {
                _busy = true;
                Task.Run(() =>
                {
                    try { var l = Scan(); lock (Lock) _cache = l; }
                    catch (Exception e) { App.Log(e); }
                    lock (Lock) { _at = Environment.TickCount64; _busy = false; }
                });
            }
            return _cache;
        }
    }

    /// <summary>Internet shortcuts of the Start menu (games of Steam and Epic): the address and the file its icon is taken from.</summary>
    static Dictionary<string, string> LinkIcons()
    {
        var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
            foreach (var f in new DirectoryInfo(Environment.GetFolderPath(d)).EnumerateFiles("*.url", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                try
                {
                    var l = File.ReadAllLines(f.FullName);
                    string? Of(string key) => l.FirstOrDefault(x => x.StartsWith(key, StringComparison.OrdinalIgnoreCase))?[key.Length..].Trim();
                    if (Of("URL=") is { } url && Of("IconFile=") is { Length: > 0 } icon) res[url] = Environment.ExpandEnvironmentVariables(icon);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return res;
    }

    /// <summary>For a program without an icon of its own: the logo among its files.</summary>
    public static string? Spare(string path)
    {
        if (!path.StartsWith(@"shell:AppsFolder\")) return null;
        var all = All();
        if (all.FirstOrDefault(i => i.Path == path) is not { } it) return null;
        // the logo among the program's own files
        if (!it.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(it.Target) || it.Target.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)) return null;
        string? best = null; int size = 47;
        var files = new DirectoryInfo(Path.GetDirectoryName(it.Target)!).EnumerateFiles("*.*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true }).Take(5000);
        foreach (var f in files.Where(f => f.Extension.ToLowerInvariant() is ".png" or ".ico" && Regex.IsMatch(f.Name, @"logo|app[-_ ]?icon|^icon", RegexOptions.IgnoreCase)))
            try
            {
                using var s = f.OpenRead();
                var b = System.Windows.Media.Imaging.BitmapDecoder.Create(s, System.Windows.Media.Imaging.BitmapCreateOptions.DelayCreation, System.Windows.Media.Imaging.BitmapCacheOption.None).Frames.MaxBy(x => x.PixelWidth)!;
                if (b.PixelWidth > size && Math.Abs(b.PixelWidth - b.PixelHeight) <= b.PixelWidth / 8) { best = f.FullName; size = b.PixelWidth; }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException) { }
        return best;
    }

    static List<Item> Scan()
    {
        List<Item> l = [];
        Exception? bad = null;
        var t = new Thread(() =>
        {
            try
            {
                var links = LinkIcons();
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
                foreach (dynamic i in shell.NameSpace("shell:AppsFolder").Items())
                {
                    string id = i.Path;
                    var target = (object?)i.ExtendedProperty("System.Link.TargetParsingPath") as string ?? "";
                    // a shortcut left behind by a program that is gone; a drive that is not plugged in does not count
                    bool dead = target.Length > 3 && target[1] == ':' && Directory.Exists(target[..3]) && !File.Exists(target) && !Directory.Exists(target);
                    l.Add(new Item((string)i.Name, @"shell:AppsFolder\" + id, id, target, dead, links.TryGetValue(id, out var icon) && !File.Exists(icon)));
                }
            }
            catch (Exception e) { bad = e; }
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.STA); // the shell wants it
        t.Start(); t.Join();
        if (bad != null) App.Log(bad);
        // each program once: the entry that works, then the one with an icon, then the one from Steam; "(x86)" twins of the same tool go too
        var names = l.Select(i => i.Name).ToHashSet();
        const string Old = " (x86)";
        return [.. l.Where(i => !(i.Name.EndsWith(Old) && names.Contains(i.Name[..^Old.Length])))
            .GroupBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => g.OrderBy(i => i.Dead).ThenBy(i => i.NoIcon).ThenBy(i => !i.Id.StartsWith("steam:")).First())
            .OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)];
    }
}
