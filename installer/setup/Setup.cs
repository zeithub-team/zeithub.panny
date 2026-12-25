using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace PannySetup;

public sealed class Options
{
    public string Dir = Setup.DefaultDir;
    public bool AutoStart = Setup.AutoStartNow, Desktop = Setup.HasDesktop, Fill = !Setup.HasConfig;
}

/// <summary>What the setup does, without its windows. For the current user only, no administrator rights.</summary>
public static class Setup
{
    public const string ExeName = "zeithub.panny.exe", UninstallerName = "Uninstall zeithub.panny.exe";
    const string Mark = "PANNYZIP";
    /// <summary>Entry of the Inno Setup installers up to 0.1.5; this one takes their place.</summary>
    const string OldKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{6B0C6A53-6C0E-4C1B-9A55-2D7C4E1B7F10}_is1";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string Name = "zeithub.panny";
    static string? _test;
    static bool Ru => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "ru" or "be" or "kk" or "uk";
    public static string T(string ru, string en) => Ru ? ru : en;

    public static void UseTest(string dir) { _test = Path.GetFullPath(dir); Name = "zeithub.panny.test"; }

    static string Folder(Environment.SpecialFolder f) { if (_test == null) return Environment.GetFolderPath(f); var d = Path.Combine(_test, f.ToString()); Directory.CreateDirectory(d); return d; }
    static string RegKey => @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Name;
    static string ConfigDir => Path.Combine(Folder(Environment.SpecialFolder.ApplicationData), Name);
    static string MenuLink => Path.Combine(Folder(Environment.SpecialFolder.Programs), Name + ".lnk");
    static string DesktopLink => Path.Combine(Folder(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk");
    static string Self => Assembly.GetExecutingAssembly().Location;
    public static string Version => FileVersionInfo.GetVersionInfo(Self).ProductVersion.Split('+')[0];

    public static bool HasConfig => File.Exists(Path.Combine(ConfigDir, "config.json"));
    public static string DefaultDir
    {
        get
        {
            foreach (var key in _test == null ? new[] { RegKey, OldKey } : new[] { RegKey })
                using (var k = Registry.CurrentUser.OpenSubKey(key))
                    if (k?.GetValue("InstallLocation") is string { Length: > 0 } d && File.Exists(Path.Combine(d, ExeName))) return d.TrimEnd('\\');
            return Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), "Programs", Name);
        }
    }
    /// <summary>An update must not take away the shortcut the user has.</summary>
    public static bool HasDesktop => File.Exists(DesktopLink);
    public static bool Installed => File.Exists(Path.Combine(DefaultDir, ExeName));

