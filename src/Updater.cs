using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Panny;

/// <summary>New versions from the releases on GitHub. It looks by itself; what happens then is up to the setting.</summary>
static class Updater
{
    public sealed record Release(Version Version, string Page, string File, long Size, string Sha);

    const string Repo = "zeithub-team/zeithub.panny";
    static string Api = $"https://api.github.com/repos/{Repo}/releases/latest";
    /// <summary>The same facts as a file of the release (publish.ps1 writes it): the API answers only 60 times an hour for one address, and many people may share that.</summary>
    static string Facts = $"https://github.com/{Repo}/releases/latest/download/latest.json";
    static string Files = $"https://github.com/{Repo}/releases/download/";
    static string Extra = "";
    static bool _installed;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(20), DefaultRequestHeaders = { { "User-Agent", "zeithub.panny" } } };

    public static Version Current { get; private set; } = Cut(typeof(Updater).Assembly.GetName().Version!);
    /// <summary>A newer version, when there is one.</summary>
    public static Release? Found { get; private set; }
    public static string Status { get; private set; } = "";
    public static bool Busy { get; private set; }
    /// <summary>Something to show has changed.</summary>
    public static event Action? Changed;
    /// <summary>A version nobody was told about yet.</summary>
    public static event Action<string>? News;

    static Version Cut(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
    static void Say(string s) { Status = s; Changed?.Invoke(); }
    static string Note => Path.Combine(Config.Dir, "update.txt");
    static string Temp => Path.Combine(Path.GetTempPath(), "zeithub.panny-update");

#if DEBUG
    /// <summary>A stand-in for GitHub and an installation in a test folder.</summary>
    public static void Pretend(string root, string setupArgs) { Api = root + "latest"; Facts = root + "latest.json"; Files = root; Extra = " " + setupArgs; _installed = true; First = Beat = TimeSpan.FromSeconds(1); Away = TimeSpan.Zero; }
#endif

    /// <summary>Put there by the setup: it can bring the program up to date. A copy that was only unpacked somewhere is the user's to replace.</summary>
    public static bool Installed
    {
        get
        {
            if (_installed) return true;
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\zeithub.panny");
            return k?.GetValue("InstallLocation") is string { Length: > 0 } d && string.Equals(Path.GetFullPath(d).TrimEnd('\\'), Path.GetDirectoryName(Environment.ProcessPath), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Looks a minute after the start and then every six hours. A new version is installed while nobody is at the computer:
    /// the dock is gone for a few seconds. One that failed before is only announced, or it would be tried again and again.
    /// </summary>
    public static void Watch(Func<Updates> mode)
    {
        string told = "";
        var next = DateTime.UtcNow + First;
        var t = new DispatcherTimer { Interval = Beat };
        t.Tick += async (_, _) =>
        {
            if (mode() == Updates.Off || Busy) return;
            if (DateTime.UtcNow >= next) { next = DateTime.UtcNow + (await Check(true) ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(30)); }
            if (Found is not { } f || Busy) return;
            var v = f.Version.ToString();
            if (mode() == Updates.Auto && Installed && Failed != v) { if (Native.Idle >= Away) await Install(); }
            else if (told != v) News?.Invoke(told = v);
        };
        t.Start();
    }
    static TimeSpan First = TimeSpan.FromMinutes(1), Beat = TimeSpan.FromSeconds(30), Away = TimeSpan.FromMinutes(3);

    static string FailedNote => Path.Combine(Config.Dir, "update-failed.txt");
    static string Failed
    {
        get => File.Exists(FailedNote) ? File.ReadAllText(FailedNote).Trim() : "";
        set { try { if (value == "") File.Delete(FailedNote); else File.WriteAllText(FailedNote, value); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { App.Log(e); } }
    }

    static async Task<Release?> Ask()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { return Read(await Http.GetStringAsync(Facts, stop.Token), Current); }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException) { return Read(await Http.GetStringAsync(Api, stop.Token), Current); }
    }

    /// <summary>False when there was no answer.</summary>
    /// <param name="quiet">By itself: no network is not worth a word.</param>
    public static async Task<bool> Check(bool quiet = false)
    {
        if (Busy) return true;
        bool ok = false;
        Busy = true;
        if (!quiet) Say(Loc.T("Проверяю…", "Checking…"));
        try
        {
            Found = await Ask();
            ok = true;
            Status = Found == null ? Loc.T("Стоит последняя версия", "This is the latest version") : Loc.T($"Есть версия {Found.Version}", $"Version {Found.Version} is available");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            if (!quiet) { App.Log(e); Status = e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests }
                ? Loc.T("GitHub просит подождать: слишком много запросов с твоего адреса. Попробуй через час", "GitHub asks to wait: too many requests from your address. Try again in an hour")
                : Loc.T("Не получилось проверить. Нет связи с GitHub?", "Could not check. Is GitHub reachable?"); }
        }
        finally { Busy = false; }
        Changed?.Invoke();
        return ok;
    }

    /// <summary>The setup of a newer release, or null. Only files of our own releases, and only with a checksum.</summary>
    public static Release? Read(string json, Version current)
    {
        using var d = JsonDocument.Parse(json);
        var r = d.RootElement;
        if (!Version.TryParse(r.GetProperty("tag_name").GetString()!.TrimStart('v'), out var raw) || Cut(raw) is var v && v <= current) return null;
        foreach (var a in r.GetProperty("assets").EnumerateArray())
        {
            string name = a.GetProperty("name").GetString()!, url = a.GetProperty("browser_download_url").GetString()!;
            var sha = a.TryGetProperty("digest", out var g) ? g.GetString() : null;
            if (name == $"zeithub.panny-setup-{v}.exe" && url.StartsWith(Files, StringComparison.Ordinal) && sha?.StartsWith("sha256:") == true)
                return new(v, r.GetProperty("html_url").GetString()!, url, a.GetProperty("size").GetInt64(), sha[7..]);
        }
        return null;
    }

    public static void OpenPage()
    {
        var page = Found?.Page is { } p && p.StartsWith("https://github.com/" + Repo, StringComparison.Ordinal) ? p : $"https://github.com/{Repo}/releases/latest";
        Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
    }

    /// <summary>Fetch the setup, check it and let it take over: it closes the dock, replaces it and starts the new one.</summary>
    public static async Task Install()
    {
        if (Busy || Found is not { } f) return;
        if (!Installed) { OpenPage(); return; }
        Busy = true;
        try
        {
            Say(Loc.T("Скачиваю…", "Downloading…"));
            // a new folder every time: nothing left there by others is ever started
            var dir = Path.Combine(Temp, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"zeithub.panny-setup-{f.Version}.exe");
            await Download(f, file);
            Say(Loc.T("Устанавливаю, док сейчас перезапустится…", "Installing, the dock is about to restart…"));
            File.WriteAllText(Note, f.Version.ToString());
            using var p = Process.Start(new ProcessStartInfo(file, "--silent --start" + Extra) { UseShellExecute = false, WorkingDirectory = dir })!;
            // it closes this dock; when it ends first, something went wrong
            await p.WaitForExitAsync();
            throw new InvalidOperationException($"setup: {p.ExitCode}");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or System.ComponentModel.Win32Exception)
        {
            App.Log(e);
            // no network is not the fault of this version
            if (e is not (HttpRequestException or OperationCanceledException or IOException)) Failed = f.Version.ToString();
            try { File.Delete(Note); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            Status = e is InvalidDataException ? Loc.T("Файл скачался с ошибкой, попробуй ещё раз", "The download is damaged, try again") : Loc.T("Не получилось обновить, попробуй ещё раз", "The update failed, try again");
        }
        finally { Busy = false; }
        Changed?.Invoke();
    }

    static async Task Download(Release f, string file)
    {
        using var stop = new CancellationTokenSource();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using (var r = await Http.GetAsync(f.File, HttpCompletionOption.ResponseHeadersRead, stop.Token))
        {
            r.EnsureSuccessStatusCode();
            using var from = await r.Content.ReadAsStreamAsync(stop.Token);
            using var to = File.Create(file);
            var buf = new byte[1 << 18];
            long done = 0; int shown = -1;
            while (true)
            {
                stop.CancelAfter(TimeSpan.FromSeconds(60)); // a minute without a byte: the line is dead
                int n = await from.ReadAsync(buf, stop.Token);
                if (n == 0) break;
                await to.WriteAsync(buf.AsMemory(0, n), stop.Token);
                hash.AppendData(buf, 0, n);
                if ((done += n) > f.Size) break;
                int now = (int)(done * 100 / Math.Max(1, f.Size));
                if (now != shown) { shown = now; Say(Loc.T($"Скачиваю: {now}%", $"Downloading: {now}%")); }
            }
        }
        if (new FileInfo(file).Length != f.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(f.Sha, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(file);
            throw new InvalidDataException("the setup does not match its checksum");
        }
    }

    /// <summary>At the start: how the last update went; null when there was none. Its files are not needed any more.</summary>
    public static bool? Finished()
    {
        if (!File.Exists(Note)) return null;
        var want = File.ReadAllText(Note).Trim();
        bool ok = Version.TryParse(want, out var v) && Current >= v;
        Failed = ok ? "" : want;
        try { File.Delete(Note); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { App.Log(e); }
        // the setup is still ending
        Task.Delay(15000).ContinueWith(_ => { try { Directory.Delete(Temp, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } });
        return ok;
    }
}
