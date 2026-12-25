using System.Diagnostics;

namespace Panny;

public sealed record AppWindow(IntPtr Handle, string Title, string? Exe, string? AppId)
{
    public string Key => (AppId ?? Exe ?? Handle.ToString()).ToLowerInvariant();
}

/// <summary>What a dock item starts, so that its open windows can be recognised.</summary>
public sealed class Target
{
    public string? Exe, AppId;
    public bool HasArgs;
    /// <summary>Set when the item is a folder or a shortcut to one.</summary>
    public string? Folder;

    public static Target Of(DockItem i)
    {
        var t = new Target();
        if (i.Kind != ItemKind.App || Quick.Is(i.Path) || i.Path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return t;
        if (Entry.Opens(i.Path)) { t.Folder = i.Path; return t; }
        if (i.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { t.Exe = i.Path; t.HasArgs = i.Args != ""; return t; }
        if (!i.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && !i.Path.StartsWith("shell:AppsFolder", StringComparison.OrdinalIgnoreCase)) return t;
        if (Native.Item(i.Path) is not { } s) return t;
        t.AppId = Native.Prop(s, Native.PkAppId);
        t.Exe = Native.Prop(s, Native.PkLinkTarget);
        t.HasArgs = Native.Prop(s, Native.PkLinkArgs) != null;
        if (string.Equals(t.AppId, "Microsoft.Windows.Explorer", StringComparison.OrdinalIgnoreCase))
            t = new Target { Exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe") };
        if (t.Exe != null && Directory.Exists(t.Exe)) t.Folder = t.Exe;
        if (t.Exe != null && !t.Exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) t.Exe = null; // a link to a folder or a document
        return t;
    }

    public bool SameId(AppWindow w) => AppId != null && string.Equals(AppId, w.AppId, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// steam.exe and its bin\...\steamwebhelper.exe: the window belongs to a helper named after the program and kept in its folder.
    /// Games lie in the folder of Steam as well, but they are programs of their own.
    /// </summary>
    public static bool Helper(string program, string window)
    {
        string dir = Path.GetDirectoryName(program) + "\\", stem = Path.GetFileNameWithoutExtension(program), name = Path.GetFileNameWithoutExtension(window);
        return stem.Length > 3 && window.StartsWith(dir, StringComparison.OrdinalIgnoreCase) && !window.Contains("\\steamapps\\", StringComparison.OrdinalIgnoreCase)
               && name.Length > stem.Length && name.StartsWith(stem, StringComparison.OrdinalIgnoreCase) && name.Contains("helper", StringComparison.OrdinalIgnoreCase);
    }

    public bool SameExe(AppWindow w)
    {
        if (Exe == null || w.Exe == null) return false;
        if (string.Equals(Exe, w.Exe, StringComparison.OrdinalIgnoreCase) || Helper(Exe, w.Exe)) return true;
        // Discord, Slack and the like: the shortcut starts Update.exe, the program lives in a versioned folder next to it
        return Path.GetFileName(Exe).Equals("Update.exe", StringComparison.OrdinalIgnoreCase)
               && w.Exe.StartsWith(Path.GetDirectoryName(Exe) + "\\", StringComparison.OrdinalIgnoreCase);
    }
}

public static class WindowList
{
    static readonly Dictionary<IntPtr, (uint pid, string? exe, string? pkg)> Cache = [];
    static readonly HashSet<string> Skip = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow"];

    public static bool IsDesktop(IntPtr h) => h == IntPtr.Zero || Skip.Contains(Native.Class(h));

    /// <summary>Everything Alt+Tab would show, front window first.</summary>
    public static List<AppWindow> Get()
    {
        var res = new List<AppWindow>();
        var seen = new HashSet<IntPtr>();
        uint me = (uint)Environment.ProcessId;
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h)) return true;
            int ex = Native.ExStyle(h);
            if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return true;
            if ((ex & Native.WS_EX_APPWINDOW) == 0 && (Native.GetWindow(h, 4) != IntPtr.Zero || (ex & Native.WS_EX_NOACTIVATE) != 0)) return true;
            if (Native.DwmGetWindowAttribute(h, 14, out var cloaked, 4) == 0 && cloaked != 0) return true;
            var title = Native.Text(h);
            if (title == "" || Skip.Contains(Native.Class(h))) return true;
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pid == me) return true;
            seen.Add(h);
            if (!Cache.TryGetValue(h, out var c) || c.pid != pid)
            {
                var (exe, pkg) = Native.Process(pid);
                Cache[h] = c = (pid, exe, pkg);
            }
            res.Add(new AppWindow(h, title, c.exe, Native.WindowAppId(h) ?? c.pkg));
            return true;
        }, IntPtr.Zero);
        foreach (var k in Cache.Keys.Where(k => !seen.Contains(k)).ToList()) Cache.Remove(k);
        return res;
    }

    public static void Activate(IntPtr h)
    {
        // Windows does not let us restore the window of a program that runs as administrator, the Alt+Tab way still can
        if (Native.IsIconic(h) && !Native.ShowWindowAsync(h, 9))
        {
            Native.GetWindowThreadProcessId(h, out var pid);
            if (!Signal(Native.Process(pid).exe, [pid])) Native.SwitchToThisWindow(h, true);
            return;
        }
        Native.SetForegroundWindow(h);
    }

    /// <summary>grunner runs as administrator and listens for this: it shows its window, also from the tray, with no UAC question.</summary>
    public static bool Signal(string? exe, IEnumerable<uint> pids)
    {
        if (!string.Equals(Path.GetFileName(exe), "zeithub.grunner.exe", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var show = EventWaitHandleAcl.OpenExisting(@"Local\zeithub.grunner.show", System.Security.AccessControl.EventWaitHandleRights.Modify);
            foreach (var p in pids) Native.AllowSetForegroundWindow(p);
            return show.Set();
        }
        catch (Exception e) when (e is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException) { return false; }
    }

    public static void Minimize(IntPtr h) => Native.ShowWindowAsync(h, 6);
    public static void Close(IntPtr h) => Native.PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero);

    /// <summary>Wait for the window of a program that is being started and make it fill the screen.</summary>
    static void MaximizeNew(DockItem i)
    {
        if (App.Configs.FirstOrDefault()?.Maximize != true || Programs.Is(i.Path)) return;
        var target = Target.Of(i);
        bool known = target.Exe != null || target.AppId != null;
        // a document opens in a program we do not know in advance; folders and system places stay as they are
        if (target.Folder != null || !known && !File.Exists(i.Path)) return;
        var before = Get().Select(w => w.Handle).ToHashSet();
        long start = Environment.TickCount64, found = 0;
        var window = IntPtr.Zero;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        t.Tick += (_, _) =>
        {
            long now = Environment.TickCount64;
            if (window == IntPtr.Zero)
            {
                if (now - start > 20000) { t.Stop(); return; }
                window = Get().FirstOrDefault(w => !before.Contains(w.Handle) && (!known || target.SameId(w) || target.SameExe(w)) && Native.CanMaximize(w.Handle))?.Handle ?? IntPtr.Zero;
                if (window == IntPtr.Zero) return;
                found = now;
                if (!Native.IsZoomed(window)) Native.ShowWindowAsync(window, 3);
            }
            else if (now - found > 1200)
            {
                // some programs put back their old size right after the start
                t.Stop();
                if (Native.IsWindowVisible(window) && !Native.IsZoomed(window) && !Native.IsIconic(window)) Native.ShowWindowAsync(window, 3);
            }
        };
        t.Start();
    }

    public static void Launch(DockItem i)
    {
        try
        {
            MaximizeNew(i);
            if (Programs.Is(i.Path)) { if (i.Path != Running.Path) Process.Start("explorer.exe", "shell:AppsFolder"); return; }
            if (i.Path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) { Process.Start("explorer.exe", $"\"{i.Path}\""); return; }
            var p = new ProcessStartInfo(i.Path) { UseShellExecute = true, Arguments = i.Args };
            if (i.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) p.WorkingDirectory = Path.GetDirectoryName(i.Path)!;
            else if (!i.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(i.Path)) p.WorkingDirectory = Path.GetDirectoryName(i.Path)!; // scripts expect to start in their own folder
            Process.Start(p);
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { } // the user said no to the UAC prompt
        catch (Exception e) { App.Error(Loc.T("Не запускается: ", "Cannot start: ") + i.Name + "\n" + e.Message); }
    }

    public static void OpenWith(string exe, IEnumerable<string> files)
    {
        var p = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (var f in files) p.ArgumentList.Add(f);
        try { Process.Start(p); }
        catch (Exception e) { App.Error(e.Message); }
    }
}