    /// <summary>On for a first install; later as the user left it.</summary>
    public static bool AutoStartNow { get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return !Installed || k?.GetValue(Name) != null; } }

    /// <summary>Ask the running dock to close, whatever folder it was started from. The names are the same as in App.xaml.cs of the dock.</summary>
    static void CloseDock()
    {
        var id = "zeithub.panny." + ConfigDir.ToLowerInvariant().Replace('\\', '/');
        bool Runs() { if (!Mutex.TryOpenExisting(id, out var m)) return false; m.Dispose(); return true; }
        if (!Runs()) return;
        if (EventWaitHandle.TryOpenExisting(id + ".quit", out var quit)) using (quit) quit.Set();
        for (int i = 0; i < 50 && Runs(); i++) Thread.Sleep(200);
        if (Runs()) throw new InvalidOperationException(T("zeithub.panny ещё работает. Закрой его через меню дока и повтори.", "zeithub.panny is still running. Close it from its menu and try again."));
        Thread.Sleep(500); // the exe is let go a moment after the mutex
    }

    /// <summary>This exe is the setup itself, then the zip, its length and a mark.</summary>
    static (long own, long zip) Parts(Stream s)
    {
        var tail = new byte[16];
        if (s.Length > 16) { s.Position = s.Length - 16; int n = 0; while (n < 16 && s.Read(tail, n, 16 - n) is > 0 and var r) n += r; }
        if (Encoding.ASCII.GetString(tail, 8, 8) != Mark) return (s.Length, 0);
        long zip = BitConverter.ToInt64(tail, 0);
        return (s.Length - 16 - zip, zip);
    }

    static byte[] Read(Stream s, long from, long count)
    {
        var b = new byte[count]; s.Position = from;
        for (int n = 0; n < b.Length;) { int r = s.Read(b, n, b.Length - n); if (r == 0) throw new EndOfStreamException(); n += r; }
        return b;
    }

    public static void Install(Options o, Action<string, double, string> say)
    {
        say(T("Подготовка…", "Preparing…"), 0.02, "");
        var exe = Path.Combine(o.Dir, ExeName);
        byte[] own, zip;
        using (var me = new FileStream(Self, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var (ownLength, zipLength) = Parts(me);
            if (zipLength == 0) throw new InvalidOperationException(T("В установщике нет программы, скачай его заново.", "The setup is incomplete, download it again."));
            own = Read(me, 0, ownLength); zip = Read(me, ownLength, zipLength);
        }
        bool fill = o.Fill;
        CloseDock();

        Directory.CreateDirectory(o.Dir);
        var fresh = exe + ".new";
        using (var z = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
        {
            var entry = z.GetEntry(ExeName) ?? throw new InvalidDataException(ExeName);
            using var from = entry.Open();
            using var to = File.Create(fresh);
            var buf = new byte[1 << 20]; long done = 0; int n;
            while ((n = from.Read(buf, 0, buf.Length)) > 0)
            {
                to.Write(buf, 0, n); done += n;
                say(T("Копирую файлы…", "Copying files…"), 0.05 + 0.8 * done / entry.Length, $"{done >> 20} / {entry.Length >> 20} MB");
            }
        }
        // the old one stays whole until the new one is ready
        if (File.Exists(exe)) File.Delete(exe);
        File.Move(fresh, exe);
        File.WriteAllBytes(Path.Combine(o.Dir, UninstallerName), own);

        say(T("Создаю ярлыки…", "Creating shortcuts…"), 0.88, "");
        Shortcut(MenuLink, exe);
        if (o.Desktop) Shortcut(DesktopLink, exe); else if (File.Exists(DesktopLink)) File.Delete(DesktopLink);
        using (var run = Registry.CurrentUser.CreateSubKey(RunKey))
            if (o.AutoStart) run.SetValue(Name, $"\"{exe}\""); else run.DeleteValue(Name, false);

        say(T("Регистрирую программу…", "Registering the app…"), 0.94, "");
        using (var k = Registry.CurrentUser.CreateSubKey(RegKey))
        {
            k.SetValue("DisplayName", Name);
            k.SetValue("DisplayVersion", Version);
            k.SetValue("Publisher", "zeithub.team");
            k.SetValue("URLInfoAbout", "https://github.com/zeithub-team/zeithub.panny");
            k.SetValue("DisplayIcon", exe);
            k.SetValue("InstallLocation", o.Dir);
            k.SetValue("UninstallString", $"\"{Path.Combine(o.Dir, UninstallerName)}\" --uninstall");
            k.SetValue("QuietUninstallString", $"\"{Path.Combine(o.Dir, UninstallerName)}\" --uninstall --silent");
            k.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        if (_test == null) Registry.CurrentUser.DeleteSubKeyTree(OldKey, false);
        foreach (var old in new[] { "unins000.exe", "unins000.dat" }) try { File.Delete(Path.Combine(o.Dir, old)); } catch (UnauthorizedAccessException) { } catch (IOException) { }

        // the dock does it at its next start
        if (fill) { Directory.CreateDirectory(ConfigDir); File.WriteAllText(Path.Combine(ConfigDir, "autofill"), ""); }
        Thread.Sleep(300);
    }

    public static void Start(string dir) { if (_test == null) Process.Start(new ProcessStartInfo(Path.Combine(dir, ExeName)) { UseShellExecute = true, WorkingDirectory = dir }); }

    /// <summary>Only our own files go: the folder was chosen by the user and may hold something else.</summary>
    public static void Uninstall(bool settings)
    {
        var dir = Path.GetDirectoryName(Self)!;
        if (!File.Exists(Path.Combine(dir, UninstallerName))) throw new InvalidOperationException(T("Запусти удаление из папки программы.", "Run it from the program folder."));
        CloseDock();
        foreach (var f in new[] { MenuLink, DesktopLink, Path.Combine(dir, ExeName) }) if (File.Exists(f)) File.Delete(f);
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey, true)) run?.DeleteValue(Name, false);
        // "Docks" in the menu of the desktop, written by the program itself
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\DesktopBackground\Shell\" + Name, false);
        Registry.CurrentUser.DeleteSubKeyTree(RegKey, false);
        if (settings && Directory.Exists(ConfigDir)) Directory.Delete(ConfigDir, true);
        // this exe goes a moment after it has closed, and the folder only when it is empty
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 4 127.0.0.1 >nul & del /f /q \"{Path.Combine(dir, UninstallerName)}\" & rmdir \"{dir}\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
    }

    static void Shortcut(string lnk, string target)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        var s = shell.CreateShortcut(lnk);
        s.TargetPath = target;
        s.WorkingDirectory = Path.GetDirectoryName(target);
        s.IconLocation = target + ",0";
        s.Save();
    }
}
