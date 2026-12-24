namespace Panny;

/// <summary>The folder "Running": every open window, in the order they were opened. Kept up to date by the first dock.</summary>
static class Running
{
    public const string Path = "panny:running";
    public static string Title => Loc.T("Запущенные", "Running");

    static readonly Dictionary<string, DockItem> Items = [];
    static readonly List<IntPtr> Order = [];

    public static volatile List<Entry> Now = [];

    /// <summary>Changes when a program or a window comes or goes, but not with every new title.</summary>
    public static string Stamp { get; private set; } = "";

    public static void Update(List<AppWindow> windows, Func<AppWindow, DockItem> itemFor)
    {
        Order.RemoveAll(h => windows.All(w => w.Handle != h));
        foreach (var w in windows) if (!Order.Contains(w.Handle)) Order.Add(w.Handle);
        var l = new List<Entry>();
        foreach (var w in windows.Where(w => w.Exe != null || w.AppId != null).OrderBy(w => Order.IndexOf(w.Handle)))
        {
            if (!Items.TryGetValue(w.Key, out var i)) Items[w.Key] = i = itemFor(w);
            l.Add(new Entry(i.Path, false, w.Title) { Window = w.Handle });
        }
        Now = l;
        Stamp = string.Join(" ", l.Select(e => e.Window));
    }

    public static string NameOf(string path) => Items.Values.FirstOrDefault(i => i.Path == path)?.Name ?? System.IO.Path.GetFileNameWithoutExtension(path);
}
